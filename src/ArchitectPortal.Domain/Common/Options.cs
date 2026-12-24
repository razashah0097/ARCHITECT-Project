namespace ArchitectPortal.Domain.Common;

public class PortalOptions
{
    public string DepartmentName { get; set; } = "Architect Design Department";
    public string TimeZone { get; set; } = "Asia/Karachi";
    public string Currency { get; set; } = "Rs.";
    public int ChallanDueDays { get; set; } = 15;
    public string BankName { get; set; } = "";
    public string BankAccountTitle { get; set; } = "";
    public string BankAccountNumber { get; set; } = "";
    public int LoginCodeMinutes { get; set; } = 10;
    public int StaffIssuedCodeHours { get; set; } = 24;
    public long MaxDocumentBytes { get; set; } = 20 * 1024 * 1024;
    public long MaxDrawingBytes { get; set; } = 100 * 1024 * 1024;

    /// <summary>Shows the login code on screen. Honoured only in the Development environment.</summary>
    public bool ShowLoginCodeOnScreen { get; set; }
}
