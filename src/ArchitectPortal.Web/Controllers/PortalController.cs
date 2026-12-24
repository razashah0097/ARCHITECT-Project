using ArchitectPortal.Domain.Abstractions;
using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Entities;
using ArchitectPortal.Domain.Services;
using ArchitectPortal.Web.Infrastructure;
using ArchitectPortal.Web.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace ArchitectPortal.Web.Controllers;

/// <summary>Every query here is limited to the signed-in customer's own account.</summary>
[Route("portal")]
[CustomerOnly]
public class PortalController : Controller
{
    private readonly IPortalDb _db;
    private readonly RequestService _requests;
    private readonly CustomerAccountService _accounts;
    private readonly InspectionService _inspections;
    private readonly IFileStore _store;
    private readonly ICurrentUser _user;
    private readonly TimeProvider _time;
    private readonly PortalClock _clock;

    public PortalController(
        IPortalDb db,
        RequestService requests,
        CustomerAccountService accounts,
        InspectionService inspections,
        IFileStore store,
        ICurrentUser user,
        TimeProvider time,
        PortalClock clock
    )
    {
        _db = db;
        _requests = requests;
        _accounts = accounts;
        _inspections = inspections;
        _store = store;
        _user = user;
        _time = time;
        _clock = clock;
    }

    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var mine = await _db
            .Requests.AsNoTracking()
            .Include(r => r.Documents)
            .Include(r => r.Messages)
            .AsSplitQuery()
            .Where(r => r.PortalAccountId == User.Id())
            .OrderByDescending(r => r.Id)
            .ToListAsync(ct);
        return mine.Count == 1 ? Redirect($"/portal/requests/{mine[0].Id}") : View(mine);
    }

    [HttpGet("requests/{id:int}")]
    public async Task<IActionResult> Details(int id, CancellationToken ct)
    {
        var request = await RequestQueries
            .Full(_db)
            .FirstOrDefaultAsync(x => x.Id == id && x.PortalAccountId == User.Id(), ct);
        if (request == null)
        {
            return NotFound();
        }

        // Site inspections open once the customer has a drawing.
        StagesPage? stages = null;
        if (request.Status != RequestStatus.Cancelled && request.Drawings.Any(d => d.SharedWithCustomer))
        {
            var today = _clock.Today.ToString("yyyy-MM-dd");
            stages = new StagesPage(request, await _inspections.StagesAsync(id, ct), Customer: true, today);
        }

        return View(new RequestPage(request, null, null, stages));
    }

    [HttpPost("requests/{id:int}/documents/{documentId:int}/upload")]
    public async Task<IActionResult> Upload(int id, int documentId, IFormFile? file, CancellationToken ct)
    {
        await _requests.UploadByCustomerAsync(documentId, User.Id(), Uploads.Required(file), ct);
        TempData["Success"] = "Document uploaded. The department will check it.";
        return Redirect($"/portal/requests/{id}");
    }

    [HttpPost("requests/{id:int}/messages")]
    public async Task<IActionResult> Message(
        int id,
        string body,
        int? replyToId,
        bool additionalInfo,
        IFormFile? file,
        CancellationToken ct
    )
    {
        await _requests.SendByCustomerAsync(id, User.Id(), body, replyToId, additionalInfo, Uploads.Optional(file), ct);
        TempData["Success"] = replyToId != null ? "Answer sent." : "Sent to the department.";
        return Redirect($"/portal/requests/{id}");
    }

    [HttpGet("challans/{id:int}")]
    public async Task<IActionResult> Challan(int id, CancellationToken ct)
    {
        var challan = await _db
            .Challans.AsNoTracking()
            .Include(x => x.Request)
            .FirstOrDefaultAsync(x => x.Id == id && x.Request!.PortalAccountId == User.Id(), ct);
        return challan == null
            ? NotFound()
            : View("ChallanPrint", new ChallanPrintPage(challan, $"/portal/requests/{challan.RequestId}"));
    }

    [HttpGet("files/{id:int}")]
    public async Task<IActionResult> Download(int id, bool view = false)
    {
        var file = await _db
            .Files.AsNoTracking()
            .FirstOrDefaultAsync(f =>
                f.Id == id
                && f.Request!.PortalAccountId == User.Id()
                && (
                    f.Category != FileCategory.Drawing
                    || _db.Drawings.Any(d => d.FileId == f.Id && d.SharedWithCustomer)
                )
                // Site photos come with the engineer's decision, not before it.
                && (
                    f.Category != FileCategory.InspectionPhoto
                    || _db.Inspections.Any(i => i.Id == f.InspectionId && i.Status != InspectionStatus.Scheduled)
                )
            );
        return file == null ? NotFound() : await this.SendFileAsync(file, view, _db, _store, _user, _time);
    }

    // ---- Site inspections ----

    [HttpGet("requests/{id:int}/inspections")]
    public IActionResult Inspections(int id)
    {
        return Redirect($"/portal/requests/{id}#t-inspections");
    }

    [HttpPost("requests/{id:int}/inspections")]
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
            User.Id(),
            date,
            slot,
            ready,
            note,
            Uploads.Many(files),
            ct
        );
        TempData["Success"] =
            "Visit requested. This is not an approval: wait for the written release before you go past this stage.";
        return Redirect($"/portal/inspections/{inspection.Id}");
    }

    [HttpGet("inspections/{id:int}")]
    public async Task<IActionResult> Inspection(int id, CancellationToken ct)
    {
        var inspection = await InspectionQueries
            .Full(_db)
            .FirstOrDefaultAsync(x => x.Id == id && x.Request!.PortalAccountId == User.Id(), ct);
        if (inspection == null)
        {
            return NotFound();
        }

        var next = await InspectionQueries.NextAsync(_db, inspection, ct);
        var page = new InspectionPage(
            inspection,
            Customer: true,
            CanRecord: false,
            Engineers: [],
            Drawings: [],
            Today: "",
            Next: next
        );
        return View("Inspection", page);
    }

    [HttpGet("inspections/{id:int}/report")]
    public async Task<IActionResult> InspectionReport(int id, CancellationToken ct)
    {
        var inspection = await InspectionQueries
            .Full(_db)
            .FirstOrDefaultAsync(x => x.Id == id && x.Request!.PortalAccountId == User.Id(), ct);
        if (inspection == null || !inspection.HasDecision)
        {
            return NotFound();
        }

        var page = new InspectionPage(
            inspection,
            Customer: true,
            CanRecord: false,
            Engineers: [],
            Drawings: [],
            Today: ""
        );
        return View("InspectionReport", page);
    }

    [HttpPost("inspections/{id:int}/cancel")]
    public async Task<IActionResult> CancelVisit(int id, string? reason, CancellationToken ct)
    {
        await _inspections.CancelAsync(id, User.Id(), reason, ct);
        TempData["Success"] = "Visit cancelled.";
        return Redirect($"/portal/inspections/{id}");
    }

    // ---- Profile ----

    [HttpGet("profile")]
    public async Task<IActionResult> Profile(CancellationToken ct)
    {
        var account = await _db.PortalAccounts.AsNoTracking().FirstAsync(x => x.Id == User.Id(), ct);
        var form = new CustomerForm
        {
            GuardianName = account.GuardianName,
            PhoneNo = account.PhoneNo,
            Email = account.Email,
            Gender = account.Gender,
            Country = account.Country,
            City = account.City,
            TemporaryAddress = account.TemporaryAddress,
            PermanentAddress = account.PermanentAddress,
        };
        return View(await ProfileAsync(account, form, ct));
    }

    [HttpPost("profile")]
    public async Task<IActionResult> Profile(CustomerForm form, IFormFile? photo, CancellationToken ct)
    {
        try
        {
            await _accounts.UpdateProfileAsync(User.Id(), form, Uploads.Optional(photo), ct);
        }
        catch (DomainRuleException ex)
        {
            ModelState.Clear();
            ModelState.AddModelError("", ex.Message);
            var account = await _db.PortalAccounts.AsNoTracking().FirstAsync(x => x.Id == User.Id(), ct);
            return View(await ProfileAsync(account, form, ct));
        }

        TempData["Success"] = "Profile saved.";
        return Redirect("/portal/profile");
    }

    private async Task<ProfilePage> ProfileAsync(PortalAccount account, CustomerForm form, CancellationToken ct)
    {
        var photo = await _db
            .CustomerFiles.AsNoTracking()
            .Where(f => f.PortalAccountId == account.Id && f.Kind == CustomerFileKind.Photo)
            .OrderByDescending(f => f.Id)
            .FirstOrDefaultAsync(ct);
        return new ProfilePage(account, form, photo?.Id);
    }

    [HttpGet("profile/files/{id:int}")]
    public async Task<IActionResult> ProfileFile(int id, bool view = false)
    {
        var file = await _db
            .CustomerFiles.AsNoTracking()
            .FirstOrDefaultAsync(f => f.Id == id && f.PortalAccountId == User.Id());
        return file == null ? NotFound() : await this.SendFileAsync(file, view, _db, _store, _user, _time);
    }

    [HttpGet("password")]
    public async Task<IActionResult> Password(CancellationToken ct)
    {
        var account = await _db.PortalAccounts.AsNoTracking().FirstAsync(x => x.Id == User.Id(), ct);
        return View(
            new CustomerPasswordPage(
                !User.HasClaim(Auth.ByCode, "1"),
                account.UserName == null,
                User.HasClaim(Auth.MustChange, "1")
            )
        );
    }

    [HttpPost("password")]
    [EnableRateLimiting("sign-in")]
    public async Task<IActionResult> Password(
        string? userName,
        string? current,
        string? next,
        string? confirm,
        CancellationToken ct
    )
    {
        var byCode = User.HasClaim(Auth.ByCode, "1");
        var account = await _accounts.ChangePasswordAsync(User.Id(), userName, current, next, confirm, byCode, ct);
        await HttpContext.SignInCustomerAsync(account, byCode);
        TempData["Success"] = $"Password saved. Your user name is {account.UserName}.";
        return Redirect("/portal/profile");
    }

    [HttpGet("notifications")]
    public async Task<IActionResult> Notifications(CancellationToken ct)
    {
        return View(
            "Notifications",
            new NotificationPage(
                await _db
                    .Notifications.AsNoTracking()
                    .Where(n => n.PortalAccountId == User.Id())
                    .OrderByDescending(n => n.Id)
                    .Take(100)
                    .ToListAsync(ct),
                true
            )
        );
    }

    [HttpGet("notifications/count")]
    public async Task<IActionResult> NotificationCount(CancellationToken ct)
    {
        return Json(await _db.Notifications.CountAsync(n => n.PortalAccountId == User.Id() && n.ReadUtc == null, ct));
    }

    [HttpPost("notifications/read")]
    public async Task<IActionResult> MarkRead(CancellationToken ct)
    {
        await _db
            .Notifications.Where(n => n.PortalAccountId == User.Id() && n.ReadUtc == null)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.ReadUtc, _clock.UtcNow), ct);
        return Redirect("/portal/notifications");
    }
}
