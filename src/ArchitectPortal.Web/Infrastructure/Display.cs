using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Services;
using Microsoft.AspNetCore.Html;
using Microsoft.Extensions.Options;

namespace ArchitectPortal.Web.Infrastructure;

/// <summary>One place for how dates, money and statuses look.</summary>
public class Display(PortalClock clock, IOptions<PortalOptions> options)
{
    public PortalOptions Options => options.Value;
    public string Money(decimal v) => $"{options.Value.Currency} {v:N0}";
    public string Area(decimal v) => $"{v:#,0.##} sq ft";
    public string Date(DateOnly d) => d.ToString("dd MMM yyyy");
    public string Date(DateOnly? d) => d is { } x ? Date(x) : "–";
    public string Time(DateTime utc) => clock.ToLocal(utc).ToString("dd MMM yyyy, h:mm tt");
    public string Time(DateTime? utc) => utc is { } x ? Time(x) : "–";
    public string Size(long bytes) => bytes < 1024 * 1024 ? $"{Math.Max(1, bytes / 1024)} KB" : $"{bytes / 1048576.0:0.#} MB";

    public IHtmlContent Badge(Enum value)
    {
        var color = value switch
        {
            DocumentStatus.Accepted or PaymentStatus.Paid or RequestStatus.Completed or RequestStatus.DrawingUploaded or InspectionStatus.Released or SignUpStatus.Approved or CheckResult.Acceptable => "success",
            DocumentStatus.Rejected or PaymentStatus.Expired or Urgency.Executive or InspectionStatus.Hold or SignUpStatus.Rejected or CheckResult.Deviation => "danger",
            Urgency.Urgent or DocumentStatus.Pending or RequestStatus.AwaitingCustomer or RequestStatus.AwaitingPayment or PaymentStatus.ChallanGenerated or InspectionStatus.Reinspection or InspectionStatus.Requested or SignUpStatus.Waiting => "warning",
            DocumentStatus.Uploaded or DocumentStatus.UnderVerification or RequestStatus.UnderReview or RequestStatus.PaymentVerified or InspectionStatus.Scheduled => "info",
            RequestStatus.DrawingInProgress or RequestStatus.RequestGenerated => "primary",
            _ => "secondary"
        };
        var text = value switch
        {
            PaymentStatus.Paid => "PAID (YES)", InspectionStatus.Hold => "On hold", InspectionStatus.Reinspection => "Re-inspection",
            _ => value.Label()
        };
        return new HtmlString($"<span class=\"badge rounded-pill badge-light-{color}\">{text}</span>");
    }
}
