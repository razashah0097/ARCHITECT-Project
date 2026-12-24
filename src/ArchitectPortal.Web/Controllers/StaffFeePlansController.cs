using ArchitectPortal.Domain.Abstractions;
using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Entities;
using ArchitectPortal.Domain.Services;
using ArchitectPortal.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ArchitectPortal.Web.Controllers;

[Route("staff/fee-plans")]
[StaffOnly(StaffRole.SystemAdministrator, StaffRole.DepartmentHead)]
public class StaffFeePlansController : Controller
{
    private readonly IPortalDb _db;
    private readonly FeeService _fees;
    private readonly PortalClock _clock;

    public StaffFeePlansController(IPortalDb db, FeeService fees, PortalClock clock)
    {
        _db = db;
        _fees = fees;
        _clock = clock;
    }

    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        return View(
            await _db
                .FeePlans.AsNoTracking()
                .OrderByDescending(p => p.Active)
                .ThenBy(p => p.PlotSize)
                .ThenByDescending(p => p.EffectiveFrom)
                .ToListAsync(ct)
        );
    }

    [HttpGet("new")]
    public IActionResult New()
    {
        return View("Edit", new FeePlan { PlotSize = "", EffectiveFrom = _clock.Today });
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        var plan = await _db.FeePlans.AsNoTracking().FirstOrDefaultAsync(x => x.PlanId == id, ct);
        return plan == null ? NotFound() : View(plan);
    }

    [HttpPost("save")]
    public async Task<IActionResult> Save(FeePlan plan, CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return View("Edit", plan);
        }

        try
        {
            await _fees.SaveAsync(plan, ct);
        }
        catch (DomainRuleException ex)
        {
            ModelState.AddModelError("", ex.Message);
            return View("Edit", plan);
        }

        TempData["Success"] = "Fee plan saved. Challans already generated keep their amounts.";
        return Redirect("/staff/fee-plans");
    }
}
