using ArchitectPortal.Domain.Common;

namespace ArchitectPortal.Domain.Entities;

public class StaffUser
{
    public int Id { get; set; }
    public required string UserName { get; set; }
    public required string FullName { get; set; }
    public StaffRole Role { get; set; }
    public string PasswordHash { get; set; } = "";

    /// <summary>Changes with the password, role or active flag, which signs out existing sessions.</summary>
    public string SecurityStamp { get; set; } = Guid.NewGuid().ToString("N");
    public bool Active { get; set; } = true;
    public bool MustChangePassword { get; set; }
    public int FailedLogins { get; set; }
    public DateTime? LockedUntilUtc { get; set; }
    public DateTime CreatedUtc { get; set; }
}

public class DocumentType
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public string? Description { get; set; }
    public bool Mandatory { get; set; } = true;
    public bool Active { get; set; } = true;

    /// <summary>Asked for only when the customer's own architect makes the design.</summary>
    public bool OutOfHouseOnly { get; set; }
    public int SortOrder { get; set; }
}

public class FeePlan
{
    public int PlanId { get; set; }

    /// <summary>Empty means every project.</summary>
    public string? ProjectId { get; set; }
    public required string PlotSize { get; set; }
    public decimal RatePerSqft { get; set; }
    public decimal MinAmount { get; set; }
    public ChargeBasis ChargeBasis { get; set; } = ChargeBasis.PlotArea;

    /// <summary>Share of the area that is charged, 100 by default.</summary>
    public decimal AreaPercent { get; set; } = 100;
    public DateOnly EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
    public bool Active { get; set; } = true;
}

/// <summary>A request keeps its own copy of the plot details, as they were on the day it was made.</summary>
public class ArchRequest
{
    public int Id { get; set; }
    public string RequestNo { get; set; } = "";
    public required string PlotRef { get; set; }
    public required string ProjectId { get; set; }
    public required string ProjectName { get; set; }
    public required string PlotNo { get; set; }
    public required string Block { get; set; }
    public required string PlotSize { get; set; }
    public decimal PlotAreaSqft { get; set; }
    public string? PlotCategory { get; set; }
    public required string CustomerName { get; set; }
    public required string Cnic { get; set; }
    public string? ContactNo { get; set; }
    public decimal? CoveredAreaSqft { get; set; }
    public string? Notes { get; set; }
    public string? NatureOfConstruction { get; set; }
    public DesignProcess DesignProcess { get; set; } = DesignProcess.InHouse;
    public DesignType DesignType { get; set; } = DesignType.New;
    public Urgency Urgency { get; set; } = Urgency.None;
    public string? OptionalFeatures { get; set; }
    public string? ArchitectName { get; set; }
    public string? ArchitectContact { get; set; }
    public string? EngineerName { get; set; }
    public string? EngineerFirm { get; set; }
    public RequestStatus Status { get; set; } = RequestStatus.RequestGenerated;
    public PaymentStatus PaymentStatus { get; set; } = PaymentStatus.Unpaid;
    public int? PortalAccountId { get; set; }
    public PortalAccount? PortalAccount { get; set; }
    public int CreatedByStaffId { get; set; }
    public StaffUser? CreatedByStaff { get; set; }
    public DateTime CreatedUtc { get; set; }
    public DateTime UpdatedUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];

    public List<RequestDocument> Documents { get; set; } = [];
    public List<Challan> Challans { get; set; } = [];
    public List<RequestMessage> Messages { get; set; } = [];
    public List<StatusHistory> History { get; set; } = [];
    public List<Drawing> Drawings { get; set; } = [];

    public bool IsClosed => Status is RequestStatus.Completed or RequestStatus.Cancelled;
}

public class RequestDocument
{
    public int Id { get; set; }
    public int RequestId { get; set; }
    public ArchRequest? Request { get; set; }
    public int? DocumentTypeId { get; set; }
    public required string Name { get; set; }
    public bool Mandatory { get; set; }
    public DocumentStatus Status { get; set; } = DocumentStatus.Required;
    public string? Remarks { get; set; }
    public int? CurrentFileId { get; set; }
    public StoredFile? CurrentFile { get; set; }
    public DateTime UpdatedUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public class StoredFile
{
    public int Id { get; set; }
    public int RequestId { get; set; }
    public ArchRequest? Request { get; set; }

    /// <summary>Set for checklist documents. Replaced files stay on record against the same document.</summary>
    public int? RequestDocumentId { get; set; }
    public int? InspectionId { get; set; }
    public FileCategory Category { get; set; }
    public required string OriginalName { get; set; }
    public required string StorageKey { get; set; }
    public required string ContentType { get; set; }
    public long SizeBytes { get; set; }
    public SenderType UploadedByType { get; set; }
    public required string UploadedBy { get; set; }
    public DateTime UploadedUtc { get; set; }
}

public class Challan
{
    public int Id { get; set; }
    public required string ChallanNo { get; set; }
    public int RequestId { get; set; }
    public ArchRequest? Request { get; set; }
    public int FeePlanId { get; set; }
    public FeePlan? FeePlan { get; set; }
    public decimal ChargeableAreaSqft { get; set; }
    public decimal RatePerSqft { get; set; }
    public decimal Amount { get; set; }
    public DateOnly IssueDate { get; set; }
    public DateOnly DueDate { get; set; }
    public PaymentStatus Status { get; set; } = PaymentStatus.ChallanGenerated;
    public DateOnly? DepositDate { get; set; }
    public string? BankReference { get; set; }
    public string? VerifiedBy { get; set; }
    public DateTime? VerifiedUtc { get; set; }
    public string? CancelReason { get; set; }
    public DateTime CreatedUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public class AccessCode
{
    public int Id { get; set; }
    public int PortalAccountId { get; set; }
    public PortalAccount? PortalAccount { get; set; }
    public required string CodeHash { get; set; }
    public DateTime CreatedUtc { get; set; }
    public DateTime ExpiresUtc { get; set; }
    public DateTime? UsedUtc { get; set; }
    public int FailedAttempts { get; set; }

    /// <summary>Set when the code was handed out at the counter rather than sent by SMS.</summary>
    public string? IssuedByStaff { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public class RequestMessage
{
    public int Id { get; set; }
    public int RequestId { get; set; }
    public ArchRequest? Request { get; set; }
    public MessageKind Kind { get; set; } = MessageKind.Message;
    public SenderType SenderType { get; set; }
    public required string SenderName { get; set; }
    public required string Body { get; set; }
    public int? ReplyToId { get; set; }
    public RequestMessage? ReplyTo { get; set; }
    public int? AttachmentId { get; set; }
    public StoredFile? Attachment { get; set; }
    public DateTime SentUtc { get; set; }

    /// <summary>Information requests only: when the customer answered.</summary>
    public DateTime? AnsweredUtc { get; set; }
}

public class StatusHistory
{
    public int Id { get; set; }
    public int RequestId { get; set; }
    public RequestStatus Status { get; set; }
    public string? Note { get; set; }
    public required string ChangedBy { get; set; }
    public DateTime ChangedUtc { get; set; }
}

public class Drawing
{
    public int Id { get; set; }
    public int RequestId { get; set; }
    public ArchRequest? Request { get; set; }
    public required string Title { get; set; }
    public int Version { get; set; }
    public Discipline Discipline { get; set; } = Discipline.Architecture;
    public bool SharedWithCustomer { get; set; }
    public int FileId { get; set; }
    public StoredFile? File { get; set; }
}

/// <summary>Belongs to either one staff member or one customer account.</summary>
public class Notification
{
    public int Id { get; set; }
    public int? StaffUserId { get; set; }
    public int? PortalAccountId { get; set; }
    public int? RequestId { get; set; }

    /// <summary>Page to open, when it is not the request itself. Starts after /staff or /portal.</summary>
    public string? Link { get; set; }
    public required string Title { get; set; }
    public string? Body { get; set; }
    public DateTime CreatedUtc { get; set; }
    public DateTime? ReadUtc { get; set; }
}

public class AuditLog
{
    public long Id { get; set; }
    public DateTime AtUtc { get; set; }
    public required string Actor { get; set; }
    public string? IpAddress { get; set; }
    public required string Action { get; set; }
    public required string Entity { get; set; }
    public string? EntityId { get; set; }

    /// <summary>JSON: field name to old and new value.</summary>
    public string? Changes { get; set; }
}
