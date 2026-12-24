using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Services;
using ArchitectPortal.Web.Infrastructure;
using ArchitectPortal.Web.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ArchitectPortal.Web.Controllers;

[Route("staff")]
public class StaffAccountController(StaffService staff) : Controller
{
    [HttpGet("login")]
    public IActionResult Login(string? returnUrl) => View(new StaffLoginModel { ReturnUrl = returnUrl });

    [HttpPost("login"), EnableRateLimiting("sign-in")]
    public async Task<IActionResult> Login(StaffLoginModel m, CancellationToken ct)
    {
        if (!ModelState.IsValid) return View(m);
        var user = await staff.SignInAsync(m.UserName, m.Password, ct);
        if (user == null)
        {
            ModelState.AddModelError("", "The user name or password is wrong, or the account is locked. After five wrong tries it locks for 15 minutes.");
            return View(m);
        }
        await HttpContext.SignInStaffAsync(user);
        return user.MustChangePassword ? Redirect("/staff/password") : Url.IsLocalUrl(m.ReturnUrl) ? Redirect(m.ReturnUrl) : Redirect("/staff");
    }

    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(Auth.Staff);
        return Redirect("/staff/login");
    }

    [HttpGet("password"), StaffOnly]
    public IActionResult Password() => View();

    [HttpPost("password"), StaffOnly]
    public async Task<IActionResult> Password(string current, string next, string confirm, CancellationToken ct)
    {
        if (next != confirm) throw new DomainRuleException("The two new passwords are different.");
        var user = await staff.ChangePasswordAsync(User.Id(), current ?? "", next ?? "", ct);
        await HttpContext.SignInStaffAsync(user);
        TempData["Success"] = "Password changed.";
        return Redirect("/staff");
    }

    [HttpGet("denied"), StaffOnly]
    public IActionResult Denied() => View();
}
