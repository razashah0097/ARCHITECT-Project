using ArchitectPortal.Domain.Abstractions;
using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Entities;
using ArchitectPortal.Domain.Services;
using ArchitectPortal.Web.Infrastructure;
using ArchitectPortal.Web.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ArchitectPortal.Web.Controllers;

[Route("staff")]
[StaffOnly]
public class StaffInspectionsController : Controller
{
    private readonly IPortalDb _db;
    private readonly InspectionService _inspections;
    private readonly PortalClock _clock;

    public StaffInspectionsController(IPortalDb db, InspectionService inspections, PortalClock clock)
    {
        _db = db;
        _inspections = inspections;
        _clock = clock;
    }

    private string Today => _clock.Today.ToString("yyyy-MM-dd");

    [HttpGet("inspections")]
    public async Task<IActionResult> Index([FromQuery] InspectionFilter filter, CancellationToken ct)
    {
        var all = _db.Inspections.AsNoTracking().Where(i => i.Status != InspectionStatus.NotRequired);
        var query = all.Include(i => i.Request).Include(i => i.Stage).Include(i => i.Engineer).AsQueryable();
        if (filter.Status != null)
        {
            query = query.Where(i => i.Status == filter.Status);
        }

        if (!string.IsNullOrWhiteSpace(filter.Project))
        {
            query = query.Where(i => i.Request!.ProjectName == filter.Project);
        }

        if (filter.Mine)
        {
            query = query.Where(i => i.EngineerId == User.Id() && i.Status == InspectionStatus.Scheduled);
        }

        if (!string.IsNullOrWhiteSpace(filter.Q))
        {
            var text = filter.Q.Trim();
            query = query.Where(i =>
                i.InspectionNo.Contains(text)
                || i.Request!.PlotNo == text
                || i.Request.CustomerName.Contains(text)
                || i.Request.RequestNo.Contains(text)
            );
        }
        // A finding is settled by the decision on a later visit, not by asking for one.
        if (filter.Unresolved)
        {
            query = query.Where(i => !InspectionQueries.Followed(_db).Any(x => x.Id == i.Id));
        }

        var page = Math.Max(1, filter.Page);
        var total = await query.CountAsync(ct);
        var monthStart = _clock.StartOfDayUtc(new DateOnly(_clock.Today.Year, _clock.Today.Month, 1));
        var items = await query
            .OrderBy(i =>
                i.Status == InspectionStatus.Requested ? 0
                : i.Status == InspectionStatus.Scheduled ? 1
                : 2
            )
            .ThenByDescending(i => i.Id)
            .Skip((page - 1) * 20)
            .Take(20)
            .ToListAsync(ct);
        var ids = items.Select(i => i.Id).ToList();
        var followed = await InspectionQueries
            .Followed(_db)
            .Where(i => ids.Contains(i.Id))
            .Select(i => i.Id)
            .ToListAsync(ct);

        // The figures at the top of the page.
        var plots = await _db
            .Requests.Where(r => r.Status != RequestStatus.Cancelled && r.Drawings.Any(d => d.SharedWithCustomer))
            .Select(r => r.PlotRef)
            .Distinct()
            .CountAsync(ct);
        var pending = await all.CountAsync(
            i => i.Status == InspectionStatus.Requested || i.Status == InspectionStatus.Scheduled,
            ct
        );
        var onHold = await all.Where(i => i.Status == InspectionStatus.Hold)
            .Except(InspectionQueries.Followed(_db))
            .CountAsync(ct);
        var releasedThisMonth = await all.CountAsync(
            i => i.Status == InspectionStatus.Released && i.DecidedUtc >= monthStart,
            ct
        );
        var projects = await all.Select(i => i.Request!.ProjectName).Distinct().OrderBy(p => p).ToListAsync(ct);

        return View(
            new InspectionListPage(
                filter,
                Plots: plots,
                Pending: pending,
                OnHold: onHold,
                ReleasedThisMonth: releasedThisMonth,
                Projects: projects,
                List: new Paged<Inspection>(items, page, total),
                Followed: followed.ToHashSet()
            )
        );
    }

    [HttpGet("inspections/kpis")]
    public async Task<IActionResult> Kpis(DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var start = from ?? new DateOnly(_clock.Today.Year, 1, 1);
        var end = to ?? _clock.Today;
        if (end < start)
        {
            (start, end) = (end, start);
        }

        return View(new KpiPage(start, end, await _inspections.KpisAsync(start, end, ct)));
    }

    [HttpGet("requests/{id:int}/inspections")]
    public IActionResult Stages(int id)
    {
        return Redirect($"/staff/requests/{id}#t-inspections");
    }

    [HttpPost("requests/{id:int}/inspections")]
    [StaffOnly(StaffRole.ArchitectDepartment, StaffRole.StructuralEngineer, StaffRole.DepartmentHead)]
    public async Task<IActionResult> RequestVisit(
        int id,
        int stageId,
        DateOnly? date,
        VisitSlot slot,
        bool ready,
        string? note,
        List<IFormFile>? files,
        CancellationToken ct
    )
    {
        var inspection = await _inspections.RequestVisitAsync(
            id,
            stageId,
            null,
            date,
            slot,
            ready,
            note,
            Uploads.Many(files),
            ct
        );
        return Done(inspection.Id, "Visit requested for the customer.");
    }

    [HttpPost("requests/{id:int}/inspections/not-required")]
    [StaffOnly(StaffRole.StructuralEngineer, StaffRole.DepartmentHead)]
    public async Task<IActionResult> SetAside(int id, int stageId, string? reason, CancellationToken ct)
    {
        await _inspections.SetAsideAsync(id, stageId, reason, ct);
        TempData["Success"] = "Stage marked as not needed for this plot.";
        return Redirect($"/staff/requests/{id}#t-inspections");
    }

    [HttpGet("inspections/{id:int}")]
    public async Task<IActionResult> Details(int id, CancellationToken ct)
    {
        var inspection = await InspectionQueries.Full(_db).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (inspection == null)
        {
            return NotFound();
        }

        var canRecord =
            inspection.Status == InspectionStatus.Scheduled
            && (inspection.EngineerId == User.Id() || User.Is(StaffRole.DepartmentHead));
        var engineers = await _db
            .StaffUsers.AsNoTracking()
            .Where(u => u.Active && u.Role == StaffRole.StructuralEngineer)
            .OrderBy(u => u.FullName)
            .ToListAsync(ct);
        var drawings = await _db
            .Drawings.AsNoTracking()
            .Include(d => d.File)
            .Where(d => d.RequestId == inspection.RequestId && d.SharedWithCustomer)
            .OrderBy(d => d.Title)
            .ThenByDescending(d => d.Version)
            .ToListAsync(ct);
        var next = await InspectionQueries.NextAsync(_db, inspection, ct);
        var page = new InspectionPage(
            inspection,
            Customer: false,
            CanRecord: canRecord,
            Engineers: engineers,
            Drawings: drawings,
            Today: Today,
            Next: next
        );
        return View("Inspection", page);
    }

    [HttpGet("inspections/{id:int}/report")]
    public async Task<IActionResult> Report(int id, CancellationToken ct)
    {
        var inspection = await InspectionQueries.Full(_db).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (inspection == null || !inspection.HasDecision)
        {
            return NotFound();
        }

        var page = new InspectionPage(
            inspection,
            Customer: false,
            CanRecord: false,
            Engineers: [],
            Drawings: [],
            Today
        );
        return View("InspectionReport", page);
    }

    [HttpPost("inspections/{id:int}/schedule")]
    [StaffOnly(StaffRole.StructuralEngineer, StaffRole.DepartmentHead, StaffRole.ArchitectDepartment)]
    public async Task<IActionResult> Schedule(
        int id,
        DateOnly? date,
        VisitSlot slot,
        int engineerId,
        CancellationToken ct
    )
    {
        await _inspections.ScheduleAsync(id, date, slot, engineerId, ct);
        return Done(id, "Visit arranged. The customer and the engineer are told.");
    }

    [HttpPost("inspections/{id:int}/cancel")]
    [StaffOnly(StaffRole.StructuralEngineer, StaffRole.DepartmentHead, StaffRole.ArchitectDepartment)]
    public async Task<IActionResult> Cancel(int id, string? reason, CancellationToken ct)
    {
        await _inspections.CancelAsync(id, null, reason, ct);
        return Done(id, "Visit cancelled. The customer can request a new one.");
    }

    /// <summary>Findings are saved first, so nothing typed at the site is lost when a decision is refused.</summary>
    [HttpPost("inspections/{id:int}/findings")]
    [StaffOnly(StaffRole.StructuralEngineer, StaffRole.DepartmentHead)]
    public async Task<IActionResult> Findings(
        int id,
        FindingsForm form,
        List<IFormFile>? photos,
        InspectionStatus? decision,
        CancellationToken ct
    )
    {
        await _inspections.SaveFindingsAsync(id, form, Uploads.Many(photos), ct);
        if (decision == null)
        {
            return Done(id, "Findings saved. The customer sees them only after your decision.");
        }

        await _inspections.DecideAsync(id, decision.Value, ct);
        return Done(id, "Decision recorded. The customer is told.");
    }

    [HttpGet("inspection-stages")]
    [StaffOnly(StaffRole.StructuralEngineer, StaffRole.SystemAdministrator, StaffRole.DepartmentHead)]
    public async Task<IActionResult> Checklists(CancellationToken ct)
    {
        return View(
            await _db
                .InspectionStages.AsNoTracking()
                .Include(s => s.Items)
                .OrderBy(s => s.SortOrder)
                .ThenBy(s => s.Id)
                .ToListAsync(ct)
        );
    }

    [HttpPost("inspection-stages/save")]
    [StaffOnly(StaffRole.StructuralEngineer, StaffRole.SystemAdministrator)]
    public async Task<IActionResult> SaveChecklist(
        int id,
        string? name,
        string? scope,
        int sortOrder,
        bool active,
        string? items,
        CancellationToken ct
    )
    {
        await _inspections.SaveStageAsync(id, name, scope, sortOrder, active, items, ct);
        TempData["Success"] = "Checklist saved. Visits already requested keep the list they started with.";
        return Redirect("/staff/inspection-stages");
    }

    private RedirectResult Done(int id, string message)
    {
        TempData["Success"] = message;
        return Redirect($"/staff/inspections/{id}");
    }
}
