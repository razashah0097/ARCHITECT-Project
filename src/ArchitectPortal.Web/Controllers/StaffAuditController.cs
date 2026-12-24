using ArchitectPortal.Domain.Abstractions;
using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Entities;
using ArchitectPortal.Web.Infrastructure;
using ArchitectPortal.Web.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ArchitectPortal.Web.Controllers;

[Route("staff/audit")]
[StaffOnly(StaffRole.SystemAdministrator, StaffRole.DepartmentHead)]
public class StaffAuditController : Controller
{
    private readonly IPortalDb _db;

    public StaffAuditController(IPortalDb db)
    {
        _db = db;
    }

    [HttpGet("")]
    public async Task<IActionResult> Index(
        string? actor,
        string? entity,
        string? entityId,
        int page = 1,
        CancellationToken ct = default
    )
    {
        var query = _db.AuditLogs.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(actor))
        {
            query = query.Where(a => a.Actor.Contains(actor.Trim()));
        }

        if (!string.IsNullOrWhiteSpace(entity))
        {
            query = query.Where(a => a.Entity == entity);
        }

        if (!string.IsNullOrWhiteSpace(entityId))
        {
            query = query.Where(a => a.EntityId == entityId.Trim());
        }

        page = Math.Max(1, page);
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(a => a.Id).Skip((page - 1) * 50).Take(50).ToListAsync(ct);
        var entities = await _db.AuditLogs.Select(a => a.Entity).Distinct().OrderBy(e => e).ToListAsync(ct);
        return View(new AuditPage(actor, entity, entityId, entities, new Paged<AuditLog>(items, page, total, 50)));
    }
}
