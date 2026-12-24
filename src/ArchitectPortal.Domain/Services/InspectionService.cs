using ArchitectPortal.Domain.Abstractions;
using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ArchitectPortal.Domain.Services;

public class CheckForm
{
    public int Id { get; set; }
    public CheckResult Result { get; set; } = CheckResult.NotChecked;
    public string? Remark { get; set; }
}

public class FindingsForm
{
    public int? DrawingId { get; set; }
    public DateOnly? InspectedOn { get; set; }
    public string? Observations { get; set; }
    public string? ResponsibleParty { get; set; }
    public DateOnly? CorrectionDue { get; set; }
    public List<CheckForm> Checks { get; set; } = [];
}

/// <summary>Where one stage of one plot stands. Blocker says why a visit cannot be requested; null means it can.</summary>
public record StageState(InspectionStage Stage, Inspection? Latest, IReadOnlyList<Inspection> Visits, string? Blocker)
{
    public bool Cleared => Latest?.Status is InspectionStatus.Released or InspectionStatus.NotRequired;
    public bool NeedsCorrection => Latest?.Status is InspectionStatus.Hold or InspectionStatus.Reinspection;
}

public record StageRate(string Name, int Visits, int Repeats);

public record InspectionKpis(
    int Requested,
    double? HoursToSchedule,
    int FirstVisits,
    int FirstVisitsReleased,
    double? DaysToClose,
    int Closed,
    IReadOnlyList<StageRate> ByStage,
    IReadOnlyList<StageRate> ByProject
);

/// <summary>Site inspections at the defined hold points, against the drawings the department issued.</summary>
public class InspectionService
{
    private const int MaxFilesPerForm = 10;

    private readonly IPortalDb _db;
    private readonly FileService _files;
    private readonly NotificationService _notify;
    private readonly PortalClock _clock;
    private readonly ICurrentUser _user;

    public InspectionService(
        IPortalDb db,
        FileService files,
        NotificationService notify,
        PortalClock clock,
        ICurrentUser user
    )
    {
        _db = db;
        _files = files;
        _notify = notify;
        _clock = clock;
        _user = user;
    }

    // ---- Where each stage stands ----

    public async Task<IReadOnlyList<StageState>> StagesAsync(int requestId, CancellationToken ct = default)
    {
        var request = await _db
            .Requests.AsNoTracking()
            .Include(x => x.Drawings)
            .FirstOrDefaultAsync(x => x.Id == requestId, ct);
        if (request == null)
        {
            throw new NotFoundException();
        }

        return await StagesAsync(request, ct);
    }

    private async Task<IReadOnlyList<StageState>> StagesAsync(ArchRequest request, CancellationToken ct)
    {
        var visits = await _db
            .Inspections.AsNoTracking()
            .Where(i => i.RequestId == request.Id)
            .OrderBy(i => i.Id)
            .ToListAsync(ct);
        var used = visits.Select(v => v.StageId).ToHashSet();
        var stages = await _db
            .InspectionStages.AsNoTracking()
            .Where(s => s.Active || used.Contains(s.Id))
            .OrderBy(s => s.SortOrder)
            .ThenBy(s => s.Id)
            .ToListAsync(ct);

        string? waitingFor = null;
        var result = new List<StageState>();
        foreach (var stage in stages)
        {
            var all = visits.Where(v => v.StageId == stage.Id).ToList();
            var latest = all.LastOrDefault(v => v.Status != InspectionStatus.Cancelled);
            var blocker = FindBlocker(request, stage, latest, waitingFor);
            var state = new StageState(stage, latest, all, blocker);
            result.Add(state);

            // The first stage that is not cleared holds up every stage after it.
            if (stage.Active && !state.Cleared && waitingFor == null)
            {
                waitingFor = stage.Name;
            }
        }

        return result;
    }

    /// <summary>Why a visit cannot be requested for this stage now, or null when it can.</summary>
    private static string? FindBlocker(
        ArchRequest request,
        InspectionStage stage,
        Inspection? latest,
        string? waitingFor
    )
    {
        if (request.Status == RequestStatus.Cancelled)
        {
            return "This request is cancelled.";
        }

        if (!request.Drawings.Any(d => d.SharedWithCustomer))
        {
            return "Inspections open once the department has issued a drawing.";
        }

        if (latest != null && IsCleared(latest.Status))
        {
            return "This stage is already cleared.";
        }

        if (latest != null && latest.IsOpen)
        {
            return "A visit is already requested for this stage.";
        }

        if (waitingFor != null)
        {
            return $"{waitingFor} must be released first.";
        }

        if (!stage.Active)
        {
            return "This stage is no longer in use.";
        }

        return null;
    }

    private static bool IsCleared(InspectionStatus status)
    {
        return status == InspectionStatus.Released || status == InspectionStatus.NotRequired;
    }

    // ---- Asking for a visit ----

    /// <summary>With an account, only for that customer's own request. Without one, staff ask on the customer's behalf.</summary>
    public async Task<Inspection> RequestVisitAsync(
        int requestId,
        int stageId,
        int? accountId,
        DateOnly? date,
        VisitSlot slot,
        bool ready,
        string? note,
        IReadOnlyList<UploadedFile> evidence,
        CancellationToken ct = default
    )
    {
        var request = await _db.Requests.Include(x => x.Drawings).FirstOrDefaultAsync(x => x.Id == requestId, ct);
        if (request == null)
        {
            throw new NotFoundException();
        }

        if (accountId != null && request.PortalAccountId != accountId)
        {
            throw new NotFoundException();
        }

        var state = (await StagesAsync(request, ct)).FirstOrDefault(s => s.Stage.Id == stageId);
        if (state == null)
        {
            throw new NotFoundException();
        }

        if (state.Blocker != null)
        {
            throw new DomainRuleException(state.Blocker);
        }

        if (date == null || date < _clock.Today)
        {
            throw new DomainRuleException("Choose a date from today onwards.");
        }

        if (!Enum.IsDefined(slot))
        {
            throw new DomainRuleException("Choose morning or afternoon.");
        }

        if (!ready)
        {
            throw new DomainRuleException("Confirm that the work is ready, uncovered and safe to reach.");
        }

        note = Text(note, 2000, "note");
        if (state.NeedsCorrection && (note == null || evidence.Count == 0))
        {
            throw new DomainRuleException("Say what was corrected and attach a photo or record of it.");
        }

        var customer = accountId != null;
        var inspection = new Inspection
        {
            InspectionNo = $"INS-{_clock.Today.Year}-{await _db.NextInspectionNumberAsync(ct):D5}",
            RequestId = request.Id,
            StageId = stageId,
            VisitNo = state.Visits.Count(v => v.HasDecision) + 1,
            PreferredDate = date,
            PreferredSlot = slot,
            ClientNote = note,
            RequestedBy = _user.Name,
            RequestedByType = customer ? SenderType.Customer : SenderType.Staff,
            RequestedUtc = _clock.UtcNow,
        };
        foreach (
            var item in await _db
                .InspectionStageItems.Where(x => x.StageId == stageId)
                .OrderBy(x => x.SortOrder)
                .ThenBy(x => x.Id)
                .ToListAsync(ct)
        )
        {
            inspection.Checks.Add(new InspectionCheck { Text = item.Text });
        }

        await AttachAsync(
            request,
            inspection,
            evidence,
            FileCategory.InspectionEvidence,
            customer ? SenderType.Customer : SenderType.Staff,
            ct
        );
        _db.Inspections.Add(inspection);
        // The page address holds the number the database gives, so the visit is saved before anyone is told.
        await _db.SaveChangesAsync(ct);
        await _notify.StaffAsync(
            request.Id,
            Page(inspection),
            $"{inspection.InspectionNo}: visit requested",
            $"{state.Stage.Name}, {Plot(request)}",
            ct,
            StaffRole.StructuralEngineer,
            StaffRole.DepartmentHead
        );
        if (!customer)
        {
            _notify.Customer(request, $"Site visit requested: {state.Stage.Name}", null, Page(inspection));
        }

        await _notify.SaveAndPublishAsync(request, ct);
        return inspection;
    }

    public async Task ScheduleAsync(
        int id,
        DateOnly? date,
        VisitSlot slot,
        int engineerId,
        CancellationToken ct = default
    )
    {
        var inspection = await OpenAsync(id, ct);
        if (date == null || date < _clock.Today)
        {
            throw new DomainRuleException("Choose a date from today onwards.");
        }

        if (!Enum.IsDefined(slot))
        {
            throw new DomainRuleException("Choose morning or afternoon.");
        }

        if (
            !await _db.StaffUsers.AnyAsync(
                u => u.Id == engineerId && u.Active && u.Role == StaffRole.StructuralEngineer,
                ct
            )
        )
        {
            throw new DomainRuleException("Choose a structural engineer.");
        }

        inspection.ScheduledDate = date;
        inspection.ScheduledSlot = slot;
        inspection.EngineerId = engineerId;
        inspection.Status = InspectionStatus.Scheduled;
        inspection.ScheduledUtc ??= _clock.UtcNow;
        var when = $"{date:dd MMM yyyy}, {slot.Label().ToLowerInvariant()}";
        _notify.StaffMember(
            engineerId,
            inspection.RequestId,
            Page(inspection),
            $"{inspection.InspectionNo}: visit assigned to you",
            $"{inspection.Stage!.Name}, {Plot(inspection.Request!)}, {when}"
        );
        _notify.Customer(inspection.Request!, $"Site visit arranged: {inspection.Stage.Name}", when, Page(inspection));
        await _notify.SaveAndPublishAsync(inspection.Request!, ct);
    }

    public async Task CancelAsync(int id, int? accountId, string? reason, CancellationToken ct = default)
    {
        if (
            accountId != null
            && !await _db.Inspections.AnyAsync(x => x.Id == id && x.Request!.PortalAccountId == accountId, ct)
        )
        {
            throw new NotFoundException();
        }

        var inspection = await OpenAsync(id, ct);
        reason = Text(reason, 1000, "reason");
        if (reason == null)
        {
            throw new DomainRuleException("Give a reason for cancelling the visit.");
        }

        Close(inspection, InspectionStatus.Cancelled, reason);
        if (accountId == null)
        {
            _notify.Customer(
                inspection.Request!,
                $"Site visit cancelled: {inspection.Stage!.Name}",
                reason,
                Page(inspection)
            );
        }
        else
        {
            await _notify.StaffAsync(
                inspection.RequestId,
                Page(inspection),
                $"{inspection.InspectionNo}: cancelled by the customer",
                reason,
                ct,
                StaffRole.StructuralEngineer,
                StaffRole.DepartmentHead
            );
        }

        await _notify.SaveAndPublishAsync(inspection.Request!, ct);
    }

    /// <summary>Not every stage applies to every building. The engineer says so in writing.</summary>
    public async Task SetAsideAsync(int requestId, int stageId, string? reason, CancellationToken ct = default)
    {
        var request = await _db.Requests.Include(x => x.Drawings).FirstOrDefaultAsync(x => x.Id == requestId, ct);
        if (request == null)
        {
            throw new NotFoundException();
        }

        var state = (await StagesAsync(request, ct)).FirstOrDefault(s => s.Stage.Id == stageId);
        if (state == null)
        {
            throw new NotFoundException();
        }

        if (state.Blocker != null)
        {
            throw new DomainRuleException(state.Blocker);
        }

        if (state.NeedsCorrection)
        {
            throw new DomainRuleException("This stage has an open finding, so it needs a new visit.");
        }

        reason = Text(reason, 1000, "reason");
        if (reason == null)
        {
            throw new DomainRuleException("Say why this stage is not needed.");
        }

        var inspection = new Inspection
        {
            InspectionNo = $"INS-{_clock.Today.Year}-{await _db.NextInspectionNumberAsync(ct):D5}",
            RequestId = request.Id,
            StageId = stageId,
            RequestedBy = _user.Name,
            RequestedByType = SenderType.Staff,
            RequestedUtc = _clock.UtcNow,
        };
        Close(inspection, InspectionStatus.NotRequired, reason);
        _db.Inspections.Add(inspection);
        _notify.Customer(
            request,
            $"{state.Stage.Name}: no inspection needed",
            reason,
            $"/requests/{request.Id}/inspections"
        );
        await _notify.SaveAndPublishAsync(request, ct);
    }

    // ---- At the site ----

    /// <summary>Keeps what the engineer has so far. The customer sees none of it before the decision.</summary>
    public async Task SaveFindingsAsync(
        int id,
        FindingsForm findings,
        IReadOnlyList<UploadedFile> photos,
        CancellationToken ct = default
    )
    {
        var inspection = await AssignedAsync(id, ct);
        if (
            findings.DrawingId != null
            && !await _db.Drawings.AnyAsync(
                d => d.Id == findings.DrawingId && d.RequestId == inspection.RequestId && d.SharedWithCustomer,
                ct
            )
        )
        {
            throw new DomainRuleException("Choose one of the drawings issued to the customer.");
        }

        if (findings.InspectedOn > _clock.Today)
        {
            throw new DomainRuleException("The inspection date cannot be in the future.");
        }

        inspection.DrawingId = findings.DrawingId;
        inspection.InspectedOn = findings.InspectedOn;
        inspection.CorrectionDue = findings.CorrectionDue;
        inspection.Observations = Text(findings.Observations, 4000, "observations");
        inspection.ResponsibleParty = Text(findings.ResponsibleParty, 200, "responsible party");
        foreach (var form in findings.Checks)
        {
            var check = inspection.Checks.FirstOrDefault(c => c.Id == form.Id);
            if (check == null)
            {
                throw new NotFoundException();
            }

            if (!Enum.IsDefined(form.Result))
            {
                throw new DomainRuleException("Choose a result for each check.");
            }

            check.Result = form.Result;
            check.Remark = Text(form.Remark, 1000, "remark");
        }

        await AttachAsync(inspection.Request!, inspection, photos, FileCategory.InspectionPhoto, SenderType.Staff, ct);
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>The written decision. It is final: a changed mind means a new visit.</summary>
    public async Task DecideAsync(int id, InspectionStatus decision, CancellationToken ct = default)
    {
        var inspection = await AssignedAsync(id, ct);
        if (decision is not (InspectionStatus.Released or InspectionStatus.Hold or InspectionStatus.Reinspection))
        {
            throw new DomainRuleException("Choose Pass, Hold or Re-inspection.");
        }

        var missing = new List<string>();
        if (inspection.InspectedOn == null)
        {
            missing.Add("the inspection date");
        }

        if (inspection.DrawingId == null)
        {
            missing.Add("the drawing revision used at the site");
        }

        if (!inspection.Files.Any(x => x.Category == FileCategory.InspectionPhoto))
        {
            missing.Add("at least one site photo");
        }

        if (decision == InspectionStatus.Released)
        {
            if (inspection.Checks.Any(c => c.Result == CheckResult.NotChecked))
            {
                missing.Add("a result for every check");
            }
        }
        else
        {
            if (inspection.Observations == null)
            {
                missing.Add("your observations");
            }

            if (inspection.ResponsibleParty == null)
            {
                missing.Add("who must correct it");
            }

            if (inspection.CorrectionDue == null)
            {
                missing.Add("the date to correct it by");
            }
        }

        if (missing.Count > 0)
        {
            throw new DomainRuleException(
                $"Your findings are saved, but no decision is recorded yet. Still needed: {string.Join(", ", missing)}."
            );
        }

        if (decision == InspectionStatus.Released)
        {
            if (inspection.Checks.Any(c => c.Result == CheckResult.Deviation))
            {
                throw new DomainRuleException(
                    "Your findings are saved, but the stage cannot be released while a check shows a deviation. Choose Hold or Re-inspection."
                );
            }

            var used = inspection.Drawing!;
            if (
                await _db.Drawings.AnyAsync(
                    d =>
                        d.RequestId == inspection.RequestId
                        && d.Title == used.Title
                        && d.SharedWithCustomer
                        && d.Version > used.Version,
                    ct
                )
            )
            {
                throw new DomainRuleException(
                    "Your findings are saved, but the stage cannot be released against a superseded drawing."
                );
            }
        }
        else if (inspection.CorrectionDue < inspection.InspectedOn)
        {
            throw new DomainRuleException("The correction date is before the inspection.");
        }

        Close(inspection, decision, null);
        var request = inspection.Request!;
        var title = decision switch
        {
            InspectionStatus.Released => $"{inspection.Stage!.Name}: released",
            InspectionStatus.Hold => $"{inspection.Stage!.Name}: on hold. Stop the affected work",
            _ => $"{inspection.Stage!.Name}: re-inspection needed",
        };
        _notify.Customer(request, title, inspection.Observations, Page(inspection));
        if (decision == InspectionStatus.Hold)
        {
            await _notify.StaffAsync(
                request.Id,
                Page(inspection),
                $"{inspection.InspectionNo}: hold",
                $"{inspection.Stage.Name}, {Plot(request)}. {inspection.Observations}",
                ct,
                StaffRole.DepartmentHead
            );
        }

        await _notify.SaveAndPublishAsync(request, ct);
    }

    // ---- Checklists ----

    /// <summary>One check on each line. Visits already requested keep the list they started with.</summary>
    public async Task SaveStageAsync(
        int id,
        string? name,
        string? scope,
        int sortOrder,
        bool active,
        string? items,
        CancellationToken ct = default
    )
    {
        name = Text(name, 200, "stage name");
        if (name == null)
        {
            throw new DomainRuleException("Enter the stage name.");
        }

        var lines = (items ?? "")
            .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Distinct()
            .ToList();
        if (lines.Count == 0)
        {
            throw new DomainRuleException("Write at least one check.");
        }

        if (lines.Any(l => l.Length > 500))
        {
            throw new DomainRuleException("A check can have up to 500 characters.");
        }

        if (await _db.InspectionStages.AnyAsync(s => s.Name == name && s.Id != id, ct))
        {
            throw new DomainRuleException("That stage already exists.");
        }

        InspectionStage? stage;
        if (id == 0)
        {
            stage = new InspectionStage { Name = name };
            _db.InspectionStages.Add(stage);
        }
        else
        {
            stage = await _db.InspectionStages.Include(s => s.Items).FirstOrDefaultAsync(s => s.Id == id, ct);
            if (stage == null)
            {
                throw new NotFoundException();
            }
        }

        stage.Name = name;
        stage.Scope = Text(scope, 1000, "scope");
        stage.SortOrder = sortOrder;
        stage.Active = active;
        // Remove the checks that are no longer in the list.
        var removed = stage.Items.Where(x => !lines.Contains(x.Text)).ToList();
        foreach (var item in removed)
        {
            _db.InspectionStageItems.Remove(item);
        }

        // Add the new ones, and number them all in the order they were written.
        var sortOrderOfItem = 0;
        foreach (var line in lines)
        {
            var item = stage.Items.FirstOrDefault(x => x.Text == line);
            if (item == null)
            {
                item = new InspectionStageItem { Text = line };
                stage.Items.Add(item);
            }

            sortOrderOfItem += 10;
            item.SortOrder = sortOrderOfItem;
        }

        await _db.SaveChangesAsync(ct);
    }

    // ---- Measures ----

    public async Task<InspectionKpis> KpisAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        var start = _clock.StartOfDayUtc(from);
        var end = _clock.StartOfDayUtc(to.AddDays(1));
        var rows = await _db
            .Inspections.AsNoTracking()
            .Where(i => i.Status != InspectionStatus.NotRequired)
            .Select(i => new
            {
                i.RequestId,
                i.StageId,
                Stage = i.Stage!.Name,
                i.Stage.SortOrder,
                Project = i.Request!.ProjectName,
                i.VisitNo,
                i.Status,
                i.RequestedUtc,
                i.ScheduledUtc,
                i.DecidedUtc,
                HasFinding = i.Status == InspectionStatus.Hold || i.Status == InspectionStatus.Reinspection,
            })
            .ToListAsync(ct);
        var asked = rows.Where(i => i.RequestedUtc >= start && i.RequestedUtc < end).ToList();
        var decided = rows.Where(i =>
                i.Status is InspectionStatus.Released or InspectionStatus.Hold or InspectionStatus.Reinspection
                && i.DecidedUtc >= start
                && i.DecidedUtc < end
            )
            .ToList();
        var first = decided.Where(i => i.VisitNo == 1).ToList();
        // A finding closes when its stage is released. It runs from the first finding, not the last.
        var daysToClose = new List<double>();
        foreach (var release in decided.Where(i => i.Status == InspectionStatus.Released && i.VisitNo > 1))
        {
            var firstFinding = rows.First(x =>
                x.RequestId == release.RequestId && x.StageId == release.StageId && x.HasFinding && x.VisitNo == 1
            );
            var timeToClose = release.DecidedUtc!.Value - firstFinding.DecidedUtc!.Value;
            daysToClose.Add(timeToClose.TotalDays);
        }

        var hoursToSchedule = asked
            .Where(i => i.ScheduledUtc != null)
            .Select(i => (i.ScheduledUtc!.Value - i.RequestedUtc).TotalHours)
            .ToList();
        var byStage = decided
            .GroupBy(i => new { i.SortOrder, i.Stage })
            .OrderBy(g => g.Key.SortOrder)
            .ThenBy(g => g.Key.Stage)
            .Select(g => new StageRate(g.Key.Stage, g.Count(), g.Count(i => i.VisitNo > 1)))
            .ToList();
        var byProject = decided
            .GroupBy(i => i.Project)
            .OrderBy(g => g.Key)
            .Select(g => new StageRate(g.Key, g.Count(), g.Count(i => i.VisitNo > 1)))
            .ToList();

        return new InspectionKpis(
            Requested: asked.Count,
            HoursToSchedule: Average(hoursToSchedule),
            FirstVisits: first.Count,
            FirstVisitsReleased: first.Count(i => i.Status == InspectionStatus.Released),
            DaysToClose: Average(daysToClose),
            Closed: daysToClose.Count,
            ByStage: byStage,
            ByProject: byProject
        );
    }

    /// <summary>Null when there is nothing to average yet.</summary>
    private static double? Average(List<double> values)
    {
        if (values.Count == 0)
        {
            return null;
        }

        return values.Average();
    }

    // ---- Shared ----

    private async Task<Inspection> OpenAsync(int id, CancellationToken ct)
    {
        var inspection = await _db
            .Inspections.Include(x => x.Request)
            .Include(x => x.Stage)
            .Include(x => x.Checks)
            .Include(x => x.Files)
            .Include(x => x.Drawing)
            .FirstOrDefaultAsync(x => x.Id == id, ct);
        if (inspection == null)
        {
            throw new NotFoundException();
        }

        if (!inspection.IsOpen)
        {
            throw new DomainRuleException($"This visit is closed: {inspection.Status.Label().ToLowerInvariant()}.");
        }

        return inspection;
    }

    /// <summary>Findings and the release come from the engineer on the visit. The department head may stand in.</summary>
    private async Task<Inspection> AssignedAsync(int id, CancellationToken ct)
    {
        var inspection = await OpenAsync(id, ct);
        if (inspection.Status != InspectionStatus.Scheduled)
        {
            throw new DomainRuleException("Arrange the visit first.");
        }

        if (
            inspection.EngineerId != _user.StaffId
            && !await _db.StaffUsers.AnyAsync(u => u.Id == _user.StaffId && u.Role == StaffRole.DepartmentHead, ct)
        )
        {
            throw new DomainRuleException(
                "Only the engineer assigned to this visit, or the department head, can record findings."
            );
        }

        return inspection;
    }

    private void Close(Inspection inspection, InspectionStatus status, string? reason)
    {
        inspection.Status = status;
        inspection.Reason = reason;
        inspection.DecidedBy = _user.Name;
        inspection.DecidedUtc = _clock.UtcNow;
    }

    private async Task AttachAsync(
        ArchRequest request,
        Inspection inspection,
        IReadOnlyList<UploadedFile> uploads,
        FileCategory category,
        SenderType by,
        CancellationToken ct
    )
    {
        if (uploads.Count > MaxFilesPerForm)
        {
            throw new DomainRuleException($"Attach up to {MaxFilesPerForm} files at a time.");
        }

        foreach (var upload in uploads)
        {
            inspection.Files.Add(await _files.StoreAsync(request, upload, category, by, _user.Name, ct));
        }
    }

    private static string Page(Inspection inspection) => $"/inspections/{inspection.Id}";

    private static string Plot(ArchRequest request)
    {
        return $"plot {request.PlotNo} block {request.Block}, {request.ProjectName}";
    }

    private static string? Text(string? value, int max, string what)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var text = value.Trim();
        if (text.Length > max)
        {
            throw new DomainRuleException($"The {what} can have up to {max:N0} characters.");
        }

        return text;
    }
}
