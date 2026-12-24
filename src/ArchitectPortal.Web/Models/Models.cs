using System.ComponentModel.DataAnnotations;
using ArchitectPortal.Domain.Abstractions;
using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Entities;
using ArchitectPortal.Domain.Services;

namespace ArchitectPortal.Web.Models;

public record Paged<T>(IReadOnlyList<T> Items, int Page, int Total, int PageSize = 20)
{
    public int Pages => Math.Max(1, (Total + PageSize - 1) / PageSize);
}

public record PagerModel(int Page, int Pages, int Total);

public class StaffLoginModel
{
    [Required(ErrorMessage = "Enter your user name.")]
    public string UserName { get; set; } = "";

    [Required(ErrorMessage = "Enter your password.")]
    public string Password { get; set; } = "";
    public string? ReturnUrl { get; set; }
}

public class CustomerLoginModel
{
    [Required(ErrorMessage = "Enter your plot number.")]
    [StringLength(50)]
    public string PlotNo { get; set; } = "";

    [Required(ErrorMessage = "Enter your block.")]
    [StringLength(50)]
    public string Block { get; set; } = "";

    [Required(ErrorMessage = "Enter your CNIC.")]
    [RegularExpression(
        @"^\s*\d{5}[- ]?\d{7}[- ]?\d\s*$",
        ErrorMessage = "A CNIC has 13 digits, for example 00000-0000000-0."
    )]
    public string Cnic { get; set; } = "";
    public string? Code { get; set; }
}

public class PasswordLoginModel
{
    [Required(ErrorMessage = "Enter your user name.")]
    public string UserName { get; set; } = "";

    [Required(ErrorMessage = "Enter your password.")]
    public string Password { get; set; } = "";
}

public record CustomerPasswordPage(bool NeedsCurrent, bool NeedsUserName, bool Forced);

public record ProfilePage(PortalAccount Account, CustomerForm Form, int? PhotoId);

public record CustomerListPage(
    string? Q,
    bool ShowAccounts,
    int Waiting,
    Paged<SignUp>? SignUps,
    Paged<PortalAccount>? Accounts
);

public record SignUpPage(
    SignUp SignUp,
    IReadOnlyList<PlotInfo> Matches,
    IReadOnlyList<PlotInfo> SamePlot,
    PortalAccount? Existing,
    string? PlotError
);

public record AccountPage(
    PortalAccount Account,
    IReadOnlyList<CustomerFile> Files,
    IReadOnlyList<ArchRequest> Requests
);

public record NewAccountPage(
    string? PlotNo,
    string? Block,
    string? Cnic,
    IReadOnlyList<PlotInfo>? Plots,
    IReadOnlyDictionary<string, int> Existing,
    CustomerForm Form,
    string? PlotRef,
    string? Error
);

public record StagesPage(ArchRequest Request, IReadOnlyList<StageState> Stages, bool Customer, string Today);

public record InspectionPage(
    Inspection Inspection,
    bool Customer,
    bool CanRecord,
    IReadOnlyList<StaffUser> Engineers,
    IReadOnlyList<Drawing> Drawings,
    string Today,
    Inspection? Next = null
);

public record InspectionFilter(
    string? Q,
    InspectionStatus? Status,
    string? Project,
    bool Mine = false,
    bool Unresolved = false,
    int Page = 1
);

public record InspectionListPage(
    InspectionFilter Filter,
    int Plots,
    int Pending,
    int OnHold,
    int ReleasedThisMonth,
    IReadOnlyList<string> Projects,
    Paged<Inspection> List,
    IReadOnlySet<int> Followed
);

public record KpiPage(DateOnly From, DateOnly To, InspectionKpis Kpis);

public record RequestFilter(
    string? Q,
    RequestStatus? Status,
    PaymentStatus? Payment,
    bool ToVerify = false,
    int Page = 1
);

public record RequestListPage(RequestFilter Filter, Paged<ArchRequest> List);

public record NewRequestPage(
    string? PlotNo,
    string? Block,
    string? Cnic,
    IReadOnlyList<PlotInfo>? Plots,
    IReadOnlyDictionary<string, ArchRequest> OpenRequests,
    string? Error
);

/// <summary>One tab. Its section has the id "pane-" and this id. The count is what waits for the reader there.</summary>
public record TabItem(string Id, string Text, int Count = 0);

public record RequestPage(ArchRequest Request, FeeQuote? Quote, string? QuoteError, StagesPage? Inspections);

public record ChallanListPage(PaymentStatus? Status, string? Q, Paged<Challan> List);

public record ChallanPrintPage(Challan Challan, string BackUrl);

public record NotificationPage(IReadOnlyList<Notification> Items, bool Customer);

public record MessagesModel(ArchRequest Request, bool Customer);

public record AuditPage(
    string? Actor,
    string? Entity,
    string? EntityId,
    IReadOnlyList<string> Entities,
    Paged<AuditLog> List
);

public record ReportRow(string Project, int Requests, int Paid, int Completed, decimal Collected);

public record ReportPage(DateOnly From, DateOnly To, IReadOnlyList<ReportRow> Rows);
