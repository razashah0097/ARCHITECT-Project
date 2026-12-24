using System.Text.Json;
using ArchitectPortal.Domain.Abstractions;
using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Entities;
using ArchitectPortal.Domain.Services;
using ArchitectPortal.Web.Infrastructure;
using ArchitectPortal.Web.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ArchitectPortal.Web.Controllers;

public class HomeController : Controller
{
    [HttpGet("/")]
    public IActionResult Index() => Redirect("/portal");

    [Route("/error/{code:int}"), IgnoreAntiforgeryToken]
    public IActionResult Error(int code) => View("Error", code);
}

[Route("portal")]
public class PortalAccountController(PortalAccessService access, CustomerAccountService accounts, IOptions<PortalOptions> options, IHostEnvironment env, ILogger<PortalAccountController> log) : Controller
{
    private const string Pending = "PendingSignIn";

    [HttpGet("login")]
    public IActionResult Login() => View(new CustomerLoginModel());

    [HttpPost("login"), EnableRateLimiting("sign-in")]
    public async Task<IActionResult> Login(CustomerLoginModel m, CancellationToken ct)
    {
        if (!ModelState.IsValid) return View(m);
        try
        {
            var code = await access.RequestCodeAsync(m.PlotNo, m.Block, m.Cnic, ct);
            if (env.IsDevelopment() && options.Value.ShowLoginCodeOnScreen) TempData["DevCode"] = code ?? "none: these details have no active portal account";
        }
        catch (PlotDirectoryUnavailableException e)
        {
            log.LogError(e.Cause, "The plot database is not reachable");
            ModelState.AddModelError("", "Sign-in is not available right now. Please try again shortly.");
            return View(m);
        }
        TempData[Pending] = JsonSerializer.Serialize(m);
        return Redirect("/portal/verify");
    }

    [HttpGet("verify")]
    public IActionResult Verify() => TempData.Peek(Pending) is string s ? View(JsonSerializer.Deserialize<CustomerLoginModel>(s)) : Redirect("/portal/login");

    [HttpPost("verify"), EnableRateLimiting("sign-in")]
    public async Task<IActionResult> Verify(string? code, CancellationToken ct)
    {
        if (TempData.Peek(Pending) is not string s) return Redirect("/portal/login");
        var m = JsonSerializer.Deserialize<CustomerLoginModel>(s)!;
        var account = await access.VerifyCodeAsync(m.PlotNo, m.Block, m.Cnic, code, ct);
        if (account == null) throw new DomainRuleException("That code is wrong or has expired. Check it, or go back and ask for a new one.");
        TempData.Remove(Pending);
        await HttpContext.SignInCustomerAsync(account, byCode: true);
        return Redirect("/portal");
    }

    [HttpGet("login/password")]
    public IActionResult PasswordLogin() => View(new PasswordLoginModel());

    [HttpPost("login/password"), EnableRateLimiting("sign-in")]
    public async Task<IActionResult> PasswordLogin(PasswordLoginModel m, CancellationToken ct)
    {
        if (!ModelState.IsValid) return View(m);
        try
        {
            var result = await accounts.SignInAsync(m.UserName, m.Password, ct);
            if (result.Account != null)
            {
                await HttpContext.SignInCustomerAsync(result.Account, byCode: false);
                return Redirect("/portal");
            }
            ModelState.AddModelError("", result.Message ?? "The user name or password is wrong. After five wrong tries, wait 15 minutes.");
        }
        catch (PlotDirectoryUnavailableException e)
        {
            log.LogError(e.Cause, "The plot database is not reachable");
            ModelState.AddModelError("", "Sign-in is not available right now. Please try again shortly.");
        }
        return View(m);
    }

    [HttpGet("sign-up")]
    public IActionResult SignUp() => View(new CustomerForm());

    [HttpPost("sign-up"), EnableRateLimiting("sign-up"), RequestSizeLimit(70 * 1024 * 1024)]
    public async Task<IActionResult> SignUp(CustomerForm form, IFormFile? photo, IFormFile? cnicCopy, IFormFile? noc, CancellationToken ct)
    {
        try { await accounts.SignUpAsync(form, Uploads.Optional(photo), Uploads.Optional(cnicCopy), Uploads.Optional(noc), ct); }
        catch (DomainRuleException e)
        {
            ModelState.Clear();
            ModelState.AddModelError("", e.Message);
            return View(form);
        }
        return Redirect("/portal/sign-up/sent");
    }

    [HttpGet("sign-up/sent")]
    public IActionResult SignUpSent() => View();

    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(Auth.Customer);
        return Redirect("/portal/login");
    }
}

/// <summary>Every query here is limited to the signed-in customer's own account.</summary>
[Route("portal"), CustomerOnly]
public class PortalController(IPortalDb db, RequestService requests, CustomerAccountService accounts, InspectionService inspections, IFileStore store, ICurrentUser user, TimeProvider time, PortalClock clock) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var mine = await db.Requests.AsNoTracking().Include(r => r.Documents).Include(r => r.Messages).AsSplitQuery()
            .Where(r => r.PortalAccountId == User.Id()).OrderByDescending(r => r.Id).ToListAsync(ct);
        return mine.Count == 1 ? Redirect($"/portal/requests/{mine[0].Id}") : View(mine);
    }

    [HttpGet("requests/{id:int}")]
    public async Task<IActionResult> Details(int id, CancellationToken ct)
    {
        var r = await RequestQueries.Full(db).FirstOrDefaultAsync(x => x.Id == id && x.PortalAccountId == User.Id(), ct);
        return r == null ? NotFound() : View(new RequestPage(r, null, null));
    }

    [HttpPost("requests/{id:int}/documents/{documentId:int}/upload")]
    public async Task<IActionResult> Upload(int id, int documentId, IFormFile? file, CancellationToken ct)
    {
        await requests.UploadByCustomerAsync(documentId, User.Id(), Uploads.Required(file), ct);
        TempData["Success"] = "Document uploaded. The department will check it.";
        return Redirect($"/portal/requests/{id}");
    }

    [HttpPost("requests/{id:int}/messages")]
    public async Task<IActionResult> Message(int id, string body, int? replyToId, bool additionalInfo, IFormFile? file, CancellationToken ct)
    {
        await requests.SendByCustomerAsync(id, User.Id(), body, replyToId, additionalInfo, Uploads.Optional(file), ct);
        TempData["Success"] = replyToId != null ? "Answer sent." : "Sent to the department.";
        return Redirect($"/portal/requests/{id}");
    }

    [HttpGet("challans/{id:int}")]
    public async Task<IActionResult> Challan(int id, CancellationToken ct)
    {
        var c = await db.Challans.AsNoTracking().Include(x => x.Request).FirstOrDefaultAsync(x => x.Id == id && x.Request!.PortalAccountId == User.Id(), ct);
        return c == null ? NotFound() : View("ChallanPrint", new ChallanPrintPage(c, $"/portal/requests/{c.RequestId}"));
    }

    [HttpGet("files/{id:int}")]
    public async Task<IActionResult> Download(int id, bool view = false)
    {
        var file = await db.Files.AsNoTracking().FirstOrDefaultAsync(f => f.Id == id && f.Request!.PortalAccountId == User.Id()
            && (f.Category != FileCategory.Drawing || db.Drawings.Any(d => d.FileId == f.Id && d.SharedWithCustomer))
            // Site photos come with the engineer's decision, not before it.
            && (f.Category != FileCategory.InspectionPhoto || db.Inspections.Any(i => i.Id == f.InspectionId && i.Status != InspectionStatus.Scheduled)));
        return file == null ? NotFound() : await this.SendFileAsync(file, view, db, store, user, time);
    }

    // ---- Site inspections ----

    [HttpGet("requests/{id:int}/inspections")]
    public async Task<IActionResult> Inspections(int id, CancellationToken ct)
    {
        var r = await db.Requests.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.PortalAccountId == User.Id(), ct);
        return r == null ? NotFound() : View("InspectionStages", new StagesPage(r, await inspections.StagesAsync(id, ct), true, clock.Today.ToString("yyyy-MM-dd")));
    }

    [HttpPost("requests/{id:int}/inspections")]
    public async Task<IActionResult> RequestVisit(int id, int stageId, DateOnly? date, VisitSlot slot, bool ready, string? note, List<IFormFile>? files, CancellationToken ct)
    {
        var i = await inspections.RequestVisitAsync(id, stageId, User.Id(), date, slot, ready, note, Uploads.Many(files), ct);
        TempData["Success"] = "Visit requested. This is not an approval: wait for the written release before you go past this stage.";
        return Redirect($"/portal/inspections/{i.Id}");
    }

    [HttpGet("inspections/{id:int}")]
    public async Task<IActionResult> Inspection(int id, CancellationToken ct)
    {
        var i = await InspectionQueries.Full(db).FirstOrDefaultAsync(x => x.Id == id && x.Request!.PortalAccountId == User.Id(), ct);
        return i == null ? NotFound() : View("Inspection", new InspectionPage(i, true, false, [], [], "", await InspectionQueries.NextAsync(db, i, ct)));
    }

    [HttpGet("inspections/{id:int}/report")]
    public async Task<IActionResult> InspectionReport(int id, CancellationToken ct)
    {
        var i = await InspectionQueries.Full(db).FirstOrDefaultAsync(x => x.Id == id && x.Request!.PortalAccountId == User.Id(), ct);
        return i is not { HasDecision: true } ? NotFound() : View("InspectionReport", new InspectionPage(i, true, false, [], [], ""));
    }

    [HttpPost("inspections/{id:int}/cancel")]
    public async Task<IActionResult> CancelVisit(int id, string? reason, CancellationToken ct)
    {
        await inspections.CancelAsync(id, User.Id(), reason, ct);
        TempData["Success"] = "Visit cancelled.";
        return Redirect($"/portal/inspections/{id}");
    }

    // ---- Profile ----

    [HttpGet("profile")]
    public async Task<IActionResult> Profile(CancellationToken ct)
    {
        var a = await db.PortalAccounts.AsNoTracking().FirstAsync(x => x.Id == User.Id(), ct);
        return View(await ProfileAsync(a, new CustomerForm
        {
            GuardianName = a.GuardianName, PhoneNo = a.PhoneNo, Email = a.Email, Gender = a.Gender, Country = a.Country, City = a.City,
            TemporaryAddress = a.TemporaryAddress, PermanentAddress = a.PermanentAddress
        }, ct));
    }

    [HttpPost("profile")]
    public async Task<IActionResult> Profile(CustomerForm form, IFormFile? photo, CancellationToken ct)
    {
        try { await accounts.UpdateProfileAsync(User.Id(), form, Uploads.Optional(photo), ct); }
        catch (DomainRuleException e)
        {
            ModelState.Clear();
            ModelState.AddModelError("", e.Message);
            return View(await ProfileAsync(await db.PortalAccounts.AsNoTracking().FirstAsync(x => x.Id == User.Id(), ct), form, ct));
        }
        TempData["Success"] = "Profile saved.";
        return Redirect("/portal/profile");
    }

    private async Task<ProfilePage> ProfileAsync(PortalAccount a, CustomerForm form, CancellationToken ct) =>
        new(a, form, await db.CustomerFiles.Where(f => f.PortalAccountId == a.Id && f.Kind == CustomerFileKind.Photo).OrderByDescending(f => f.Id).Select(f => (int?)f.Id).FirstOrDefaultAsync(ct));

    [HttpGet("profile/files/{id:int}")]
    public async Task<IActionResult> ProfileFile(int id, bool view = false)
    {
        var file = await db.CustomerFiles.AsNoTracking().FirstOrDefaultAsync(f => f.Id == id && f.PortalAccountId == User.Id());
        return file == null ? NotFound() : await this.SendFileAsync(file, view, db, store, user, time);
    }

    [HttpGet("password")]
    public async Task<IActionResult> Password(CancellationToken ct)
    {
        var a = await db.PortalAccounts.AsNoTracking().FirstAsync(x => x.Id == User.Id(), ct);
        return View(new CustomerPasswordPage(!User.HasClaim(Auth.ByCode, "1"), a.UserName == null, User.HasClaim(Auth.MustChange, "1")));
    }

    [HttpPost("password"), EnableRateLimiting("sign-in")]
    public async Task<IActionResult> Password(string? userName, string? current, string? next, string? confirm, CancellationToken ct)
    {
        var byCode = User.HasClaim(Auth.ByCode, "1");
        var a = await accounts.ChangePasswordAsync(User.Id(), userName, current, next, confirm, byCode, ct);
        await HttpContext.SignInCustomerAsync(a, byCode);
        TempData["Success"] = $"Password saved. Your user name is {a.UserName}.";
        return Redirect("/portal/profile");
    }

    [HttpGet("notifications")]
    public async Task<IActionResult> Notifications(CancellationToken ct) =>
        View("Notifications", new NotificationPage(await db.Notifications.AsNoTracking().Where(n => n.PortalAccountId == User.Id())
            .OrderByDescending(n => n.Id).Take(100).ToListAsync(ct), true));

    [HttpGet("notifications/count")]
    public async Task<IActionResult> NotificationCount(CancellationToken ct) =>
        Json(await db.Notifications.CountAsync(n => n.PortalAccountId == User.Id() && n.ReadUtc == null, ct));

    [HttpPost("notifications/read")]
    public async Task<IActionResult> MarkRead(CancellationToken ct)
    {
        await db.Notifications.Where(n => n.PortalAccountId == User.Id() && n.ReadUtc == null)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.ReadUtc, clock.UtcNow), ct);
        return Redirect("/portal/notifications");
    }
}
