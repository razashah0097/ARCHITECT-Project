using ArchitectPortal.Domain.Abstractions;
using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Entities;
using ArchitectPortal.Domain.Services;
using ArchitectPortal.Web.Infrastructure;
using ArchitectPortal.Web.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ArchitectPortal.Web.Controllers;

[Route("staff/challans")]
[StaffOnly(StaffRole.AccountsDepartment, StaffRole.ArchitectDepartment, StaffRole.DepartmentHead)]
public class StaffChallansController : Controller
{
    private readonly IPortalDb _db;
    private readonly ChallanService _challans;

    public StaffChallansController(IPortalDb db, ChallanService challans)
    {
        _db = db;
        _challans = challans;
    }

    [HttpGet("")]
    public async Task<IActionResult> Index(
        PaymentStatus? status,
        string? q,
        int page = 1,
        CancellationToken ct = default
    )
    {
        var query = _db.Challans.AsNoTracking().Include(c => c.Request).AsQueryable();
        if (status != null)
        {
            query = query.Where(c => c.Status == status);
        }

        if (!string.IsNullOrWhiteSpace(q))
        {
            var text = q.Trim();
            query = query.Where(c =>
                c.ChallanNo.Contains(text)
                || c.Request!.RequestNo.Contains(text)
                || c.Request.PlotNo == text
                || c.Request.CustomerName.Contains(text)
                || c.BankReference == text
            );
        }

        page = Math.Max(1, page);
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(c => c.Id).Skip((page - 1) * 20).Take(20).ToListAsync(ct);
        return View(new ChallanListPage(status, q, new Paged<Challan>(items, page, total)));
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Print(int id, CancellationToken ct)
    {
        var challan = await _db
            .Challans.AsNoTracking()
            .Include(x => x.Request)
            .FirstOrDefaultAsync(x => x.Id == id, ct);
        return challan == null
            ? NotFound()
            : View("ChallanPrint", new ChallanPrintPage(challan, $"/staff/requests/{challan.RequestId}"));
    }

    [HttpPost("{id:int}/verify")]
    [StaffOnly(StaffRole.AccountsDepartment)]
    public async Task<IActionResult> Verify(
        int id,
        DateOnly depositDate,
        decimal amount,
        string bankReference,
        CancellationToken ct
    )
    {
        await _challans.VerifyPaymentAsync(id, depositDate, amount, bankReference, ct);
        TempData["Success"] = "Payment verified: PAID (YES). The customer can now use the portal.";
        return Redirect("/staff/challans");
    }

    [HttpPost("{id:int}/cancel")]
    [StaffOnly(StaffRole.AccountsDepartment)]
    public async Task<IActionResult> Cancel(int id, string? reason, CancellationToken ct)
    {
        await _challans.CancelAsync(id, reason, ct);
        TempData["Success"] = "Challan cancelled.";
        return Redirect("/staff/challans");
    }
}
