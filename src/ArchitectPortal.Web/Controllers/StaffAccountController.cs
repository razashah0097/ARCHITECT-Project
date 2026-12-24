using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Services;
using ArchitectPortal.Web.Infrastructure;
using ArchitectPortal.Web.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ArchitectPortal.Web.Controllers;

[Route("staff")]
public class StaffAccountController : Controller
{
    private readonly StaffService _staff;

    public StaffAccountController(StaffService staff)
    {
        _staff = staff;
    }

    [HttpGet("login")]
    public IActionResult Login(string? returnUrl)
    {
        return View(new StaffLoginModel { ReturnUrl = returnUrl });
    }

    [HttpPost("login")]
    [EnableRateLimiting("sign-in")]
    public async Task<IActionResult> Login(StaffLoginModel model, CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var user = await _staff.SignInAsync(model.UserName, model.Password, ct);
        if (user == null)
        {
            ModelState.AddModelError(
                "",
                "The user name or password is wrong, or the account is locked. After five wrong tries it locks for 15 minutes."
            );
            return View(model);
        }

        await HttpContext.SignInStaffAsync(user);
        return user.MustChangePassword ? Redirect("/staff/password")
            : Url.IsLocalUrl(model.ReturnUrl) ? Redirect(model.ReturnUrl)
            : Redirect("/staff");
    }

    /// <summary>
    /// Has no form token check. The token belongs to the signed-in user, but this page also has to work when the
    /// session is already over. The worst another site could do here is sign somebody out.
    /// </summary>
    [HttpPost("logout")]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(Auth.Staff);
        return Redirect("/staff/login");
    }

    [HttpGet("password")]
    [StaffOnly]
    public IActionResult Password()
    {
        return View();
    }

    [HttpPost("password")]
    [StaffOnly]
    public async Task<IActionResult> Password(string current, string next, string confirm, CancellationToken ct)
    {
        if (next != confirm)
        {
            throw new DomainRuleException("The two new passwords are different.");
        }

        var user = await _staff.ChangePasswordAsync(User.Id(), current ?? "", next ?? "", ct);
        await HttpContext.SignInStaffAsync(user);
        TempData["Success"] = "Password changed.";
        return Redirect("/staff");
    }

    [HttpGet("denied")]
    [StaffOnly]
    public IActionResult Denied()
    {
        return View();
    }
}
