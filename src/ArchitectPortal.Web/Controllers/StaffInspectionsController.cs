using ArchitectPortal.Domain.Abstractions;
using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Entities;
using ArchitectPortal.Domain.Services;
using ArchitectPortal.Web.Infrastructure;
using ArchitectPortal.Web.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ArchitectPortal.Web.Controllers;

[Route("staff"), StaffOnly]
public class StaffInspectionsController(IPortalDb db, InspectionService inspections, PortalClock clock) : Controller
{
    private string Today => clock.Today.ToString("yyyy-MM-dd");

    [HttpGet("inspections")]
    public async Task<IActionResult> Index([FromQuery] InspectionFilter f, CancellationToken ct)
    {
        var all = db.Inspections.AsNoTracking().Where(i => i.Status != InspectionStatus.NotRequired);
        var q = all.Include(i => i.Request).Include(i => i.Stage).Include(i => i.Engineer).AsQueryable();
        if (f.Status != null) q = q.Where(i => i.Status == f.Status);
        if (!string.IsNullOrWhiteSpace(f.Project)) q = q.Where(i => i.Request!.ProjectName == f.Project);
        if (f.Mine) q = q.Where(i => i.EngineerId == User.Id() && i.Status == InspectionStatus.Scheduled);
        if (!string.IsNullOrWhiteSpace(f.Q))
        {
            var text = f.Q.Trim();
            q = q.Where(i => i.InspectionNo.Contains(text) || i.Request!.PlotNo == text || i.Request.CustomerName.Contains(text) || i.Request.RequestNo.Contains(text));
        }
        // A finding is settled by the decision on a later visit, not by asking for one.
        if (f.Unresolved) q = q.Where(i => !InspectionQueries.Followed(db).Any(x => x.Id == i.Id));
        var page = Math.Max(1, f.Page);
        var monthStart = clock.StartOfDayUtc(new DateOnly(clock.Today.Year, clock.Today.Month, 1));
        var items = await q.OrderBy(i => i.Status == InspectionStatus.Requested ? 0 : i.Status == InspectionStatus.Scheduled ? 1 : 2)
            .ThenByDescending(i => i.Id).Skip((page - 1) * 20).Take(20).ToListAsync(ct);
        var ids = items.Select(i => i.Id).ToList();
        return View(new InspectionListPage(f,
            await db.Requests.Where(r => r.Status != RequestStatus.Cancelled && r.Drawings.Any(d => d.SharedWithCustomer)).Select(r => r.PlotRef).Distinct().CountAsync(ct),
            await all.CountAsync(i => i.Status == InspectionStatus.Requested || i.Status == InspectionStatus.Scheduled, ct),
            await all.Where(i => i.Status == InspectionStatus.Hold).Except(InspectionQueries.Followed(db)).CountAsync(ct),
            await all.CountAsync(i => i.Status == InspectionStatus.Released && i.DecidedUtc >= monthStart, ct),
            await all.Select(i => i.Request!.ProjectName).Distinct().OrderBy(p => p).ToListAsync(ct),
            new Paged<Inspection>(items, page, await q.CountAsync(ct)),
            (await InspectionQueries.Followed(db).Where(i => ids.Contains(i.Id)).Select(i => i.Id).ToListAsync(ct)).ToHashSet()));
    }

    [HttpGet("inspections/kpis")]
    public async Task<IActionResult> Kpis(DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var (start, end) = (from ?? new DateOnly(clock.Today.Year, 1, 1), to ?? clock.Today);
        if (end < start) (start, end) = (end, start);
        return View(new KpiPage(start, end, await inspections.KpisAsync(start, end, ct)));
    }

    [HttpGet("requests/{id:int}/inspections")]
    public async Task<IActionResult> Stages(int id, CancellationToken ct)
    {
        var r = await db.Requests.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        return r == null ? NotFound() : View("InspectionStages", new StagesPage(r, await inspections.StagesAsync(id, ct), false, Today));
    }

    [HttpPost("requests/{id:int}/inspections"), StaffOnly(StaffRole.ArchitectDepartment, StaffRole.StructuralEngineer, StaffRole.DepartmentHead)]
    public async Task<IActionResult> RequestVisit(int id, int stageId, DateOnly? date, VisitSlot slot, bool ready, string? note, List<IFormFile>? files, CancellationToken ct)
    {
        var i = await inspections.RequestVisitAsync(id, stageId, null, date, slot, ready, note, Uploads.Many(files), ct);
        return Done(i.Id, "Visit requested for the customer.");
    }

    [HttpPost("requests/{id:int}/inspections/not-required"), StaffOnly(StaffRole.StructuralEngineer, StaffRole.DepartmentHead)]
    public async Task<IActionResult> SetAside(int id, int stageId, string? reason, CancellationToken ct)
    {
        await inspections.SetAsideAsync(id, stageId, reason, ct);
        TempData["Success"] = "Stage marked as not needed for this plot.";
        return Redirect($"/staff/requests/{id}/inspections");
    }

    [HttpGet("inspections/{id:int}")]
    public async Task<IActionResult> Details(int id, CancellationToken ct)
    {
        var i = await InspectionQueries.Full(db).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (i == null) return NotFound();
        var canRecord = i.Status == InspectionStatus.Scheduled && (i.EngineerId == User.Id() || User.Is(StaffRole.DepartmentHead));
        return View("Inspection", new InspectionPage(i, false, canRecord,
            await db.StaffUsers.AsNoTracking().Where(u => u.Active && u.Role == StaffRole.StructuralEngineer).OrderBy(u => u.FullName).ToListAsync(ct),
            await db.Drawings.AsNoTracking().Include(d => d.File).Where(d => d.RequestId == i.RequestId && d.SharedWithCustomer).OrderBy(d => d.Title).ThenByDescending(d => d.Version).ToListAsync(ct), Today, await InspectionQueries.NextAsync(db, i, ct)));
    }

    [HttpGet("inspections/{id:int}/report")]
    public async Task<IActionResult> Report(int id, CancellationToken ct)
    {
        var i = await InspectionQueries.Full(db).FirstOrDefaultAsync(x => x.Id == id, ct);
        return i is not { HasDecision: true } ? NotFound() : View("InspectionReport", new InspectionPage(i, false, false, [], [], Today));
    }

    [HttpPost("inspections/{id:int}/schedule"), StaffOnly(StaffRole.StructuralEngineer, StaffRole.DepartmentHead, StaffRole.ArchitectDepartment)]
    public async Task<IActionResult> Schedule(int id, DateOnly? date, VisitSlot slot, int engineerId, CancellationToken ct)
    {
        await inspections.ScheduleAsync(id, date, slot, engineerId, ct);
        return Done(id, "Visit arranged. The customer and the engineer are told.");
    }

    [HttpPost("inspections/{id:int}/cancel"), StaffOnly(StaffRole.StructuralEngineer, StaffRole.DepartmentHead, StaffRole.ArchitectDepartment)]
    public async Task<IActionResult> Cancel(int id, string? reason, CancellationToken ct)
    {
        await inspections.CancelAsync(id, null, reason, ct);
        return Done(id, "Visit cancelled. The customer can request a new one.");
    }

    /// <summary>Findings are saved first, so nothing typed at the site is lost when a decision is refused.</summary>
    [HttpPost("inspections/{id:int}/findings"), StaffOnly(StaffRole.StructuralEngineer, StaffRole.DepartmentHead)]
    public async Task<IActionResult> Findings(int id, FindingsForm form, List<IFormFile>? photos, InspectionStatus? decision, CancellationToken ct)
    {
        await inspections.SaveFindingsAsync(id, form, Uploads.Many(photos), ct);
        if (decision == null) return Done(id, "Findings saved. The customer sees them only after your decision.");
        await inspections.DecideAsync(id, decision.Value, ct);
        return Done(id, "Decision recorded. The customer is told.");
    }

    [HttpGet("inspection-stages"), StaffOnly(StaffRole.StructuralEngineer, StaffRole.SystemAdministrator, StaffRole.DepartmentHead)]
    public async Task<IActionResult> Checklists(CancellationToken ct) =>
        View(await db.InspectionStages.AsNoTracking().Include(s => s.Items).OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync(ct));

    [HttpPost("inspection-stages/save"), StaffOnly(StaffRole.StructuralEngineer, StaffRole.SystemAdministrator)]
    public async Task<IActionResult> SaveChecklist(int id, string? name, string? scope, int sortOrder, bool active, string? items, CancellationToken ct)
    {
        await inspections.SaveStageAsync(id, name, scope, sortOrder, active, items, ct);
        TempData["Success"] = "Checklist saved. Visits already requested keep the list they started with.";
        return Redirect("/staff/inspection-stages");
    }

    private RedirectResult Done(int id, string message)
    {
        TempData["Success"] = message;
        return Redirect($"/staff/inspections/{id}");
    }
}

public static class InspectionQueries
{
    public static IQueryable<Inspection> Full(IPortalDb db) => db.Inspections.AsNoTracking().AsSplitQuery()
        .Include(i => i.Request).Include(i => i.Stage).Include(i => i.Engineer)
        .Include(i => i.Drawing).ThenInclude(d => d!.File)
        .Include(i => i.Checks.OrderBy(c => c.Id)).Include(i => i.Files.OrderBy(f => f.Id));

    /// <summary>Visits whose stage was decided again on a later visit.</summary>
    public static IQueryable<Inspection> Followed(IPortalDb db) => db.Inspections.AsNoTracking()
        .Where(i => db.Inspections.Any(x => x.RequestId == i.RequestId && x.StageId == i.StageId && x.VisitNo > i.VisitNo
            && (x.Status == InspectionStatus.Released || x.Status == InspectionStatus.Hold || x.Status == InspectionStatus.Reinspection)));

    /// <summary>The latest decision on the same stage after this visit, if there is one.</summary>
    public static Task<Inspection?> NextAsync(IPortalDb db, Inspection i, CancellationToken ct) => db.Inspections.AsNoTracking()
        .Where(x => x.RequestId == i.RequestId && x.StageId == i.StageId && x.VisitNo > i.VisitNo
            && (x.Status == InspectionStatus.Released || x.Status == InspectionStatus.Hold || x.Status == InspectionStatus.Reinspection))
        .OrderByDescending(x => x.VisitNo).FirstOrDefaultAsync(ct);
}
