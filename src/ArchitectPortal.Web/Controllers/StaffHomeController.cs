using ArchitectPortal.Domain.Abstractions;
using ArchitectPortal.Domain.Services;
using ArchitectPortal.Web.Infrastructure;
using ArchitectPortal.Web.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ArchitectPortal.Web.Controllers;

[Route("staff")]
[StaffOnly]
public class StaffHomeController : Controller
{
    private readonly IPortalDb _db;
    private readonly DashboardService _dashboard;
    private readonly IFileStore _store;
    private readonly ICurrentUser _user;
    private readonly TimeProvider _time;
    private readonly PortalClock _clock;

    public StaffHomeController(
        IPortalDb db,
        DashboardService dashboard,
        IFileStore store,
        ICurrentUser user,
        TimeProvider time,
        PortalClock clock
    )
    {
        _db = db;
        _dashboard = dashboard;
        _store = store;
        _user = user;
        _time = time;
        _clock = clock;
    }

    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        return View(await _dashboard.GetAsync(ct));
    }

    [HttpGet("files/{id:int}")]
    public async Task<IActionResult> Download(int id, bool view = false)
    {
        var file = await _db.Files.AsNoTracking().FirstOrDefaultAsync(f => f.Id == id);
        return file == null ? NotFound() : await this.SendFileAsync(file, view, _db, _store, _user, _time);
    }

    [HttpGet("notifications")]
    public async Task<IActionResult> Notifications(CancellationToken ct)
    {
        return View(
            "Notifications",
            new NotificationPage(
                await _db
                    .Notifications.AsNoTracking()
                    .Where(n => n.StaffUserId == User.Id())
                    .OrderByDescending(n => n.Id)
                    .Take(100)
                    .ToListAsync(ct),
                false
            )
        );
    }

    [HttpGet("notifications/count")]
    public async Task<IActionResult> NotificationCount(CancellationToken ct)
    {
        return Json(await _db.Notifications.CountAsync(n => n.StaffUserId == User.Id() && n.ReadUtc == null, ct));
    }

    [HttpPost("notifications/read")]
    public async Task<IActionResult> MarkRead(CancellationToken ct)
    {
        await _db
            .Notifications.Where(n => n.StaffUserId == User.Id() && n.ReadUtc == null)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.ReadUtc, _clock.UtcNow), ct);
        return Redirect("/staff/notifications");
    }
}
