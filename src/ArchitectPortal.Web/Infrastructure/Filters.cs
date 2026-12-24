using ArchitectPortal.Domain.Common;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;

namespace ArchitectPortal.Web.Infrastructure;

/// <summary>Shows a broken business rule on the page the person came from.</summary>
public class RuleExceptionFilter(ITempDataDictionaryFactory tempData, ILogger<RuleExceptionFilter> log) : IExceptionFilter
{
    public void OnException(ExceptionContext c)
    {
        if (c.Exception is NotFoundException)
        {
            c.Result = new NotFoundResult();
            c.ExceptionHandled = true;
            return;
        }
        if (c.HttpContext.Request.Method != "POST") return;
        var message = c.Exception switch
        {
            DomainRuleException e => e.Message,
            DbUpdateConcurrencyException => "Someone else changed this at the same moment. Check the page and try again.",
            _ => null
        };
        if (message == null) return;
        if (c.Exception is Domain.Abstractions.PlotDirectoryUnavailableException p) log.LogError(p.Cause, "The plot database is not reachable");
        tempData.GetTempData(c.HttpContext)["Error"] = message;
        c.Result = new LocalRedirectResult(Back(c.HttpContext.Request));
        c.ExceptionHandled = true;
    }

    private static string Back(HttpRequest r) =>
        Uri.TryCreate(r.Headers.Referer, UriKind.Absolute, out var from) && from.Authority == r.Host.Value && !from.PathAndQuery.StartsWith("//")
            ? from.PathAndQuery
            : r.Path.StartsWithSegments("/staff") ? "/staff" : "/portal";
}

/// <summary>Someone with a temporary password can do nothing else until they replace it.</summary>
public class MustChangePasswordFilter : IAuthorizationFilter
{
    private static readonly string[] Allowed = ["/password", "/logout", "/login"];

    public void OnAuthorization(AuthorizationFilterContext c)
    {
        if (!c.HttpContext.User.HasClaim(Auth.MustChange, "1")) return;
        var root = c.HttpContext.User.Identity?.AuthenticationType == Auth.Customer ? "/portal" : "/staff";
        if (!Allowed.Any(a => c.HttpContext.Request.Path.Equals(root + a, StringComparison.OrdinalIgnoreCase))) c.Result = new RedirectResult(root + "/password");
    }
}
