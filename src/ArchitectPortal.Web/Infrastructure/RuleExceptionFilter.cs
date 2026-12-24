using ArchitectPortal.Domain.Common;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;

namespace ArchitectPortal.Web.Infrastructure;

/// <summary>Shows a broken business rule on the page the person came from.</summary>
public class RuleExceptionFilter : IExceptionFilter
{
    private readonly ITempDataDictionaryFactory _tempData;
    private readonly ILogger<RuleExceptionFilter> _log;

    public RuleExceptionFilter(ITempDataDictionaryFactory tempData, ILogger<RuleExceptionFilter> log)
    {
        _tempData = tempData;
        _log = log;
    }

    public void OnException(ExceptionContext context)
    {
        if (context.Exception is NotFoundException)
        {
            context.Result = new NotFoundResult();
            context.ExceptionHandled = true;
            return;
        }

        if (context.HttpContext.Request.Method != "POST")
        {
            return;
        }

        var message = context.Exception switch
        {
            DomainRuleException ex => ex.Message,
            DbUpdateConcurrencyException =>
                "Someone else changed this at the same moment. Check the page and try again.",
            _ => null,
        };
        if (message == null)
        {
            return;
        }

        if (context.Exception is Domain.Abstractions.PlotDirectoryUnavailableException plotError)
        {
            _log.LogError(plotError.Cause, "The plot database is not reachable");
        }

        _tempData.GetTempData(context.HttpContext)["Error"] = message;
        context.Result = new LocalRedirectResult(Back(context.HttpContext.Request));
        context.ExceptionHandled = true;
    }

    private static string Back(HttpRequest httpRequest)
    {
        // Go back only to a page of this site, never to another site named in the header.
        var hasReferer = Uri.TryCreate(httpRequest.Headers.Referer, UriKind.Absolute, out var from);
        if (hasReferer && from!.Authority == httpRequest.Host.Value && !from.PathAndQuery.StartsWith("//"))
        {
            return from.PathAndQuery;
        }

        return httpRequest.Path.StartsWithSegments("/staff") ? "/staff" : "/portal";
    }
}
