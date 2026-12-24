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
        void Cookie(CookieAuthenticationOptions o, string name, string path, string login, TimeSpan life)
        {
            o.Cookie.Name = name;
            o.Cookie.Path = path;
            o.Cookie.HttpOnly = true;
            o.Cookie.SameSite = SameSiteMode.Lax;
            o.Cookie.SecurePolicy = development ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
            o.LoginPath = login;
            o.AccessDeniedPath = path + "/denied";
            o.ExpireTimeSpan = life;
            o.SlidingExpiration = true;
        }
        services.AddAuthentication()
            .AddCookie(Staff, o =>
            {
                Cookie(o, "ArchPortal.Staff", "/staff", "/staff/login", TimeSpan.FromHours(8));
                o.Events.OnValidatePrincipal = c => CheckAsync(c, Staff, (db, id) =>
                    db.StaffUsers.Where(u => u.Id == id && u.Active).Select(u => u.SecurityStamp).FirstOrDefaultAsync());
            })
            .AddCookie(Customer, o =>
            {
                Cookie(o, "ArchPortal.Customer", "/portal", "/portal/login", TimeSpan.FromHours(1));
                o.Events.OnValidatePrincipal = c => CheckAsync(c, Customer, (db, id) =>
                    db.PortalAccounts.Where(a => a.Id == id && !a.Blocked).Select(a => a.SecurityStamp).FirstOrDefaultAsync());
            });
        services.AddAuthorization();
        return services;
    }

    /// <summary>Ends a session as soon as the account is deactivated, blocked or given a new password.</summary>
    private static async Task CheckAsync(CookieValidatePrincipalContext c, string scheme, Func<IPortalDb, int, Task<string?>> currentStamp)
    {
        var id = int.Parse(c.Principal!.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var stamp = await currentStamp(c.HttpContext.RequestServices.GetRequiredService<IPortalDb>(), id);
        if (stamp != null && stamp == c.Principal!.FindFirstValue(Stamp)) return;
        c.RejectPrincipal();
        await c.HttpContext.SignOutAsync(scheme);
    }

    public static Task SignInStaffAsync(this HttpContext http, StaffUser u)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, u.Id.ToString()), new(ClaimTypes.Name, u.FullName),
            new(ClaimTypes.Role, u.Role.ToString()), new(Stamp, u.SecurityStamp)
        };
        if (u.MustChangePassword) claims.Add(new Claim(MustChange, "1"));
        return http.SignInAsync(Staff, new ClaimsPrincipal(new ClaimsIdentity(claims, Staff)));
    }

    public static Task SignInCustomerAsync(this HttpContext http, PortalAccount a, bool byCode)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, a.Id.ToString()), new(ClaimTypes.Name, a.CustomerName), new(Stamp, a.SecurityStamp)
        };
        if (byCode) claims.Add(new Claim(ByCode, "1"));
        else if (a.MustChangePassword) claims.Add(new Claim(MustChange, "1"));
        return http.SignInAsync(Customer, new ClaimsPrincipal(new ClaimsIdentity(claims, Customer)));
    }

    public static int Id(this ClaimsPrincipal p) => int.Parse(p.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public static bool Is(this ClaimsPrincipal p, params StaffRole[] roles) => roles.Any(r => p.IsInRole(r.ToString()));
}

/// <summary>Staff pages. With no role named, any staff member may enter.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public class StaffOnlyAttribute : AuthorizeAttribute
{
    public StaffOnlyAttribute(params StaffRole[] roles)
    {
        AuthenticationSchemes = Auth.Staff;
        if (roles.Length > 0) Roles = string.Join(",", roles);
    }
}

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public class CustomerOnlyAttribute : AuthorizeAttribute
{
    public CustomerOnlyAttribute() => AuthenticationSchemes = Auth.Customer;
}

public class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    private ClaimsPrincipal? Principal => accessor.HttpContext?.User is { Identity.IsAuthenticated: true } u ? u : null;
    public string Name => accessor.HttpContext == null ? "System" : Principal?.Identity?.Name ?? "Visitor";
    public int? StaffId => Principal?.Identity?.AuthenticationType == Auth.Staff ? Principal.Id() : null;
    public string? IpAddress => accessor.HttpContext?.Connection.RemoteIpAddress?.ToString();
}
