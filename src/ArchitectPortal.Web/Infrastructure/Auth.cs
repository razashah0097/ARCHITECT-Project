using System.Security.Claims;
using ArchitectPortal.Domain.Abstractions;
using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Entities;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;

namespace ArchitectPortal.Web.Infrastructure;

/// <summary>Staff and customers have separate cookies, so signing in as one never grants the other.</summary>
public static class Auth
{
    public const string Staff = "Staff";
    public const string Customer = "Customer";
    public const string MustChange = "must_change_password";

    /// <summary>Marks a customer who signed in with a one-time code, and so may set a password without the old one.</summary>
    public const string ByCode = "signed_in_with_code";
    private const string Stamp = "stamp";

    public static IServiceCollection AddPortalAuth(this IServiceCollection services, bool development)
    {
        void Cookie(CookieAuthenticationOptions options, string name, string path, string login, TimeSpan life)
        {
            options.Cookie.Name = name;
            options.Cookie.Path = path;
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.SecurePolicy = development ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
            options.LoginPath = login;
            options.AccessDeniedPath = path + "/denied";
            options.ExpireTimeSpan = life;
            options.SlidingExpiration = true;
        }
        services
            .AddAuthentication()
            .AddCookie(Staff, o =>
            {
                Cookie(o, "ArchPortal.Staff", "/staff", "/staff/login", TimeSpan.FromHours(8));
                o.Events.OnValidatePrincipal = c =>
                    CheckAsync(c, Staff, (db, id) =>
                        db
                            .StaffUsers.Where(u => u.Id == id && u.Active)
                            .Select(u => u.SecurityStamp)
                            .FirstOrDefaultAsync()
                    );
            })
            .AddCookie(Customer, o =>
            {
                Cookie(o, "ArchPortal.Customer", "/portal", "/portal/login", TimeSpan.FromHours(1));
                o.Events.OnValidatePrincipal = c =>
                    CheckAsync(c, Customer, (db, id) =>
                        db
                            .PortalAccounts.Where(a => a.Id == id && !a.Blocked)
                            .Select(a => a.SecurityStamp)
                            .FirstOrDefaultAsync()
                    );
            });
        services.AddAuthorization();
        return services;
    }

    /// <summary>Ends a session as soon as the account is deactivated, blocked or given a new password.</summary>
    private static async Task CheckAsync(
        CookieValidatePrincipalContext context,
        string scheme,
        Func<IPortalDb, int, Task<string?>> currentStamp
    )
    {
        var id = int.Parse(context.Principal!.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var stamp = await currentStamp(context.HttpContext.RequestServices.GetRequiredService<IPortalDb>(), id);
        if (stamp != null && stamp == context.Principal!.FindFirstValue(Stamp))
        {
            return;
        }

        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(scheme);
    }

    public static Task SignInStaffAsync(this HttpContext http, StaffUser staffUser)
    {
        var claims = new List<Claim>
        {
            new Claim(ClaimTypes.NameIdentifier, staffUser.Id.ToString()),
            new Claim(ClaimTypes.Name, staffUser.FullName),
            new Claim(ClaimTypes.Role, staffUser.Role.ToString()),
            new Claim(Stamp, staffUser.SecurityStamp),
        };
        if (staffUser.MustChangePassword)
        {
            claims.Add(new Claim(MustChange, "1"));
        }

        return http.SignInAsync(Staff, new ClaimsPrincipal(new ClaimsIdentity(claims, Staff)));
    }

    public static Task SignInCustomerAsync(this HttpContext http, PortalAccount account, bool byCode)
    {
        var claims = new List<Claim>
        {
            new Claim(ClaimTypes.NameIdentifier, account.Id.ToString()),
            new Claim(ClaimTypes.Name, account.CustomerName),
            new Claim(Stamp, account.SecurityStamp),
        };
        if (byCode)
        {
            claims.Add(new Claim(ByCode, "1"));
        }
        else if (account.MustChangePassword)
        {
            claims.Add(new Claim(MustChange, "1"));
        }

        return http.SignInAsync(Customer, new ClaimsPrincipal(new ClaimsIdentity(claims, Customer)));
    }

    public static int Id(this ClaimsPrincipal principal) =>
        int.Parse(principal.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public static bool Is(this ClaimsPrincipal principal, params StaffRole[] roles)
    {
        return roles.Any(r => principal.IsInRole(r.ToString()));
    }
}

/// <summary>Staff pages. With no role named, any staff member may enter.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public class StaffOnlyAttribute : AuthorizeAttribute
{
    public StaffOnlyAttribute(params StaffRole[] roles)
    {
        AuthenticationSchemes = Auth.Staff;
        if (roles.Length > 0)
        {
            Roles = string.Join(",", roles);
        }
    }
}

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public class CustomerOnlyAttribute : AuthorizeAttribute
{
    public CustomerOnlyAttribute() => AuthenticationSchemes = Auth.Customer;
}

public class HttpCurrentUser : ICurrentUser
{
    private readonly IHttpContextAccessor _accessor;

    public HttpCurrentUser(IHttpContextAccessor accessor)
    {
        _accessor = accessor;
    }

    private ClaimsPrincipal? Principal
    {
        get
        {
            var principal = _accessor.HttpContext?.User;
            if (principal?.Identity == null || !principal.Identity.IsAuthenticated)
            {
                return null;
            }

            return principal;
        }
    }

    public string Name
    {
        get
        {
            // Background work has no web request.
            if (_accessor.HttpContext == null)
            {
                return "System";
            }

            return Principal?.Identity?.Name ?? "Visitor";
        }
    }

    public int? StaffId => Principal?.Identity?.AuthenticationType == Auth.Staff ? Principal.Id() : null;
    public string? IpAddress => _accessor.HttpContext?.Connection.RemoteIpAddress?.ToString();
}
