using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace ArchitectPortal.Web.Infrastructure;

/// <summary>Someone with a temporary password can do nothing else until they replace it.</summary>
public class MustChangePasswordFilter : IAuthorizationFilter
{
    private static readonly string[] Allowed = ["/password", "/logout", "/login"];

    public void OnAuthorization(AuthorizationFilterContext context)
    {
        if (!context.HttpContext.User.HasClaim(Auth.MustChange, "1"))
        {
            return;
        }

        var root = context.HttpContext.User.Identity?.AuthenticationType == Auth.Customer ? "/portal" : "/staff";
        if (!Allowed.Any(a => context.HttpContext.Request.Path.Equals(root + a, StringComparison.OrdinalIgnoreCase)))
        {
            context.Result = new RedirectResult(root + "/password");
        }
    }
}
