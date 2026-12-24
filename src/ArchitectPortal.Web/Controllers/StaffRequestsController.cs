using ArchitectPortal.Domain.Abstractions;
using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Entities;
using ArchitectPortal.Domain.Services;
using ArchitectPortal.Web.Infrastructure;
using ArchitectPortal.Web.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ArchitectPortal.Web.Controllers;

[Route("staff/requests")]
[StaffOnly]
public class StaffRequestsController : Controller
{
    private readonly IPortalDb _db;
    private readonly IPlotDirectory _plots;
    private readonly RequestService _requests;
    private readonly ChallanService _challans;
    private readonly FeeService _fees;
    private readonly PortalAccessService _access;
    private readonly InspectionService _inspections;
    private readonly PortalClock _clock;
    private readonly ILogger<StaffRequestsController> _log;

    public StaffRequestsController(
        IPortalDb db,
        IPlotDirectory plots,
        RequestService requests,
        ChallanService challans,
        FeeService fees,
        PortalAccessService access,
        InspectionService inspections,
        PortalClock clock,
        ILogger<StaffRequestsController> log
    )
    {
        _db = db;
        _plots = plots;
        _requests = requests;
        _challans = challans;
        _fees = fees;
        _access = access;
        _inspections = inspections;
        _clock = clock;
        _log = log;
    }

    [HttpGet("")]
    public async Task<IActionResult> Index([FromQuery] RequestFilter filter, CancellationToken ct)
    {
        var query = _db.Requests.AsNoTracking();
        if (filter.Status != null)
        {
            query = query.Where(r => r.Status == filter.Status);
        }

        if (filter.Payment != null)
        {
            query = query.Where(r => r.PaymentStatus == filter.Payment);
        }

        if (filter.ToVerify)
        {
            query = query.Where(r =>
                r.Status != RequestStatus.Completed
                && r.Status != RequestStatus.Cancelled
                && r.Documents.Any(d =>
                    d.Status == DocumentStatus.Uploaded || d.Status == DocumentStatus.UnderVerification
                )
            );
        }

        if (!string.IsNullOrWhiteSpace(filter.Q))
        {
            var text = filter.Q.Trim();
            var digits = PlotIdentity.Cnic(text);
            var isCnic = digits.Length == 13;
            query = query.Where(r =>
                r.RequestNo.Contains(text)
                || r.PlotNo == text
                || r.CustomerName.Contains(text)
                || (isCnic && r.Cnic == digits)
            );
        }

        var page = Math.Max(1, filter.Page);
        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(r => r.UpdatedUtc)
            .ThenByDescending(r => r.Id)
            .Skip((page - 1) * 20)
            .Take(20)
            .ToListAsync(ct);
        return View(new RequestListPage(filter, new Paged<ArchRequest>(items, page, total)));
    }

    [HttpGet("new")]
    [StaffOnly(StaffRole.ArchitectDepartment)]
    public async Task<IActionResult> New(string? plotNo, string? block, string? cnic, CancellationToken ct)
    {
        IReadOnlyList<PlotInfo>? found = null;
        string? error = null;
        var open = new Dictionary<string, ArchRequest>();
        if (!string.IsNullOrWhiteSpace(plotNo) || PlotIdentity.Cnic(cnic).Length > 0)
        {
            try
            {
                found = await _plots.SearchAsync(plotNo, block, cnic, ct);
                var refs = found.Select(p => p.PlotRef).ToList();
                open = await _db
                    .Requests.AsNoTracking()
                    .Where(r =>
                        refs.Contains(r.PlotRef)
                        && r.Status != RequestStatus.Completed
                        && r.Status != RequestStatus.Cancelled
                    )
                    .ToDictionaryAsync(r => r.PlotRef, ct);
            }
            catch (PlotDirectoryUnavailableException ex)
            {
                _log.LogError(ex.Cause, "The plot database is not reachable");
                error = ex.Message;
            }
        }
        else if (Request.Query.Count > 0)
        {
            error = "Enter a plot number or a CNIC.";
        }

        return View(new NewRequestPage(plotNo, block, cnic, found, open, error));
    }

    [HttpPost("new")]
    [StaffOnly(StaffRole.ArchitectDepartment)]
    public async Task<IActionResult> Create(
        string plotRef,
        decimal? coveredArea,
        string? notes,
        [FromForm] DesignInfo design,
        CancellationToken ct
    )
    {
        var request = await _requests.CreateAsync(plotRef, coveredArea, notes, design, ct);
        TempData["Success"] = $"Request {request.RequestNo} created.";
        return Redirect($"/staff/requests/{request.Id}");
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Details(int id, CancellationToken ct)
    {
        var request = await RequestQueries.Full(_db).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (request == null)
        {
            return NotFound();
        }

        FeeQuote? quote = null;
        string? quoteError = null;
        if (!request.IsClosed && request.PaymentStatus is not (PaymentStatus.Paid or PaymentStatus.ChallanGenerated))
        {
            try
            {
                quote = await _fees.QuoteAsync(request, ct);
            }
            catch (DomainRuleException ex)
            {
                quoteError = ex.Message;
            }
        }

        // Site inspections open once the customer has a drawing.
        StagesPage? stages = null;
        if (request.Status != RequestStatus.Cancelled && request.Drawings.Any(d => d.SharedWithCustomer))
        {
            var today = _clock.Today.ToString("yyyy-MM-dd");
            stages = new StagesPage(request, await _inspections.StagesAsync(id, ct), Customer: false, today);
        }

        return View(new RequestPage(request, quote, quoteError, stages));
    }

    [HttpPost("{id:int}/covered-area")]
    [StaffOnly(StaffRole.ArchitectDepartment)]
    public Task<IActionResult> CoveredArea(int id, decimal? coveredArea, CancellationToken ct)
    {
        return Done(id, "Covered area saved.", _requests.SetCoveredAreaAsync(id, coveredArea, ct));
    }

    [HttpPost("{id:int}/design")]
    [StaffOnly(StaffRole.ArchitectDepartment)]
    public Task<IActionResult> Design(int id, [FromForm] DesignInfo design, CancellationToken ct)
    {
        return Done(id, "Design information saved.", _requests.SetDesignAsync(id, design, ct));
    }

    [HttpPost("{id:int}/challan")]
    [StaffOnly(StaffRole.ArchitectDepartment, StaffRole.AccountsDepartment)]
    public async Task<IActionResult> Challan(int id, CancellationToken ct)
    {
        var challan = await _challans.GenerateAsync(id, ct);
        return await Done(id, $"Challan {challan.ChallanNo} generated.", Task.CompletedTask);
    }

    [HttpPost("{id:int}/documents")]
    [StaffOnly(StaffRole.ArchitectDepartment)]
    public Task<IActionResult> AddDocument(int id, string name, bool mandatory, CancellationToken ct)
    {
        return Done(id, "Document added to the checklist.", _requests.AddDocumentAsync(id, name, mandatory, ct));
    }

    [HttpPost("{id:int}/request-missing")]
    [StaffOnly(StaffRole.ArchitectDepartment, StaffRole.DocumentVerificationOfficer)]
    public Task<IActionResult> RequestMissing(int id, CancellationToken ct)
    {
        return Done(
            id,
            "Missing documents are marked Pending and will be asked from the customer.",
            _requests.RequestMissingAsync(id, ct)
        );
    }

    [HttpPost("{id:int}/documents/{documentId:int}/upload")]
    [StaffOnly(StaffRole.ArchitectDepartment)]
    public Task<IActionResult> Upload(int id, int documentId, IFormFile? file, CancellationToken ct)
    {
        return Done(id, "Document uploaded.", _requests.UploadByStaffAsync(documentId, Uploads.Required(file), ct));
    }

    [HttpPost("{id:int}/documents/{documentId:int}/verify")]
    [StaffOnly(StaffRole.ArchitectDepartment, StaffRole.DocumentVerificationOfficer)]
    public Task<IActionResult> Verify(int id, int documentId, CancellationToken ct)
    {
        return Done(id, "Document is under verification.", _requests.StartVerificationAsync(documentId, ct));
    }

    [HttpPost("{id:int}/documents/{documentId:int}/review")]
    [StaffOnly(StaffRole.ArchitectDepartment, StaffRole.DocumentVerificationOfficer)]
    public Task<IActionResult> Review(int id, int documentId, bool accept, string? remarks, CancellationToken ct)
    {
        return Done(
            id,
            accept ? "Document accepted." : "Document rejected. The customer can see your remark.",
            _requests.ReviewDocumentAsync(documentId, accept, remarks, ct)
        );
    }

    [HttpPost("{id:int}/messages")]
    [StaffOnly(StaffRole.ArchitectDepartment, StaffRole.DocumentVerificationOfficer)]
    public Task<IActionResult> Message(int id, string body, bool needsAnswer, IFormFile? file, CancellationToken ct)
    {
        return Done(id, "Message sent.", _requests.SendByStaffAsync(id, body, needsAnswer, Uploads.Optional(file), ct));
    }

    [HttpPost("{id:int}/status")]
    [StaffOnly(StaffRole.ArchitectDepartment)]
    public Task<IActionResult> Status(int id, RequestStatus to, string? note, CancellationToken ct)
    {
        return Done(id, $"Status changed to {to.Label()}.", _requests.ChangeStatusAsync(id, to, note, ct));
    }

    [HttpPost("{id:int}/drawings")]
    [StaffOnly(StaffRole.ArchitectDepartment)]
    public Task<IActionResult> Drawing(
        int id,
        string title,
        Discipline discipline,
        bool share,
        IFormFile? file,
        CancellationToken ct
    )
    {
        return Done(
            id,
            "Drawing uploaded.",
            _requests.UploadDrawingAsync(id, title, discipline, share, Uploads.Required(file), ct)
        );
    }

    // ---- Portal account ----

    [HttpPost("{id:int}/portal/code")]
    [StaffOnly(StaffRole.ArchitectDepartment)]
    public async Task<IActionResult> IssueCode(int id, CancellationToken ct)
    {
        var code = await _access.IssueCodeAtCounterAsync(await AccountIdAsync(id, ct), ct);
        TempData["CounterCode"] = code;
        return Redirect($"/staff/requests/{id}");
    }

    [HttpPost("{id:int}/portal/contact")]
    [StaffOnly(StaffRole.ArchitectDepartment)]
    public async Task<IActionResult> Contact(int id, string? contactNo, CancellationToken ct)
    {
        return await Done(
            id,
            "Contact number saved.",
            _access.UpdateContactAsync(await AccountIdAsync(id, ct), contactNo, ct)
        );
    }

    [HttpPost("{id:int}/portal/block")]
    [StaffOnly(StaffRole.ArchitectDepartment, StaffRole.SystemAdministrator)]
    public async Task<IActionResult> Block(int id, bool blocked, CancellationToken ct)
    {
        return await Done(
            id,
            blocked ? "Portal access blocked." : "Portal access restored.",
            _access.SetBlockedAsync(await AccountIdAsync(id, ct), blocked, ct)
        );
    }

    private async Task<int> AccountIdAsync(int requestId, CancellationToken ct)
    {
        var request = await _db.Requests.AsNoTracking().FirstOrDefaultAsync(r => r.Id == requestId, ct);
        if (request == null || request.PortalAccountId == null)
        {
            throw new NotFoundException();
        }

        return request.PortalAccountId.Value;
    }

    private async Task<IActionResult> Done(int id, string message, Task work)
    {
        await work;
        TempData["Success"] = message;
        return Redirect($"/staff/requests/{id}");
    }
}
