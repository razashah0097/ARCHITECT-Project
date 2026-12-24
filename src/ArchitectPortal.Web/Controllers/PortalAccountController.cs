using System.Text.Json;
using ArchitectPortal.Domain.Abstractions;
using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Services;
using ArchitectPortal.Web.Infrastructure;
using ArchitectPortal.Web.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace ArchitectPortal.Web.Controllers;

[Route("portal")]
public class PortalAccountController : Controller
{
    private const string Pending = "PendingSignIn";

    private readonly PortalAccessService _access;
    private readonly CustomerAccountService _accounts;
    private readonly IOptions<PortalOptions> _options;
    private readonly IHostEnvironment _env;
    private readonly ILogger<PortalAccountController> _log;

    public PortalAccountController(
        PortalAccessService access,
        CustomerAccountService accounts,
        IOptions<PortalOptions> options,
        IHostEnvironment env,
        ILogger<PortalAccountController> log
    )
    {
        _access = access;
        _accounts = accounts;
        _options = options;
        _env = env;
        _log = log;
    }

    [HttpGet("login")]
    public IActionResult Login()
    {
        return View(new CustomerLoginModel());
    }

    [HttpPost("login")]
    [EnableRateLimiting("sign-in")]
    public async Task<IActionResult> Login(CustomerLoginModel model, CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        try
        {
            var code = await _access.RequestCodeAsync(model.PlotNo, model.Block, model.Cnic, ct);
            if (_env.IsDevelopment() && _options.Value.ShowLoginCodeOnScreen)
            {
                TempData["DevCode"] = code ?? "none: these details have no active portal account";
            }
        }
        catch (PlotDirectoryUnavailableException ex)
        {
            _log.LogError(ex.Cause, "The plot database is not reachable");
            ModelState.AddModelError("", "Sign-in is not available right now. Please try again shortly.");
            return View(model);
        }

        TempData[Pending] = JsonSerializer.Serialize(model);
        return Redirect("/portal/verify");
    }

    [HttpGet("verify")]
    public IActionResult Verify()
    {
        var saved = TempData.Peek(Pending) as string;
        if (saved == null)
        {
            return Redirect("/portal/login");
        }

        return View(JsonSerializer.Deserialize<CustomerLoginModel>(saved));
    }

    [HttpPost("verify")]
    [EnableRateLimiting("sign-in")]
    public async Task<IActionResult> Verify(string? code, CancellationToken ct)
    {
        var saved = TempData.Peek(Pending) as string;
        if (saved == null)
        {
            return Redirect("/portal/login");
        }

        var model = JsonSerializer.Deserialize<CustomerLoginModel>(saved)!;
        var account = await _access.VerifyCodeAsync(model.PlotNo, model.Block, model.Cnic, code, ct);
        if (account == null)
        {
            throw new DomainRuleException(
                "That code is wrong or has expired. Check it, or go back and ask for a new one."
            );
        }

        TempData.Remove(Pending);
        await HttpContext.SignInCustomerAsync(account, byCode: true);
        return Redirect("/portal");
    }

    [HttpGet("login/password")]
    public IActionResult PasswordLogin()
    {
        return View(new PasswordLoginModel());
    }

    [HttpPost("login/password")]
    [EnableRateLimiting("sign-in")]
    public async Task<IActionResult> PasswordLogin(PasswordLoginModel model, CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        try
        {
            var result = await _accounts.SignInAsync(model.UserName, model.Password, ct);
            if (result.Account != null)
            {
                await HttpContext.SignInCustomerAsync(result.Account, byCode: false);
                return Redirect("/portal");
            }

            ModelState.AddModelError(
                "",
                result.Message ?? "The user name or password is wrong. After five wrong tries, wait 15 minutes."
            );
        }
        catch (PlotDirectoryUnavailableException ex)
        {
            _log.LogError(ex.Cause, "The plot database is not reachable");
            ModelState.AddModelError("", "Sign-in is not available right now. Please try again shortly.");
        }

        return View(model);
    }

    [HttpGet("sign-up")]
    public IActionResult SignUp()
    {
        return View(new CustomerForm());
    }

    [HttpPost("sign-up")]
    [EnableRateLimiting("sign-up")]
    [RequestSizeLimit(70 * 1024 * 1024)]
    public async Task<IActionResult> SignUp(
        CustomerForm form,
        IFormFile? photo,
        IFormFile? cnicCopy,
        IFormFile? noc,
        CancellationToken ct
    )
    {
        try
        {
            await _accounts.SignUpAsync(
                form,
                Uploads.Optional(photo),
                Uploads.Optional(cnicCopy),
                Uploads.Optional(noc),
                ct
            );
        }
        catch (DomainRuleException ex)
        {
            ModelState.Clear();
            ModelState.AddModelError("", ex.Message);
            return View(form);
        }

        return Redirect("/portal/sign-up/sent");
    }

    [HttpGet("sign-up/sent")]
    public IActionResult SignUpSent()
    {
        return View();
    }

    /// <summary>
    /// Has no form token check. The token belongs to the signed-in user, but this page also has to work when the
    /// session is already over. The worst another site could do here is sign somebody out.
    /// </summary>
    [HttpPost("logout")]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(Auth.Customer);
        return Redirect("/portal/login");
    }
}
