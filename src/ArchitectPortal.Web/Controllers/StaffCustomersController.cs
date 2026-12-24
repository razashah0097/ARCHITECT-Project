using ArchitectPortal.Domain.Abstractions;
using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Entities;
using ArchitectPortal.Domain.Services;
using ArchitectPortal.Web.Infrastructure;
using ArchitectPortal.Web.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ArchitectPortal.Web.Controllers;

/// <summary>Customer accounts: sign-ups to check, and accounts staff create for a customer.</summary>
[Route("staff/customers"), StaffOnly(StaffRole.ArchitectDepartment, StaffRole.DocumentVerificationOfficer, StaffRole.SystemAdministrator, StaffRole.DepartmentHead)]
public class StaffCustomersController(
    IPortalDb db, IPlotDirectory plots, CustomerAccountService accounts, PortalAccessService access,
    IFileStore store, ICurrentUser user, TimeProvider time, ILogger<StaffCustomersController> log) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(string? q, bool accounts = false, int page = 1, CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        var waiting = await db.SignUps.CountAsync(s => s.Status == SignUpStatus.Waiting, ct);
        if (accounts)
        {
            var found = Search(db.PortalAccounts.AsNoTracking(), q);
            return View(new CustomerListPage(q, true, waiting, null, new Paged<PortalAccount>(
                await found.OrderByDescending(a => a.Id).Skip((page - 1) * 20).Take(20).ToListAsync(ct), page, await found.CountAsync(ct))));
        }
        var signUps = Search(db.SignUps.AsNoTracking(), q);
        return View(new CustomerListPage(q, false, waiting, new Paged<SignUp>(
            await signUps.OrderBy(s => s.Status == SignUpStatus.Waiting ? 0 : 1).ThenByDescending(s => s.Id).Skip((page - 1) * 20).Take(20).ToListAsync(ct),
            page, await signUps.CountAsync(ct)), null));
    }

    private static IQueryable<T> Search<T>(IQueryable<T> query, string? q) where T : CustomerDetails
    {
        if (string.IsNullOrWhiteSpace(q)) return query;
        var text = q.Trim();
        var digits = PlotIdentity.Cnic(text);
        var isCnic = digits.Length == 13;
        return query.Where(a => a.PlotNo == text || a.CustomerName.Contains(text) || a.UserName == text || (isCnic && a.Cnic == digits));
    }

    // ---- Sign-ups ----

    [HttpGet("sign-ups/{id:int}")]
    public async Task<IActionResult> SignUp(int id, CancellationToken ct)
    {
        var s = await db.SignUps.AsNoTracking().Include(x => x.Files).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (s == null) return NotFound();
        IReadOnlyList<PlotInfo> matches = [], samePlot = [];
        string? error = null;
        try
        {
            samePlot = await plots.SearchAsync(s.PlotNo, s.Block, null, ct);
            matches = samePlot.Where(p => PlotIdentity.Cnic(p.Cnic) == s.Cnic).ToList();
        }
        catch (PlotDirectoryUnavailableException e)
        {
            log.LogError(e.Cause, "The plot database is not reachable");
            error = e.Message;
        }
        var existing = await db.PortalAccounts.AsNoTracking().FirstOrDefaultAsync(a => a.PlotNo == s.PlotNo && a.Block == s.Block && a.Cnic == s.Cnic, ct);
        return View(new SignUpPage(s, matches, samePlot, existing, error));
    }

    [HttpPost("sign-ups/{id:int}/approve"), StaffOnly(StaffRole.ArchitectDepartment, StaffRole.DocumentVerificationOfficer, StaffRole.SystemAdministrator)]
    public async Task<IActionResult> Approve(int id, CancellationToken ct)
    {
        await accounts.ApproveAsync(id, ct);
        TempData["Success"] = "Account opened. The customer can sign in with their user name.";
        return Redirect("/staff/customers");
    }

    [HttpPost("sign-ups/{id:int}/reject"), StaffOnly(StaffRole.ArchitectDepartment, StaffRole.DocumentVerificationOfficer, StaffRole.SystemAdministrator)]
    public async Task<IActionResult> Reject(int id, string? remarks, CancellationToken ct)
    {
        await accounts.RejectAsync(id, remarks, ct);
        TempData["Success"] = "Sign-up rejected. The customer sees your remark when they try to sign in.";
        return Redirect("/staff/customers");
    }

    // ---- Accounts ----

    [HttpGet("new"), StaffOnly(StaffRole.ArchitectDepartment, StaffRole.SystemAdministrator)]
    public async Task<IActionResult> New(string? plotNo, string? block, string? cnic, CancellationToken ct) =>
        View(await FindAsync(plotNo, block, cnic, new CustomerForm(), null, ct));

    [HttpPost("new"), StaffOnly(StaffRole.ArchitectDepartment, StaffRole.SystemAdministrator)]
    public async Task<IActionResult> Create(string plotRef, CustomerForm form, CancellationToken ct)
    {
        try
        {
            var a = await accounts.CreateAsync(plotRef, form, ct);
            TempData["Success"] = "Account created. Give the customer the user name and temporary password. They choose their own password at the first sign-in.";
            return Redirect($"/staff/customers/{a.Id}");
        }
        catch (DomainRuleException e)
        {
            ModelState.Clear();
            ModelState.AddModelError("", e.Message);
            return View("New", await FindAsync(form.PlotNo, form.Block, form.Cnic, form, plotRef, ct));
        }
    }

    private async Task<NewAccountPage> FindAsync(string? plotNo, string? block, string? cnic, CustomerForm form, string? plotRef, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(plotNo) && PlotIdentity.Cnic(cnic).Length == 0)
            return new(plotNo, block, cnic, null, new Dictionary<string, int>(), form, plotRef, Request.Query.Count > 0 ? "Enter a plot number or a CNIC." : null);
        try
        {
            var found = await plots.SearchAsync(plotNo, block, cnic, ct);
            var existing = new Dictionary<string, int>();
            foreach (var p in found)
            {
                var (n, b, c) = (PlotIdentity.Code(p.PlotNo), PlotIdentity.Code(p.Block), PlotIdentity.Cnic(p.Cnic));
                if (await db.PortalAccounts.Where(a => a.PlotNo == n && a.Block == b && a.Cnic == c).Select(a => (int?)a.Id).FirstOrDefaultAsync(ct) is { } id) existing[p.PlotRef] = id;
            }
            return new(plotNo, block, cnic, found, existing, form, plotRef, null);
        }
        catch (PlotDirectoryUnavailableException e)
        {
            log.LogError(e.Cause, "The plot database is not reachable");
            return new(plotNo, block, cnic, null, new Dictionary<string, int>(), form, plotRef, e.Message);
        }
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Details(int id, CancellationToken ct)
    {
        var a = await db.PortalAccounts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a == null) return NotFound();
        return View(new AccountPage(a, await db.CustomerFiles.AsNoTracking().Where(f => f.PortalAccountId == id).OrderByDescending(f => f.Id).ToListAsync(ct),
            await db.Requests.AsNoTracking().Where(r => r.PortalAccountId == id).OrderByDescending(r => r.Id).ToListAsync(ct)));
    }

    [HttpPost("{id:int}/password"), StaffOnly(StaffRole.ArchitectDepartment, StaffRole.SystemAdministrator)]
    public Task<IActionResult> Password(int id, string? userName, string? password, CancellationToken ct) =>
        Done(id, "Temporary password saved. The customer chooses their own at the next sign-in.", accounts.SetTemporaryPasswordAsync(id, userName, password, ct));

    [HttpPost("{id:int}/contact"), StaffOnly(StaffRole.ArchitectDepartment)]
    public Task<IActionResult> Contact(int id, string? contactNo, CancellationToken ct) => Done(id, "Mobile number saved.", access.UpdateContactAsync(id, contactNo, ct));

    [HttpPost("{id:int}/block"), StaffOnly(StaffRole.ArchitectDepartment, StaffRole.SystemAdministrator)]
    public Task<IActionResult> Block(int id, bool blocked, CancellationToken ct) =>
        Done(id, blocked ? "Portal access blocked." : "Portal access restored.", access.SetBlockedAsync(id, blocked, ct));

    [HttpGet("files/{id:int}")]
    public async Task<IActionResult> Download(int id, bool view = false)
    {
        var file = await db.CustomerFiles.AsNoTracking().FirstOrDefaultAsync(f => f.Id == id);
        return file == null ? NotFound() : await this.SendFileAsync(file, view, db, store, user, time);
    }

    private async Task<IActionResult> Done(int id, string message, Task work)
    {
        await work;
        TempData["Success"] = message;
        return Redirect($"/staff/customers/{id}");
    }
}
