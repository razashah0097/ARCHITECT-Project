using System.Net;
using System.Text.RegularExpressions;
using ArchitectPortal.Domain.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace ArchitectPortal.Tests;

/// <summary>Runs the real website, because cookies and form tokens only exist there.</summary>
public class SignOutTests : IClassFixture<PortalFixture>, IDisposable
{
    private readonly PortalFixture _f;
    private readonly WebApplicationFactory<Program> _site;
    private readonly HttpClient _browser;

    public SignOutTests(PortalFixture f)
    {
        _f = f;
        _site = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseEnvironment("Development");
            host.UseSetting("ConnectionStrings:Portal", f.Connection);
        });
        _browser = _site.CreateClient(
            new WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false,
                BaseAddress = new Uri("https://localhost"),
            }
        );
    }

    public void Dispose()
    {
        _site.Dispose();
    }

    [Fact]
    public async Task Staff_are_signed_out()
    {
        await SendFormAsync("/staff/login", "/staff/login", ("UserName", "architect"), ("Password", "Demo-Pass-2026"));
        await CheckSignOutAsync("/staff", "/staff/logout", "/staff/login");
    }

    [Fact]
    public async Task Customers_are_signed_out()
    {
        var plot = await _f.NewPlotAsync();
        var form = new CustomerForm
        {
            UserName = "signs.out",
            Password = "First-Pass-1",
            MobileNo = "03001234567",
        };
        var account = await _f.As(true, p =>
            p.GetRequiredService<CustomerAccountService>().CreateAsync(plot.Ref, form)
        );
        // Without this, the portal first asks for a new password.
        await _f.Customer<CustomerAccountService>(s =>
            s.ChangePasswordAsync(account.Id, null, "First-Pass-1", "Second-Pass-2", "Second-Pass-2", false)
        );
        await SendFormAsync(
            "/portal/login/password",
            "/portal/login/password",
            ("UserName", "signs.out"),
            ("Password", "Second-Pass-2")
        );
        await CheckSignOutAsync("/portal", "/portal/logout", "/portal/login");
    }

    [Fact]
    public async Task Signing_out_twice_is_not_an_error()
    {
        var response = await _browser.PostAsync("/staff/logout", null);
        Assert.Equal("/staff/login", response.Headers.Location!.OriginalString);
    }

    private async Task CheckSignOutAsync(string homePage, string signOut, string signInPage)
    {
        var before = await _browser.GetAsync(homePage);
        Assert.Equal(HttpStatusCode.OK, before.StatusCode);

        var response = await SendFormAsync(homePage, signOut);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(signInPage, response.Headers.Location!.OriginalString);

        var after = await _browser.GetAsync(homePage);
        Assert.Equal(HttpStatusCode.Redirect, after.StatusCode);
        Assert.Contains(signInPage, after.Headers.Location!.OriginalString);
    }

    /// <summary>Opens a page and sends one of its forms, with the token from that page, as a browser does.</summary>
    private async Task<HttpResponseMessage> SendFormAsync(
        string page,
        string action,
        params (string Name, string Value)[] fields
    )
    {
        var html = await _browser.GetStringAsync(page);
        var token = Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
        var values = fields.ToDictionary(field => field.Name, field => field.Value);
        values["__RequestVerificationToken"] = token;
        return await _browser.PostAsync(action, new FormUrlEncodedContent(values));
    }
}
