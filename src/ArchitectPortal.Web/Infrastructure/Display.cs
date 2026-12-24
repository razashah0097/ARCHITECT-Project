using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Entities;
using ArchitectPortal.Domain.Services;
using Microsoft.AspNetCore.Html;
using Microsoft.Extensions.Options;

namespace ArchitectPortal.Web.Infrastructure;

/// <summary>One place for how dates, money and statuses look.</summary>
public class Display
{
    private readonly PortalClock _clock;
    private readonly IOptions<PortalOptions> _options;

    public Display(PortalClock clock, IOptions<PortalOptions> options)
    {
        _clock = clock;
        _options = options;
    }

    public PortalOptions Options => _options.Value;

    public string Money(decimal value) => $"{_options.Value.Currency} {value:N0}";

    public string Area(decimal value) => $"{value:#,0.##} sq ft";

    public string Date(DateOnly date) => date.ToString("dd MMM yyyy");

    public string Date(DateOnly? date) => date == null ? "–" : Date(date.Value);

    public string Time(DateTime utc) => _clock.ToLocal(utc).ToString("dd MMM yyyy, h:mm tt");

    public string Time(DateTime? utc) => utc == null ? "–" : Time(utc.Value);

    public string Size(long bytes)
    {
        return bytes < 1024 * 1024 ? $"{Math.Max(1, bytes / 1024)} KB" : $"{bytes / 1048576.0:0.#} MB";
    }

    public IHtmlContent Badge(Enum value)
    {
        var color = value switch
        {
            DocumentStatus.Accepted
            or PaymentStatus.Paid
            or RequestStatus.Completed
            or RequestStatus.DrawingUploaded
            or InspectionStatus.Released
            or SignUpStatus.Approved
            or CheckResult.Acceptable => "success",
            DocumentStatus.Rejected
            or PaymentStatus.Expired
            or Urgency.Executive
            or InspectionStatus.Hold
            or SignUpStatus.Rejected
            or CheckResult.Deviation => "danger",
            Urgency.Urgent
            or DocumentStatus.Pending
            or RequestStatus.AwaitingCustomer
            or RequestStatus.AwaitingPayment
            or PaymentStatus.ChallanGenerated
            or InspectionStatus.Reinspection
            or InspectionStatus.Requested
            or SignUpStatus.Waiting => "warning",
            DocumentStatus.Uploaded
            or DocumentStatus.UnderVerification
            or RequestStatus.UnderReview
            or RequestStatus.PaymentVerified
            or InspectionStatus.Scheduled => "info",
            RequestStatus.DrawingInProgress or RequestStatus.RequestGenerated => "primary",
            _ => "secondary",
        };
        return Badge(color, StatusText(value));
    }

    /// <summary>The words for a status, where they are not simply its name.</summary>
    public string StatusText(Enum value)
    {
        return value switch
        {
            PaymentStatus.Paid => "PAID (YES)",
            InspectionStatus.Hold => "On hold",
            InspectionStatus.Reinspection => "Re-inspection",
            _ => value.Label(),
        };
    }

    public IHtmlContent AccountBadge(PortalAccount account)
    {
        if (account.Blocked)
        {
            return Badge("danger", "Blocked");
        }

        if (account.ActivatedUtc == null)
        {
            return Badge("warning", "Not signed in yet");
        }

        return Badge("success", "Active");
    }

    private static IHtmlContent Badge(string color, string text)
    {
        return new HtmlString($"<span class=\"badge rounded-pill badge-light-{color}\">{text}</span>");
    }
}
