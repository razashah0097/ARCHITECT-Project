using ArchitectPortal.Domain.Abstractions;
using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Entities;
using ArchitectPortal.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ArchitectPortal.Web.Controllers;

[Route("staff/document-types")]
[StaffOnly(StaffRole.SystemAdministrator, StaffRole.ArchitectDepartment)]
public class StaffDocumentTypesController : Controller
{
    private readonly IPortalDb _db;

    public StaffDocumentTypesController(IPortalDb db)
    {
        _db = db;
    }

    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        return View(
            await _db.DocumentTypes.AsNoTracking().OrderBy(t => t.SortOrder).ThenBy(t => t.Name).ToListAsync(ct)
        );
    }

    [HttpPost("save")]
    public async Task<IActionResult> Save(
        int id,
        string? name,
        bool mandatory,
        bool active,
        bool outOfHouseOnly,
        int sortOrder,
        CancellationToken ct
    )
    {
        name = name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 200)
        {
            throw new DomainRuleException("Enter a document name of up to 200 characters.");
        }

        if (await _db.DocumentTypes.AnyAsync(t => t.Name == name && t.Id != id, ct))
        {
            throw new DomainRuleException("That document is already listed.");
        }

        DocumentType? type;
        if (id == 0)
        {
            type = new DocumentType { Name = name };
            _db.DocumentTypes.Add(type);
        }
        else
        {
            type = await _db.DocumentTypes.FindAsync([id], ct);
            if (type == null)
            {
                throw new NotFoundException();
            }
        }

        type.Name = name;
        type.Mandatory = mandatory;
        type.Active = active;
        type.OutOfHouseOnly = outOfHouseOnly;
        type.SortOrder = sortOrder;
        await _db.SaveChangesAsync(ct);
        TempData["Success"] = "Saved. New requests will use this list.";
        return Redirect("/staff/document-types");
    }
}
