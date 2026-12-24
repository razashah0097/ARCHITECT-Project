using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Entities;
using ArchitectPortal.Domain.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static ArchitectPortal.Tests.PortalFixture;

namespace ArchitectPortal.Tests;

public class CustomerAccountTests : IClassFixture<PortalFixture>
{
    private const string Password = "Customer-Pass-1";

    private readonly PortalFixture _f;

    public CustomerAccountTests(PortalFixture f)
    {
        _f = f;
    }

    private static CustomerForm Form(TestPlot p, string? cnic = null)
    {
        return new()
        {
            PlotNo = p.PlotNo,
            Block = "a",
            Cnic = cnic ?? p.Cnic,
            RegistrationNo = "R-1",
            FullName = "Test Owner",
            GuardianName = "Test Parent",
            MobileNo = "0300-1234567",
            City = "Lahore",
            PermanentAddress = "Street 1",
            UserName = "User." + p.PlotNo,
            Password = Password,
            ConfirmPassword = Password,
        };
    }

    private Task<SignUp> SignUp(CustomerForm form)
    {
        return _f.As(false, p =>
            p.GetRequiredService<CustomerAccountService>().SignUpAsync(form, null, Pdf("cnic.pdf"), Pdf("noc.pdf"))
        );
    }

    private Task<PasswordSignIn> Enter(string? user, string password = Password)
    {
        return _f.As(false, p => p.GetRequiredService<CustomerAccountService>().SignInAsync(user, password));
    }

    private Task Approve(int id) => _f.Staff<CustomerAccountService>(s => s.ApproveAsync(id));

    private static async Task Refused(string part, Func<Task> act)
    {
        Assert.Contains(
            part,
            (await Assert.ThrowsAnyAsync<DomainRuleException>(act)).Message,
            StringComparison.OrdinalIgnoreCase
        );
    }

    [Fact]
    public async Task A_sign_up_gives_no_access_until_staff_approve_it()
    {
        var plot = await _f.NewPlotAsync();
        var request = await _f.NewRequestAsync(plot);
        var form = Form(plot);
        var signUp = await SignUp(form);
        Assert.Contains("still checking", (await Enter(form.UserName)).Message);
        Assert.Null((await Enter(form.UserName, "wrong")).Message);

        await Approve(signUp.Id);
        var account = (await Enter(form.UserName!.ToUpper())).Account!;
        Assert.Equal("Owner", account.CustomerName); // the name on the plot record, not the one typed
        Assert.Equal(account.Id, (await _f.LoadAsync(request.Id)).PortalAccountId);
        Assert.Equal(2, await _f.Read(db => db.CustomerFiles.CountAsync(x => x.PortalAccountId == account.Id)));
        await Refused("already approved", () => Approve(signUp.Id));

        // The customer can look, but works on the request only once it is paid.
        await Refused("payment", () =>
            _f.Customer<RequestService>(x => x.UploadByCustomerAsync(request.Documents[0].Id, account.Id, Pdf()))
        );
        await _f.PayAsync(await _f.NewChallanAsync(request.Id));
        Assert.Equal(account.Id, (await _f.LoadAsync(request.Id)).PortalAccountId);
        await _f.Customer<RequestService>(x => x.UploadByCustomerAsync(request.Documents[0].Id, account.Id, Pdf()));
    }

    [Fact]
    public async Task Details_that_do_not_match_the_plot_record_never_open_an_account()
    {
        var plot = await _f.NewPlotAsync();
        var form = Form(plot, "22222-2222222-2");
        var signUp = await SignUp(form); // the visitor is not told that anything is wrong
        await Refused("do not match", () => Approve(signUp.Id));
        await Refused("remark", () => _f.Staff<CustomerAccountService>(x => x.RejectAsync(signUp.Id, " ")));
        await _f.Staff<CustomerAccountService>(x => x.RejectAsync(signUp.Id, "Wrong CNIC."));
        Assert.Contains("Wrong CNIC", (await Enter(form.UserName)).Message);
        await Approve((await SignUp(Form(plot))).Id); // the rejected form gave the user name back
        Assert.NotNull((await Enter(form.UserName)).Account);
    }

    [Fact]
    public async Task An_incomplete_or_duplicate_sign_up_is_refused()
    {
        var plot = await _f.NewPlotAsync();
        await Refused("NOC", () =>
            _f.Customer<CustomerAccountService>(s => s.SignUpAsync(Form(plot), null, Pdf(), null))
        );
        await Refused("do not match its file type", () =>
            _f.Customer<CustomerAccountService>(s =>
                s.SignUpAsync(Form(plot), null, Pdf(), File("noc.pdf", "<html>"u8.ToArray()))
            )
        );
        var weak = Form(plot);
        weak.Password = weak.ConfirmPassword = "short1";
        await Refused("password", () => SignUp(weak));
        await SignUp(Form(plot));
        await Refused("taken", () => SignUp(Form(plot)));
    }

    [Fact]
    public async Task Staff_create_an_account_with_a_temporary_password()
    {
        var plot = await _f.NewPlotAsync();
        var form = Form(plot);
        var account = await _f.As(true, p =>
            p.GetRequiredService<CustomerAccountService>().CreateAsync(plot.Ref, form)
        );
        await Refused("already has an account", () =>
            _f.Staff<CustomerAccountService>(s => s.CreateAsync(plot.Ref, form))
        );
        Assert.True((await Enter(form.UserName)).Account!.MustChangePassword);
        await Refused("current password", () =>
            _f.Customer<CustomerAccountService>(s =>
                s.ChangePasswordAsync(account.Id, null, "wrong", "Another-Pass-2", "Another-Pass-2", false)
            )
        );
        await _f.Customer<CustomerAccountService>(s =>
            s.ChangePasswordAsync(account.Id, null, Password, "Another-Pass-2", "Another-Pass-2", false)
        );
        Assert.Null((await Enter(form.UserName)).Account);
        Assert.False((await Enter(form.UserName, "Another-Pass-2")).Account!.MustChangePassword);
        Assert.Equal(account.Id, (await _f.NewRequestAsync(plot)).PortalAccountId);
    }

    [Fact]
    public async Task Password_sign_in_locks_and_follows_the_plot_record()
    {
        var plot = await _f.NewPlotAsync();
        var form = Form(plot);
        var account = await _f.As(true, p =>
            p.GetRequiredService<CustomerAccountService>().CreateAsync(plot.Ref, form)
        );
        for (var i = 0; i < 5; i++)
        {
            Assert.Null((await Enter(form.UserName, "wrong")).Account);
        }

        Assert.Null((await Enter(form.UserName)).Account);
        _f.Time.Shift(TimeSpan.FromMinutes(16));
        Assert.NotNull((await Enter(form.UserName)).Account);
        await _f.Staff<PortalAccessService>(s => s.SetBlockedAsync(account.Id, true));
        Assert.Null((await Enter(form.UserName)).Account);
        await _f.Staff<PortalAccessService>(s => s.SetBlockedAsync(account.Id, false));
        await _f.Sql("UPDATE MEM_PLOT SET CNIC = '99999-9999999-9' WHERE PLOT_ID = @p0", int.Parse(plot.Ref));
        Assert.Null((await Enter(form.UserName)).Account);
    }

    [Fact]
    public async Task A_customer_without_a_password_chooses_one_after_a_code()
    {
        var request = await _f.PaidRequestAsync();
        var id = request.PortalAccountId!.Value;
        await Refused("current password", () =>
            _f.Customer<CustomerAccountService>(s =>
                s.ChangePasswordAsync(id, "coded", null, Password, Password, false)
            )
        );
        await _f.Customer<CustomerAccountService>(s =>
            s.ChangePasswordAsync(id, "coded", null, Password, Password, true)
        );
        Assert.Equal(id, (await Enter("coded")).Account!.Id);
        Assert.DoesNotContain(
            await _f.Read(db =>
                db.AuditLogs.Where(a => a.Entity == nameof(PortalAccount)).Select(a => a.Changes!).ToListAsync()
            ),
            c => c.Contains("AQAAAA")
        );
    }
}
