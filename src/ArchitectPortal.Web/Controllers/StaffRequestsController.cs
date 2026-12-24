using ArchitectPortal.Domain.Abstractions;
using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Entities;
using ArchitectPortal.Domain.Services;
using ArchitectPortal.Web.Infrastructure;
using ArchitectPortal.Web.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ArchitectPortal.Web.Controllers;

[Route("staff/requests"), StaffOnly]
public class StaffRequestsController(
    IPortalDb db, IPlotDirectory plots, RequestService requests, ChallanService challans, FeeService fees,
    PortalAccessService access, InspectionService inspections, PortalClock clock, ILogger<StaffRequestsController> log) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index([FromQuery] RequestFilter f, CancellationToken ct)
    {
        var q = db.Requests.AsNoTracking();
        if (f.Status != null) q = q.Where(r => r.Status == f.Status);
        if (f.Payment != null) q = q.Where(r => r.PaymentStatus == f.Payment);
        if (f.ToVerify) q = q.Where(r => r.Status != RequestStatus.Completed && r.Status != RequestStatus.Cancelled
            && r.Documents.Any(d => d.Status == DocumentStatus.Uploaded || d.Status == DocumentStatus.UnderVerification));
        if (!string.IsNullOrWhiteSpace(f.Q))
        {
            var text = f.Q.Trim();
            var digits = PlotIdentity.Cnic(text);
            var isCnic = digits.Length == 13;
            q = q.Where(r => r.RequestNo.Contains(text) || r.PlotNo == text || r.CustomerName.Contains(text) || (isCnic && r.Cnic == digits));
        }
        var page = Math.Max(1, f.Page);
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(r => r.UpdatedUtc).ThenByDescending(r => r.Id).Skip((page - 1) * 20).Take(20).ToListAsync(ct);
        return View(new RequestListPage(f, new Paged<ArchRequest>(items, page, total)));
    }

    [HttpGet("new"), StaffOnly(StaffRole.ArchitectDepartment)]
    public async Task<IActionResult> New(string? plotNo, string? block, string? cnic, CancellationToken ct)
    {
        IReadOnlyList<PlotInfo>? found = null;
        string? error = null;
        var open = new Dictionary<string, ArchRequest>();
        if (!string.IsNullOrWhiteSpace(plotNo) || PlotIdentity.Cnic(cnic).Length > 0)
        {
            try
            {
                found = await plots.SearchAsync(plotNo, block, cnic, ct);
                var refs = found.Select(p => p.PlotRef).ToList();
                open = await db.Requests.AsNoTracking()
                    .Where(r => refs.Contains(r.PlotRef) && r.Status != RequestStatus.Completed && r.Status != RequestStatus.Cancelled)
                    .ToDictionaryAsync(r => r.PlotRef, ct);
            }
            catch (PlotDirectoryUnavailableException e)
            {
                log.LogError(e.Cause, "The plot database is not reachable");
                error = e.Message;
            }
        }
        else if (Request.Query.Count > 0) error = "Enter a plot number or a CNIC.";
        return View(new NewRequestPage(plotNo, block, cnic, found, open, error));
    }

    [HttpPost("new"), StaffOnly(StaffRole.ArchitectDepartment)]
    public async Task<IActionResult> Create(string plotRef, decimal? coveredArea, string? notes, [FromForm] DesignInfo design, CancellationToken ct)
    {
        var r = await requests.CreateAsync(plotRef, coveredArea, notes, design, ct);
        TempData["Success"] = $"Request {r.RequestNo} created.";
        return Redirect($"/staff/requests/{r.Id}");
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Details(int id, CancellationToken ct)
    {
        var r = await RequestQueries.Full(db).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (r == null) return NotFound();
        FeeQuote? quote = null;
        string? quoteError = null;
        if (!r.IsClosed && r.PaymentStatus is not (PaymentStatus.Paid or PaymentStatus.ChallanGenerated))
        {
            try { quote = await fees.QuoteAsync(r, ct); }
            catch (DomainRuleException e) { quoteError = e.Message; }
        }
        return View(new RequestPage(r, quote, quoteError, r.Status != RequestStatus.Cancelled && r.Drawings.Any(d => d.SharedWithCustomer)
            ? new StagesPage(r, await inspections.StagesAsync(id, ct), false, clock.Today.ToString("yyyy-MM-dd")) : null));
    }

    [HttpPost("{id:int}/covered-area"), StaffOnly(StaffRole.ArchitectDepartment)]
    public Task<IActionResult> CoveredArea(int id, decimal? coveredArea, CancellationToken ct) =>
        Done(id, "Covered area saved.", requests.SetCoveredAreaAsync(id, coveredArea, ct));

    [HttpPost("{id:int}/design"), StaffOnly(StaffRole.ArchitectDepartment)]
    public Task<IActionResult> Design(int id, [FromForm] DesignInfo design, CancellationToken ct) =>
        Done(id, "Design information saved.", requests.SetDesignAsync(id, design, ct));

    [HttpPost("{id:int}/challan"), StaffOnly(StaffRole.ArchitectDepartment, StaffRole.AccountsDepartment)]
    public async Task<IActionResult> Challan(int id, CancellationToken ct)
    {
        var c = await challans.GenerateAsync(id, ct);
        return await Done(id, $"Challan {c.ChallanNo} generated.", Task.CompletedTask);
    }

    [HttpPost("{id:int}/documents"), StaffOnly(StaffRole.ArchitectDepartment)]
    public Task<IActionResult> AddDocument(int id, string name, bool mandatory, CancellationToken ct) =>
        Done(id, "Document added to the checklist.", requests.AddDocumentAsync(id, name, mandatory, ct));

    [HttpPost("{id:int}/request-missing"), StaffOnly(StaffRole.ArchitectDepartment, StaffRole.DocumentVerificationOfficer)]
    public Task<IActionResult> RequestMissing(int id, CancellationToken ct) =>
        Done(id, "Missing documents are marked Pending and will be asked from the customer.", requests.RequestMissingAsync(id, ct));

    [HttpPost("{id:int}/documents/{documentId:int}/upload"), StaffOnly(StaffRole.ArchitectDepartment)]
    public Task<IActionResult> Upload(int id, int documentId, IFormFile? file, CancellationToken ct) =>
        Done(id, "Document uploaded.", requests.UploadByStaffAsync(documentId, Uploads.Required(file), ct));

    [HttpPost("{id:int}/documents/{documentId:int}/verify"), StaffOnly(StaffRole.ArchitectDepartment, StaffRole.DocumentVerificationOfficer)]
    public Task<IActionResult> Verify(int id, int documentId, CancellationToken ct) =>
        Done(id, "Document is under verification.", requests.StartVerificationAsync(documentId, ct));

    [HttpPost("{id:int}/documents/{documentId:int}/review"), StaffOnly(StaffRole.ArchitectDepartment, StaffRole.DocumentVerificationOfficer)]
    public Task<IActionResult> Review(int id, int documentId, bool accept, string? remarks, CancellationToken ct) =>
        Done(id, accept ? "Document accepted." : "Document rejected. The customer can see your remark.", requests.ReviewDocumentAsync(documentId, accept, remarks, ct));

    [HttpPost("{id:int}/messages"), StaffOnly(StaffRole.ArchitectDepartment, StaffRole.DocumentVerificationOfficer)]
    public Task<IActionResult> Message(int id, string body, bool needsAnswer, IFormFile? file, CancellationToken ct) =>
        Done(id, "Message sent.", requests.SendByStaffAsync(id, body, needsAnswer, Uploads.Optional(file), ct));

    [HttpPost("{id:int}/status"), StaffOnly(StaffRole.ArchitectDepartment)]
    public Task<IActionResult> Status(int id, RequestStatus to, string? note, CancellationToken ct) =>
        Done(id, $"Status changed to {to.Label()}.", requests.ChangeStatusAsync(id, to, note, ct));

    [HttpPost("{id:int}/drawings"), StaffOnly(StaffRole.ArchitectDepartment)]
    public Task<IActionResult> Drawing(int id, string title, Discipline discipline, bool share, IFormFile? file, CancellationToken ct) =>
        Done(id, "Drawing uploaded.", requests.UploadDrawingAsync(id, title, discipline, share, Uploads.Required(file), ct));

    // ---- Portal account ----

    [HttpPost("{id:int}/portal/code"), StaffOnly(StaffRole.ArchitectDepartment)]
    public async Task<IActionResult> IssueCode(int id, CancellationToken ct)
    {
        var code = await access.IssueCodeAtCounterAsync(await AccountIdAsync(id, ct), ct);
        TempData["CounterCode"] = code;
        return Redirect($"/staff/requests/{id}");
    }

    [HttpPost("{id:int}/portal/contact"), StaffOnly(StaffRole.ArchitectDepartment)]
    public async Task<IActionResult> Contact(int id, string? contactNo, CancellationToken ct) =>
        await Done(id, "Contact number saved.", access.UpdateContactAsync(await AccountIdAsync(id, ct), contactNo, ct));

    [HttpPost("{id:int}/portal/block"), StaffOnly(StaffRole.ArchitectDepartment, StaffRole.SystemAdministrator)]
    public async Task<IActionResult> Block(int id, bool blocked, CancellationToken ct) =>
        await Done(id, blocked ? "Portal access blocked." : "Portal access restored.", access.SetBlockedAsync(await AccountIdAsync(id, ct), blocked, ct));

    private async Task<int> AccountIdAsync(int requestId, CancellationToken ct) =>
        await db.Requests.Where(r => r.Id == requestId).Select(r => r.PortalAccountId).FirstOrDefaultAsync(ct) ?? throw new NotFoundException();

    private async Task<IActionResult> Done(int id, string message, Task work)
    {
        await work;
        TempData["Success"] = message;
        return Redirect($"/staff/requests/{id}");
    }
}

public static class RequestQueries
{
    public static IQueryable<ArchRequest> Full(IPortalDb db) => db.Requests.AsNoTracking().AsSplitQuery()
        .Include(r => r.CreatedByStaff).Include(r => r.PortalAccount)
        .Include(r => r.Documents.OrderBy(d => d.Id)).ThenInclude(d => d.CurrentFile)
        .Include(r => r.Challans.OrderByDescending(c => c.Id))
        .Include(r => r.Messages.OrderBy(m => m.Id)).ThenInclude(m => m.Attachment)
        .Include(r => r.Messages).ThenInclude(m => m.ReplyTo)
        .Include(r => r.History.OrderByDescending(h => h.Id))
        .Include(r => r.Drawings.OrderByDescending(d => d.Id)).ThenInclude(d => d.File);
}
