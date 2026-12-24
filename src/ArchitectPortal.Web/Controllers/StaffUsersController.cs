using ArchitectPortal.Domain.Abstractions;
using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Entities;
using ArchitectPortal.Domain.Services;
using ArchitectPortal.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ArchitectPortal.Web.Controllers;

[Route("staff/users")]
[StaffOnly(StaffRole.SystemAdministrator)]
public class StaffUsersController : Controller
{
    private readonly IPortalDb _db;
    private readonly StaffService _staff;

    public StaffUsersController(IPortalDb db, StaffService staff)
    {
        _db = db;
        _staff = staff;
    }

    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        return View(await _db.StaffUsers.AsNoTracking().OrderBy(u => u.FullName).ToListAsync(ct));
    }

    [HttpGet("new")]
    public IActionResult New()
    {
        return View(
            "Edit",
            new StaffUser
            {
                UserName = "",
                FullName = "",
                Role = StaffRole.ArchitectDepartment,
            }
        );
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        var staffUser = await _db.StaffUsers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        return staffUser == null ? NotFound() : View(staffUser);
    }

    [HttpPost("save")]
    public async Task<IActionResult> Save(
        int id,
        string? userName,
        string? fullName,
        StaffRole role,
        bool active,
        string? password,
        CancellationToken ct
    )
    {
        try
        {
            if (id == 0)
            {
                await _staff.CreateAsync(userName ?? "", fullName ?? "", role, password ?? "", ct: ct);
            }
            else
            {
                await _staff.UpdateAsync(id, fullName ?? "", role, active, password, User.Id(), ct);
            }
        }
        catch (DomainRuleException ex)
        {
            ModelState.Clear();
            ModelState.AddModelError("", ex.Message);
            return View(
                "Edit",
                new StaffUser
                {
                    Id = id,
                    UserName = userName ?? "",
                    FullName = fullName ?? "",
                    Role = role,
                    Active = active,
                }
            );
        }

        if (id == User.Id())
        {
            var me = await _db.StaffUsers.AsNoTracking().FirstAsync(u => u.Id == id, ct);
            await HttpContext.SignInStaffAsync(me);
        }

        TempData["Success"] = "User saved.";
        return Redirect("/staff/users");
    }
}
