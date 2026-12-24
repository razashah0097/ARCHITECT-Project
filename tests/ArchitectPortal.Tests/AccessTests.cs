using ArchitectPortal.Domain.Abstractions;
using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Entities;
using ArchitectPortal.Domain.Services;
using Microsoft.Extensions.DependencyInjection;

namespace ArchitectPortal.Tests;

public class AccessTests(PortalFixture f) : IClassFixture<PortalFixture>
{
    private Task<string?> Ask(ArchRequest r) => f.As(false, p => p.GetRequiredService<PortalAccessService>().RequestCodeAsync(r.PlotNo, r.Block, r.Cnic));
    private Task<PortalAccount?> Enter(ArchRequest r, string? code) => f.As(false, p => p.GetRequiredService<PortalAccessService>().VerifyCodeAsync(r.PlotNo, r.Block, r.Cnic, code));

    [Fact]
    public async Task No_access_before_payment()
    {
        var r = await f.NewRequestAsync(await f.NewPlotAsync());
        Assert.Null(await Ask(r));
    }

    [Fact]
    public async Task A_code_works_once_and_only_in_time()
    {
        var r = await f.PaidRequestAsync();
        var code = await Ask(r);
        Assert.NotNull((await Enter(r, code))!.ActivatedUtc);
        Assert.Null(await Enter(r, code));
        code = await Ask(r);
        f.Time.Shift(TimeSpan.FromMinutes(11));
        Assert.Null(await Enter(r, code));
    }

    [Fact]
    public async Task Guessing_kills_the_code()
    {
        var r = await f.PaidRequestAsync();
        var code = await Ask(r);
        for (var i = 0; i < 5; i++) Assert.Null(await Enter(r, code == "000000" ? "111111" : "000000"));
        Assert.Null(await Enter(r, code));
    }

    [Fact]
    public async Task At_most_five_codes_an_hour()
    {
        var r = await f.PaidRequestAsync();
        for (var i = 0; i < 5; i++) Assert.NotNull(await Ask(r));
        Assert.Null(await Ask(r));
    }

    [Fact]
    public async Task A_counter_code_survives_the_send_code_step()
    {
        var r = await f.PaidRequestAsync();
        var counter = await f.As(true, p => p.GetRequiredService<PortalAccessService>().IssueCodeAtCounterAsync(r.PortalAccountId!.Value));
        await Ask(r);
        Assert.NotNull(await Enter(r, counter));
    }

    [Fact]
    public async Task Access_ends_when_the_plot_is_transferred_or_the_account_is_blocked()
    {
        var r = await f.PaidRequestAsync();
        await f.Staff<PortalAccessService>(s => s.SetBlockedAsync(r.PortalAccountId!.Value, true));
        Assert.Null(await Ask(r));
        await f.Staff<PortalAccessService>(s => s.SetBlockedAsync(r.PortalAccountId!.Value, false));
        Assert.NotNull(await Ask(r));
        await f.Sql("UPDATE MEM_PLOT SET CNIC = '99999-9999999-9' WHERE PLOT_ID = @p0", int.Parse(r.PlotRef));
        Assert.Null(await Ask(r));
    }

    [Fact]
    public async Task Staff_accounts_lock_after_five_wrong_passwords()
    {
        await f.Staff<StaffService>(s => s.CreateAsync("lockme", "Lock Me", StaffRole.ArchitectDepartment, "Password-123"));
        Task<StaffUser?> Try(string p) => f.As(false, x => x.GetRequiredService<StaffService>().SignInAsync("LockMe", p));
        Assert.NotNull(await Try("Password-123"));
        for (var i = 0; i < 5; i++) Assert.Null(await Try("wrong"));
        Assert.Null(await Try("Password-123"));
        f.Time.Shift(TimeSpan.FromMinutes(16));
        Assert.NotNull(await Try("Password-123"));
        Assert.Null(await f.As(false, x => x.GetRequiredService<StaffService>().SignInAsync("nobody", "x")));
    }
}
