using System.Text;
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
public class StaffHomeController(IPortalDb db, DashboardService dashboard, IFileStore store, ICurrentUser user, TimeProvider time, PortalClock clock) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct) => View(await dashboard.GetAsync(ct));

    [HttpGet("files/{id:int}")]
    public async Task<IActionResult> Download(int id, bool view = false)
    {
        var file = await db.Files.AsNoTracking().FirstOrDefaultAsync(f => f.Id == id);
        return file == null ? NotFound() : await this.SendFileAsync(file, view, db, store, user, time);
    }

    [HttpGet("notifications")]
    public async Task<IActionResult> Notifications(CancellationToken ct) =>
        View("Notifications", new NotificationPage(await db.Notifications.AsNoTracking().Where(n => n.StaffUserId == User.Id())
            .OrderByDescending(n => n.Id).Take(100).ToListAsync(ct), false));

    [HttpGet("notifications/count")]
    public async Task<IActionResult> NotificationCount(CancellationToken ct) =>
        Json(await db.Notifications.CountAsync(n => n.StaffUserId == User.Id() && n.ReadUtc == null, ct));

    [HttpPost("notifications/read")]
    public async Task<IActionResult> MarkRead(CancellationToken ct)
    {
        await db.Notifications.Where(n => n.StaffUserId == User.Id() && n.ReadUtc == null)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.ReadUtc, clock.UtcNow), ct);
        return Redirect("/staff/notifications");
    }
}

[Route("staff/challans"), StaffOnly(StaffRole.AccountsDepartment, StaffRole.ArchitectDepartment, StaffRole.DepartmentHead)]
public class StaffChallansController(IPortalDb db, ChallanService challans) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(PaymentStatus? status, string? q, int page = 1, CancellationToken ct = default)
    {
        var query = db.Challans.AsNoTracking().Include(c => c.Request).AsQueryable();
        if (status != null) query = query.Where(c => c.Status == status);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var text = q.Trim();
            query = query.Where(c => c.ChallanNo.Contains(text) || c.Request!.RequestNo.Contains(text) || c.Request.PlotNo == text
                || c.Request.CustomerName.Contains(text) || c.BankReference == text);
        }
        page = Math.Max(1, page);
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(c => c.Id).Skip((page - 1) * 20).Take(20).ToListAsync(ct);
        return View(new ChallanListPage(status, q, new Paged<Challan>(items, page, total)));
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Print(int id, CancellationToken ct)
    {
        var c = await db.Challans.AsNoTracking().Include(x => x.Request).FirstOrDefaultAsync(x => x.Id == id, ct);
        return c == null ? NotFound() : View("ChallanPrint", new ChallanPrintPage(c, $"/staff/requests/{c.RequestId}"));
    }

    [HttpPost("{id:int}/verify"), StaffOnly(StaffRole.AccountsDepartment)]
    public async Task<IActionResult> Verify(int id, DateOnly depositDate, decimal amount, string bankReference, CancellationToken ct)
    {
        await challans.VerifyPaymentAsync(id, depositDate, amount, bankReference, ct);
        TempData["Success"] = "Payment verified: PAID (YES). The customer can now use the portal.";
        return Redirect("/staff/challans");
    }

    [HttpPost("{id:int}/cancel"), StaffOnly(StaffRole.AccountsDepartment)]
    public async Task<IActionResult> Cancel(int id, string? reason, CancellationToken ct)
    {
        await challans.CancelAsync(id, reason, ct);
        TempData["Success"] = "Challan cancelled.";
        return Redirect("/staff/challans");
    }
}

[Route("staff/fee-plans"), StaffOnly(StaffRole.SystemAdministrator, StaffRole.DepartmentHead)]
public class StaffFeePlansController(IPortalDb db, FeeService fees, PortalClock clock) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct) =>
        View(await db.FeePlans.AsNoTracking().OrderByDescending(p => p.Active).ThenBy(p => p.PlotSize).ThenByDescending(p => p.EffectiveFrom).ToListAsync(ct));

    [HttpGet("new")]
    public IActionResult New() => View("Edit", new FeePlan { PlotSize = "", EffectiveFrom = clock.Today });

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        var p = await db.FeePlans.AsNoTracking().FirstOrDefaultAsync(x => x.PlanId == id, ct);
        return p == null ? NotFound() : View(p);
    }

    [HttpPost("save")]
    public async Task<IActionResult> Save(FeePlan plan, CancellationToken ct)
    {
        if (!ModelState.IsValid) return View("Edit", plan);
        try { await fees.SaveAsync(plan, ct); }
        catch (DomainRuleException e)
        {
            ModelState.AddModelError("", e.Message);
            return View("Edit", plan);
        }
        TempData["Success"] = "Fee plan saved. Challans already generated keep their amounts.";
        return Redirect("/staff/fee-plans");
    }
}

[Route("staff/document-types"), StaffOnly(StaffRole.SystemAdministrator, StaffRole.ArchitectDepartment)]
public class StaffDocumentTypesController(IPortalDb db) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct) =>
        View(await db.DocumentTypes.AsNoTracking().OrderBy(t => t.SortOrder).ThenBy(t => t.Name).ToListAsync(ct));

    [HttpPost("save")]
    public async Task<IActionResult> Save(int id, string? name, bool mandatory, bool active, bool outOfHouseOnly, int sortOrder, CancellationToken ct)
    {
        name = name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 200) throw new DomainRuleException("Enter a document name of up to 200 characters.");
        if (await db.DocumentTypes.AnyAsync(t => t.Name == name && t.Id != id, ct)) throw new DomainRuleException("That document is already listed.");
        DocumentType type;
        if (id == 0) db.DocumentTypes.Add(type = new DocumentType { Name = name });
        else type = await db.DocumentTypes.FindAsync([id], ct) ?? throw new NotFoundException();
        (type.Name, type.Mandatory, type.Active, type.OutOfHouseOnly, type.SortOrder) = (name, mandatory, active, outOfHouseOnly, sortOrder);
        await db.SaveChangesAsync(ct);
        TempData["Success"] = "Saved. New requests will use this list.";
        return Redirect("/staff/document-types");
    }
}

[Route("staff/users"), StaffOnly(StaffRole.SystemAdministrator)]
public class StaffUsersController(IPortalDb db, StaffService staff) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct) => View(await db.StaffUsers.AsNoTracking().OrderBy(u => u.FullName).ToListAsync(ct));

    [HttpGet("new")]
    public IActionResult New() => View("Edit", new StaffUser { UserName = "", FullName = "", Role = StaffRole.ArchitectDepartment });

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        var u = await db.StaffUsers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        return u == null ? NotFound() : View(u);
    }

    [HttpPost("save")]
    public async Task<IActionResult> Save(int id, string? userName, string? fullName, StaffRole role, bool active, string? password, CancellationToken ct)
    {
        try
        {
            if (id == 0) await staff.CreateAsync(userName ?? "", fullName ?? "", role, password ?? "", ct: ct);
            else await staff.UpdateAsync(id, fullName ?? "", role, active, password, User.Id(), ct);
        }
        catch (DomainRuleException e)
        {
            ModelState.Clear();
            ModelState.AddModelError("", e.Message);
            return View("Edit", new StaffUser { Id = id, UserName = userName ?? "", FullName = fullName ?? "", Role = role, Active = active });
        }
        if (id == User.Id())
        {
            var me = await db.StaffUsers.AsNoTracking().FirstAsync(u => u.Id == id, ct);
            await HttpContext.SignInStaffAsync(me);
        }
        TempData["Success"] = "User saved.";
        return Redirect("/staff/users");
    }
}

[Route("staff/audit"), StaffOnly(StaffRole.SystemAdministrator, StaffRole.DepartmentHead)]
public class StaffAuditController(IPortalDb db) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(string? actor, string? entity, string? entityId, int page = 1, CancellationToken ct = default)
    {
        var q = db.AuditLogs.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(actor)) q = q.Where(a => a.Actor.Contains(actor.Trim()));
        if (!string.IsNullOrWhiteSpace(entity)) q = q.Where(a => a.Entity == entity);
        if (!string.IsNullOrWhiteSpace(entityId)) q = q.Where(a => a.EntityId == entityId.Trim());
        page = Math.Max(1, page);
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(a => a.Id).Skip((page - 1) * 50).Take(50).ToListAsync(ct);
        var entities = await db.AuditLogs.Select(a => a.Entity).Distinct().OrderBy(e => e).ToListAsync(ct);
        return View(new AuditPage(actor, entity, entityId, entities, new Paged<AuditLog>(items, page, total, 50)));
    }
}

[Route("staff/reports"), StaffOnly(StaffRole.DepartmentHead, StaffRole.SystemAdministrator, StaffRole.AccountsDepartment)]
public class StaffReportsController(IPortalDb db, PortalClock clock) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var (a, b) = Range(from, to);
        var (start, end) = (clock.StartOfDayUtc(a), clock.StartOfDayUtc(b.AddDays(1)));
        var requests = await db.Requests.AsNoTracking().Where(r => r.CreatedUtc >= start && r.CreatedUtc < end)
            .GroupBy(r => r.ProjectName)
            .Select(g => new { g.Key, Total = g.Count(), Paid = g.Count(r => r.PaymentStatus == PaymentStatus.Paid), Done = g.Count(r => r.Status == RequestStatus.Completed) })
            .ToListAsync(ct);
        var money = await db.Challans.AsNoTracking().Where(c => c.Status == PaymentStatus.Paid && c.DepositDate >= a && c.DepositDate <= b)
            .GroupBy(c => c.Request!.ProjectName).Select(g => new { g.Key, Sum = g.Sum(c => c.Amount) }).ToListAsync(ct);
        var rows = requests.Select(r => r.Key).Union(money.Select(m => m.Key)).Order().Select(p =>
        {
            var r = requests.FirstOrDefault(x => x.Key == p);
            return new ReportRow(p, r?.Total ?? 0, r?.Paid ?? 0, r?.Done ?? 0, money.FirstOrDefault(m => m.Key == p)?.Sum ?? 0);
        }).ToList();
        return View(new ReportPage(a, b, rows));
    }

    [HttpGet("requests.csv")]
    public async Task<IActionResult> Csv(DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var (a, b) = Range(from, to);
        var (start, end) = (clock.StartOfDayUtc(a), clock.StartOfDayUtc(b.AddDays(1)));
        var rows = await db.Requests.AsNoTracking().Include(r => r.Challans).Where(r => r.CreatedUtc >= start && r.CreatedUtc < end).OrderBy(r => r.Id).ToListAsync(ct);
        var csv = new StringBuilder("Request,Created,Project,Block,Plot,Size,Customer,Status,Payment,Challan,Amount,Deposit date\r\n");
        foreach (var r in rows)
        {
            var c = r.Challans.MaxBy(x => (x.Status == PaymentStatus.Paid, x.Id));
            csv.AppendJoin(',', new[]
            {
                r.RequestNo, clock.ToLocal(r.CreatedUtc).ToString("yyyy-MM-dd"), r.ProjectName, r.Block, r.PlotNo, r.PlotSize, r.CustomerName,
                r.Status.Label(), r.PaymentStatus.Label(), c?.ChallanNo ?? "", c?.Amount.ToString("0.##") ?? "", c?.DepositDate?.ToString("yyyy-MM-dd") ?? ""
            }.Select(Cell)).Append("\r\n");
        }
        return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray(), "text/csv", $"requests-{a:yyyy-MM-dd}-to-{b:yyyy-MM-dd}.csv");
    }

    private (DateOnly, DateOnly) Range(DateOnly? from, DateOnly? to)
    {
        var b = to ?? clock.Today;
        var a = from ?? new DateOnly(b.Year, b.Month, 1);
        return a <= b ? (a, b) : (b, a);
    }

    /// <summary>The leading quote stops Excel from running a cell that begins like a formula.</summary>
    private static string Cell(string v)
    {
        if (v.Length > 0 && "=+-@\t\r".Contains(v[0])) v = "'" + v;
        return $"\"{v.Replace("\"", "\"\"")}\"";
    }
}
