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
    int Requested, double? HoursToSchedule, int FirstVisits, int FirstVisitsReleased, double? DaysToClose, int Closed,
    IReadOnlyList<StageRate> ByStage, IReadOnlyList<StageRate> ByProject);

/// <summary>Site inspections at the defined hold points, against the drawings the department issued.</summary>
public class InspectionService(IPortalDb db, FileService files, NotificationService notify, PortalClock clock, ICurrentUser user)
{
    private const int MaxFilesPerForm = 10;

    // ---- Where each stage stands ----

    public async Task<IReadOnlyList<StageState>> StagesAsync(int requestId, CancellationToken ct = default)
    {
        var r = await db.Requests.AsNoTracking().Include(x => x.Drawings).FirstOrDefaultAsync(x => x.Id == requestId, ct) ?? throw new NotFoundException();
        return await StagesAsync(r, ct);
    }

    private async Task<IReadOnlyList<StageState>> StagesAsync(ArchRequest r, CancellationToken ct)
    {
        var visits = await db.Inspections.AsNoTracking().Where(i => i.RequestId == r.Id).OrderBy(i => i.Id).ToListAsync(ct);
        var used = visits.Select(v => v.StageId).ToHashSet();
        var stages = await db.InspectionStages.AsNoTracking().Where(s => s.Active || used.Contains(s.Id)).OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync(ct);

        var noVisits = r.Status == RequestStatus.Cancelled ? "This request is cancelled."
            : !r.Drawings.Any(d => d.SharedWithCustomer) ? "Inspections open once the department has issued a drawing." : null;
        string? waitingFor = null;
        var result = new List<StageState>();
        foreach (var s in stages)
        {
            var all = visits.Where(v => v.StageId == s.Id).ToList();
            var latest = all.LastOrDefault(v => v.Status != InspectionStatus.Cancelled);
            var state = new StageState(s, latest, all, null);
            var blocker = noVisits
                ?? (state.Cleared ? "This stage is already cleared." : latest is { IsOpen: true } ? "A visit is already requested for this stage." : null)
                ?? (waitingFor != null ? $"{waitingFor} must be released first." : !s.Active ? "This stage is no longer in use." : null);
            result.Add(state with { Blocker = blocker });
            if (s.Active && !state.Cleared) waitingFor ??= s.Name;
        }
        return result;
    }

    // ---- Asking for a visit ----

    /// <summary>With an account, only for that customer's own request. Without one, staff ask on the customer's behalf.</summary>
    public async Task<Inspection> RequestVisitAsync(int requestId, int stageId, int? accountId, DateOnly? date, VisitSlot slot, bool ready, string? note,
        IReadOnlyList<UploadedFile> evidence, CancellationToken ct = default)
    {
        var r = await db.Requests.Include(x => x.Drawings).FirstOrDefaultAsync(x => x.Id == requestId, ct) ?? throw new NotFoundException();
        if (accountId != null && r.PortalAccountId != accountId) throw new NotFoundException();
        var state = (await StagesAsync(r, ct)).FirstOrDefault(s => s.Stage.Id == stageId) ?? throw new NotFoundException();
        if (state.Blocker != null) throw new DomainRuleException(state.Blocker);
        if (date is not { } day || day < clock.Today) throw new DomainRuleException("Choose a date from today onwards.");
        if (!Enum.IsDefined(slot)) throw new DomainRuleException("Choose morning or afternoon.");
        if (!ready) throw new DomainRuleException("Confirm that the work is ready, uncovered and safe to reach.");
        note = Text(note, 2000, "note");
        if (state.NeedsCorrection && (note == null || evidence.Count == 0))
            throw new DomainRuleException("Say what was corrected and attach a photo or record of it.");

        var customer = accountId != null;
        var i = new Inspection
        {
            InspectionNo = $"INS-{clock.Today.Year}-{await db.NextInspectionNumberAsync(ct):D5}", RequestId = r.Id, StageId = stageId,
            VisitNo = state.Visits.Count(v => v.HasDecision) + 1, PreferredDate = day, PreferredSlot = slot, ClientNote = note,
            RequestedBy = user.Name, RequestedByType = customer ? SenderType.Customer : SenderType.Staff, RequestedUtc = clock.UtcNow
        };
        foreach (var item in await db.InspectionStageItems.Where(x => x.StageId == stageId).OrderBy(x => x.SortOrder).ThenBy(x => x.Id).ToListAsync(ct))
            i.Checks.Add(new InspectionCheck { Text = item.Text });
        await AttachAsync(r, i, evidence, FileCategory.InspectionEvidence, customer ? SenderType.Customer : SenderType.Staff, ct);
        db.Inspections.Add(i);
        // The page address holds the number the database gives, so the visit is saved before anyone is told.
        await db.SaveChangesAsync(ct);
        await notify.StaffAsync(r.Id, Page(i), $"{i.InspectionNo}: visit requested", $"{state.Stage.Name}, {Plot(r)}", ct,
            StaffRole.StructuralEngineer, StaffRole.DepartmentHead);
        if (!customer) notify.Customer(r, $"Site visit requested: {state.Stage.Name}", null, Page(i));
        await notify.SaveAndPublishAsync(r, ct);
        return i;
    }

    public async Task ScheduleAsync(int id, DateOnly? date, VisitSlot slot, int engineerId, CancellationToken ct = default)
    {
        var i = await OpenAsync(id, ct);
        if (date is not { } day || day < clock.Today) throw new DomainRuleException("Choose a date from today onwards.");
        if (!Enum.IsDefined(slot)) throw new DomainRuleException("Choose morning or afternoon.");
        if (!await db.StaffUsers.AnyAsync(u => u.Id == engineerId && u.Active && u.Role == StaffRole.StructuralEngineer, ct))
            throw new DomainRuleException("Choose a structural engineer.");
        (i.ScheduledDate, i.ScheduledSlot, i.EngineerId, i.Status) = (day, slot, engineerId, InspectionStatus.Scheduled);
        i.ScheduledUtc ??= clock.UtcNow;
        var when = $"{day:dd MMM yyyy}, {slot.Label().ToLowerInvariant()}";
        notify.StaffMember(engineerId, i.RequestId, Page(i), $"{i.InspectionNo}: visit assigned to you", $"{i.Stage!.Name}, {Plot(i.Request!)}, {when}");
        notify.Customer(i.Request!, $"Site visit arranged: {i.Stage.Name}", when, Page(i));
        await notify.SaveAndPublishAsync(i.Request!, ct);
    }

    public async Task CancelAsync(int id, int? accountId, string? reason, CancellationToken ct = default)
    {
        if (accountId != null && !await db.Inspections.AnyAsync(x => x.Id == id && x.Request!.PortalAccountId == accountId, ct)) throw new NotFoundException();
        var i = await OpenAsync(id, ct);
        reason = Text(reason, 1000, "reason") ?? throw new DomainRuleException("Give a reason for cancelling the visit.");
        Close(i, InspectionStatus.Cancelled, reason);
        if (accountId == null) notify.Customer(i.Request!, $"Site visit cancelled: {i.Stage!.Name}", reason, Page(i));
        else await notify.StaffAsync(i.RequestId, Page(i), $"{i.InspectionNo}: cancelled by the customer", reason, ct, StaffRole.StructuralEngineer, StaffRole.DepartmentHead);
        await notify.SaveAndPublishAsync(i.Request!, ct);
    }

    /// <summary>Not every stage applies to every building. The engineer says so in writing.</summary>
    public async Task SetAsideAsync(int requestId, int stageId, string? reason, CancellationToken ct = default)
    {
        var r = await db.Requests.Include(x => x.Drawings).FirstOrDefaultAsync(x => x.Id == requestId, ct) ?? throw new NotFoundException();
        var state = (await StagesAsync(r, ct)).FirstOrDefault(s => s.Stage.Id == stageId) ?? throw new NotFoundException();
        if (state.Blocker != null) throw new DomainRuleException(state.Blocker);
        if (state.NeedsCorrection) throw new DomainRuleException("This stage has an open finding, so it needs a new visit.");
        reason = Text(reason, 1000, "reason") ?? throw new DomainRuleException("Say why this stage is not needed.");
        var i = new Inspection
        {
            InspectionNo = $"INS-{clock.Today.Year}-{await db.NextInspectionNumberAsync(ct):D5}", RequestId = r.Id, StageId = stageId,
            RequestedBy = user.Name, RequestedByType = SenderType.Staff, RequestedUtc = clock.UtcNow
        };
        Close(i, InspectionStatus.NotRequired, reason);
        db.Inspections.Add(i);
        notify.Customer(r, $"{state.Stage.Name}: no inspection needed", reason, $"/requests/{r.Id}/inspections");
        await notify.SaveAndPublishAsync(r, ct);
    }

    // ---- At the site ----

    /// <summary>Keeps what the engineer has so far. The customer sees none of it before the decision.</summary>
    public async Task SaveFindingsAsync(int id, FindingsForm f, IReadOnlyList<UploadedFile> photos, CancellationToken ct = default)
    {
        var i = await AssignedAsync(id, ct);
        if (f.DrawingId != null && !await db.Drawings.AnyAsync(d => d.Id == f.DrawingId && d.RequestId == i.RequestId && d.SharedWithCustomer, ct))
            throw new DomainRuleException("Choose one of the drawings issued to the customer.");
        if (f.InspectedOn > clock.Today) throw new DomainRuleException("The inspection date cannot be in the future.");
        (i.DrawingId, i.InspectedOn, i.CorrectionDue) = (f.DrawingId, f.InspectedOn, f.CorrectionDue);
        i.Observations = Text(f.Observations, 4000, "observations");
        i.ResponsibleParty = Text(f.ResponsibleParty, 200, "responsible party");
        foreach (var form in f.Checks)
        {
            var check = i.Checks.FirstOrDefault(c => c.Id == form.Id) ?? throw new NotFoundException();
            if (!Enum.IsDefined(form.Result)) throw new DomainRuleException("Choose a result for each check.");
            (check.Result, check.Remark) = (form.Result, Text(form.Remark, 1000, "remark"));
        }
        await AttachAsync(i.Request!, i, photos, FileCategory.InspectionPhoto, SenderType.Staff, ct);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>The written decision. It is final: a changed mind means a new visit.</summary>
    public async Task DecideAsync(int id, InspectionStatus decision, CancellationToken ct = default)
    {
        var i = await AssignedAsync(id, ct);
        if (decision is not (InspectionStatus.Released or InspectionStatus.Hold or InspectionStatus.Reinspection))
            throw new DomainRuleException("Choose Pass, Hold or Re-inspection.");
        var missing = new List<string>();
        if (i.InspectedOn == null) missing.Add("the inspection date");
        if (i.DrawingId == null) missing.Add("the drawing revision used at the site");
        if (!i.Files.Any(x => x.Category == FileCategory.InspectionPhoto)) missing.Add("at least one site photo");
        if (decision == InspectionStatus.Released)
        {
            if (i.Checks.Any(c => c.Result == CheckResult.NotChecked)) missing.Add("a result for every check");
        }
        else
        {
            if (i.Observations == null) missing.Add("your observations");
            if (i.ResponsibleParty == null) missing.Add("who must correct it");
            if (i.CorrectionDue == null) missing.Add("the date to correct it by");
        }
        if (missing.Count > 0) throw new DomainRuleException($"Your findings are saved, but no decision is recorded yet. Still needed: {string.Join(", ", missing)}.");

        if (decision == InspectionStatus.Released)
        {
            if (i.Checks.Any(c => c.Result == CheckResult.Deviation))
                throw new DomainRuleException("Your findings are saved, but the stage cannot be released while a check shows a deviation. Choose Hold or Re-inspection.");
            var used = i.Drawing!;
            if (await db.Drawings.AnyAsync(d => d.RequestId == i.RequestId && d.Title == used.Title && d.SharedWithCustomer && d.Version > used.Version, ct))
                throw new DomainRuleException("Your findings are saved, but the stage cannot be released against a superseded drawing.");
        }
        else if (i.CorrectionDue < i.InspectedOn) throw new DomainRuleException("The correction date is before the inspection.");

        Close(i, decision, null);
        var r = i.Request!;
        var title = decision switch
        {
            InspectionStatus.Released => $"{i.Stage!.Name}: released",
            InspectionStatus.Hold => $"{i.Stage!.Name}: on hold. Stop the affected work",
            _ => $"{i.Stage!.Name}: re-inspection needed"
        };
        notify.Customer(r, title, i.Observations, Page(i));
        if (decision == InspectionStatus.Hold) await notify.StaffAsync(r.Id, Page(i), $"{i.InspectionNo}: hold", $"{i.Stage.Name}, {Plot(r)}. {i.Observations}", ct, StaffRole.DepartmentHead);
        await notify.SaveAndPublishAsync(r, ct);
    }

    // ---- Checklists ----

    /// <summary>One check on each line. Visits already requested keep the list they started with.</summary>
    public async Task SaveStageAsync(int id, string? name, string? scope, int sortOrder, bool active, string? items, CancellationToken ct = default)
    {
        name = Text(name, 200, "stage name") ?? throw new DomainRuleException("Enter the stage name.");
        var lines = (items ?? "").Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Distinct().ToList();
        if (lines.Count == 0) throw new DomainRuleException("Write at least one check.");
        if (lines.Any(l => l.Length > 500)) throw new DomainRuleException("A check can have up to 500 characters.");
        if (await db.InspectionStages.AnyAsync(s => s.Name == name && s.Id != id, ct)) throw new DomainRuleException("That stage already exists.");
        InspectionStage stage;
        if (id == 0) db.InspectionStages.Add(stage = new InspectionStage { Name = name });
        else stage = await db.InspectionStages.Include(s => s.Items).FirstOrDefaultAsync(s => s.Id == id, ct) ?? throw new NotFoundException();
        (stage.Name, stage.Scope, stage.SortOrder, stage.Active) = (name, Text(scope, 1000, "scope"), sortOrder, active);
        foreach (var gone in stage.Items.Where(x => !lines.Contains(x.Text)).ToList()) db.InspectionStageItems.Remove(gone);
        for (var n = 0; n < lines.Count; n++)
        {
            var item = stage.Items.FirstOrDefault(x => x.Text == lines[n]);
            if (item == null) stage.Items.Add(item = new InspectionStageItem { Text = lines[n] });
            item.SortOrder = (n + 1) * 10;
        }
        await db.SaveChangesAsync(ct);
    }

    // ---- Measures ----

    public async Task<InspectionKpis> KpisAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        var (start, end) = (clock.StartOfDayUtc(from), clock.StartOfDayUtc(to.AddDays(1)));
        var rows = await db.Inspections.AsNoTracking().Where(i => i.Status != InspectionStatus.NotRequired)
            .Select(i => new { i.RequestId, i.StageId, Stage = i.Stage!.Name, i.Stage.SortOrder, Project = i.Request!.ProjectName, i.VisitNo, i.Status, i.RequestedUtc, i.ScheduledUtc, i.DecidedUtc })
            .ToListAsync(ct);
        var asked = rows.Where(i => i.RequestedUtc >= start && i.RequestedUtc < end).ToList();
        var decided = rows.Where(i => i.Status is InspectionStatus.Released or InspectionStatus.Hold or InspectionStatus.Reinspection
            && i.DecidedUtc >= start && i.DecidedUtc < end).ToList();
        var first = decided.Where(i => i.VisitNo == 1).ToList();
        // A finding closes when its stage is released. It runs from the first finding, not the last.
        var closed = decided.Where(i => i.Status == InspectionStatus.Released && i.VisitNo > 1)
            .Select(i => (i.DecidedUtc!.Value - rows.Where(x => x.RequestId == i.RequestId && x.StageId == i.StageId && x.VisitNo == 1
                && x.Status is InspectionStatus.Hold or InspectionStatus.Reinspection).Min(x => x.DecidedUtc!.Value)).TotalDays).ToList();
        static double? Average(IEnumerable<double> v) => v.Any() ? v.Average() : null;
        return new InspectionKpis(
            asked.Count, Average(asked.Where(i => i.ScheduledUtc != null).Select(i => (i.ScheduledUtc!.Value - i.RequestedUtc).TotalHours)),
            first.Count, first.Count(i => i.Status == InspectionStatus.Released), Average(closed), closed.Count,
            decided.GroupBy(i => (i.SortOrder, i.Stage)).OrderBy(g => g.Key).Select(g => new StageRate(g.Key.Stage, g.Count(), g.Count(i => i.VisitNo > 1))).ToList(),
            decided.GroupBy(i => i.Project).OrderBy(g => g.Key).Select(g => new StageRate(g.Key, g.Count(), g.Count(i => i.VisitNo > 1))).ToList());
    }

    // ---- Shared ----

    private async Task<Inspection> OpenAsync(int id, CancellationToken ct)
    {
        var i = await db.Inspections.Include(x => x.Request).Include(x => x.Stage).Include(x => x.Checks).Include(x => x.Files).Include(x => x.Drawing)
            .FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException();
        return i.IsOpen ? i : throw new DomainRuleException($"This visit is closed: {i.Status.Label().ToLowerInvariant()}.");
    }

    /// <summary>Findings and the release come from the engineer on the visit. The department head may stand in.</summary>
    private async Task<Inspection> AssignedAsync(int id, CancellationToken ct)
    {
        var i = await OpenAsync(id, ct);
        if (i.Status != InspectionStatus.Scheduled) throw new DomainRuleException("Arrange the visit first.");
        if (i.EngineerId != user.StaffId && !await db.StaffUsers.AnyAsync(u => u.Id == user.StaffId && u.Role == StaffRole.DepartmentHead, ct))
            throw new DomainRuleException("Only the engineer assigned to this visit, or the department head, can record findings.");
        return i;
    }

    private void Close(Inspection i, InspectionStatus status, string? reason) =>
        (i.Status, i.Reason, i.DecidedBy, i.DecidedUtc) = (status, reason, user.Name, clock.UtcNow);

    private async Task AttachAsync(ArchRequest r, Inspection i, IReadOnlyList<UploadedFile> uploads, FileCategory category, SenderType by, CancellationToken ct)
    {
        if (uploads.Count > MaxFilesPerForm) throw new DomainRuleException($"Attach up to {MaxFilesPerForm} files at a time.");
        foreach (var u in uploads) i.Files.Add(await files.StoreAsync(r, u, category, by, user.Name, ct));
    }

    private static string Page(Inspection i) => $"/inspections/{i.Id}";
    private static string Plot(ArchRequest r) => $"plot {r.PlotNo} block {r.Block}, {r.ProjectName}";

    private static string? Text(string? s, int max, string what) => string.IsNullOrWhiteSpace(s) ? null
        : s.Trim().Length > max ? throw new DomainRuleException($"The {what} can have up to {max:N0} characters.") : s.Trim();
}
