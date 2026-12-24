using ArchitectPortal.Domain.Common;

namespace ArchitectPortal.Domain.Entities;

/// <summary>A hold point in construction. Work goes past it only after a written release.</summary>
public class InspectionStage
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public string? Scope { get; set; }
    public int SortOrder { get; set; }
    public bool Active { get; set; } = true;
    public List<InspectionStageItem> Items { get; set; } = [];
}

public class InspectionStageItem
{
    public int Id { get; set; }
    public int StageId { get; set; }
    public required string Text { get; set; }
    public int SortOrder { get; set; }
}

/// <summary>One visit to the site for one stage. A repeat visit is a new row, so earlier findings stay on record.</summary>
public class Inspection
{
    public int Id { get; set; }
    public string InspectionNo { get; set; } = "";
    public int RequestId { get; set; }
    public ArchRequest? Request { get; set; }
    public int StageId { get; set; }
    public InspectionStage? Stage { get; set; }
    public int VisitNo { get; set; } = 1;
    public InspectionStatus Status { get; set; } = InspectionStatus.Requested;

    public required string RequestedBy { get; set; }
    public SenderType RequestedByType { get; set; }
    public DateTime RequestedUtc { get; set; }
    public DateOnly? PreferredDate { get; set; }
    public VisitSlot PreferredSlot { get; set; } = VisitSlot.Morning;

    /// <summary>On a repeat visit, what was corrected.</summary>
    public string? ClientNote { get; set; }

    public int? EngineerId { get; set; }
    public StaffUser? Engineer { get; set; }
    public DateOnly? ScheduledDate { get; set; }
    public VisitSlot? ScheduledSlot { get; set; }

    /// <summary>First time a visit was arranged, for the response-time measure.</summary>
    public DateTime? ScheduledUtc { get; set; }

    /// <summary>The drawing revision that was in use at the site.</summary>
    public int? DrawingId { get; set; }
    public Drawing? Drawing { get; set; }
    public DateOnly? InspectedOn { get; set; }
    public string? Observations { get; set; }
    public string? ResponsibleParty { get; set; }
    public DateOnly? CorrectionDue { get; set; }

    /// <summary>Who decided, cancelled or set the stage aside.</summary>
    public string? DecidedBy { get; set; }
    public DateTime? DecidedUtc { get; set; }
    public string? Reason { get; set; }
    public byte[] RowVersion { get; set; } = [];

    public List<InspectionCheck> Checks { get; set; } = [];
    public List<StoredFile> Files { get; set; } = [];

    public bool IsOpen => Status is InspectionStatus.Requested or InspectionStatus.Scheduled;
    public bool HasDecision =>
        Status is InspectionStatus.Released or InspectionStatus.Hold or InspectionStatus.Reinspection;
}

/// <summary>A copy of the checklist line as it read when the visit was requested, with the engineer's finding.</summary>
public class InspectionCheck
{
    public int Id { get; set; }
    public int InspectionId { get; set; }
    public required string Text { get; set; }
    public CheckResult Result { get; set; } = CheckResult.NotChecked;
    public string? Remark { get; set; }
}
