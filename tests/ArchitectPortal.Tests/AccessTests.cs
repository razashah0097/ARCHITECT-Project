using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Entities;
using ArchitectPortal.Domain.Services;
using Microsoft.Extensions.DependencyInjection;

namespace ArchitectPortal.Tests;

public class AccessTests : IClassFixture<PortalFixture>
{
    private readonly PortalFixture _f;

    public AccessTests(PortalFixture f)
    {
        _f = f;
    }

    private Task<string?> Ask(ArchRequest request)
    {
        return _f.As(false, p =>
            p.GetRequiredService<PortalAccessService>().RequestCodeAsync(request.PlotNo, request.Block, request.Cnic)
        );
    }

    private Task<PortalAccount?> Enter(ArchRequest request, string? code)
    {
        return _f.As(false, p =>
            p.GetRequiredService<PortalAccessService>()
                .VerifyCodeAsync(request.PlotNo, request.Block, request.Cnic, code)
        );
    }

    [Fact]
    public async Task No_access_before_payment()
    {
        var request = await _f.NewRequestAsync(await _f.NewPlotAsync());
        Assert.Null(await Ask(request));
    }

    [Fact]
    public async Task A_code_works_once_and_only_in_time()
    {
        var request = await _f.PaidRequestAsync();
        var code = await Ask(request);
        Assert.NotNull((await Enter(request, code))!.ActivatedUtc);
        Assert.Null(await Enter(request, code));
        code = await Ask(request);
        _f.Time.Shift(TimeSpan.FromMinutes(11));
        Assert.Null(await Enter(request, code));
    }

    [Fact]
    public async Task Guessing_kills_the_code()
    {
        var request = await _f.PaidRequestAsync();
        var code = await Ask(request);
        for (var i = 0; i < 5; i++)
        {
            Assert.Null(await Enter(request, code == "000000" ? "111111" : "000000"));
        }

        Assert.Null(await Enter(request, code));
    }

    [Fact]
    public async Task At_most_five_codes_an_hour()
    {
        var request = await _f.PaidRequestAsync();
        for (var i = 0; i < 5; i++)
        {
            Assert.NotNull(await Ask(request));
        }

        Assert.Null(await Ask(request));
    }

    [Fact]
    public async Task A_counter_code_survives_the_send_code_step()
    {
        var request = await _f.PaidRequestAsync();
        var counter = await _f.As(true, p =>
            p.GetRequiredService<PortalAccessService>().IssueCodeAtCounterAsync(request.PortalAccountId!.Value)
        );
        await Ask(request);
        Assert.NotNull(await Enter(request, counter));
    }

    [Fact]
    public async Task Access_ends_when_the_plot_is_transferred_or_the_account_is_blocked()
    {
        var request = await _f.PaidRequestAsync();
        await _f.Staff<PortalAccessService>(s => s.SetBlockedAsync(request.PortalAccountId!.Value, true));
        Assert.Null(await Ask(request));
        await _f.Staff<PortalAccessService>(s => s.SetBlockedAsync(request.PortalAccountId!.Value, false));
        Assert.NotNull(await Ask(request));
        await _f.Sql("UPDATE MEM_PLOT SET CNIC = '99999-9999999-9' WHERE PLOT_ID = @p0", int.Parse(request.PlotRef));
        Assert.Null(await Ask(request));
    }

    [Fact]
    public async Task Staff_accounts_lock_after_five_wrong_passwords()
    {
        await _f.Staff<StaffService>(s =>
            s.CreateAsync("lockme", "Lock Me", StaffRole.ArchitectDepartment, "Password-123")
        );
        Task<StaffUser?> Try(string p) =>
            _f.As(false, x => x.GetRequiredService<StaffService>().SignInAsync("LockMe", p));
        Assert.NotNull(await Try("Password-123"));
        for (var i = 0; i < 5; i++)
        {
            Assert.Null(await Try("wrong"));
        }

        Assert.Null(await Try("Password-123"));
        _f.Time.Shift(TimeSpan.FromMinutes(16));
        Assert.NotNull(await Try("Password-123"));
        Assert.Null(await _f.As(false, x => x.GetRequiredService<StaffService>().SignInAsync("nobody", "x")));
    }
}
