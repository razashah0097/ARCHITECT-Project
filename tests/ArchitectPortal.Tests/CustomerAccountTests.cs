using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Entities;
using ArchitectPortal.Domain.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static ArchitectPortal.Tests.PortalFixture;

namespace ArchitectPortal.Tests;

public class CustomerAccountTests(PortalFixture f) : IClassFixture<PortalFixture>
{
    private const string Password = "Customer-Pass-1";

    private static CustomerForm Form(TestPlot p, string? cnic = null) => new()
    {
        PlotNo = p.PlotNo, Block = "a", Cnic = cnic ?? p.Cnic, RegistrationNo = "R-1", FullName = "Test Owner", GuardianName = "Test Parent",
        MobileNo = "0300-1234567", City = "Lahore", PermanentAddress = "Street 1", UserName = "User." + p.PlotNo, Password = Password, ConfirmPassword = Password
    };

    private Task<SignUp> SignUp(CustomerForm form) =>
        f.As(false, p => p.GetRequiredService<CustomerAccountService>().SignUpAsync(form, null, Pdf("cnic.pdf"), Pdf("noc.pdf")));
    private Task<PasswordSignIn> Enter(string? user, string password = Password) =>
        f.As(false, p => p.GetRequiredService<CustomerAccountService>().SignInAsync(user, password));
    private Task Approve(int id) => f.Staff<CustomerAccountService>(s => s.ApproveAsync(id));
    private static async Task Refused(string part, Func<Task> act) =>
        Assert.Contains(part, (await Assert.ThrowsAnyAsync<DomainRuleException>(act)).Message, StringComparison.OrdinalIgnoreCase);

    [Fact]
    public async Task A_sign_up_gives_no_access_until_staff_approve_it()
    {
        var plot = await f.NewPlotAsync();
        var r = await f.NewRequestAsync(plot);
        var form = Form(plot);
        var s = await SignUp(form);
        Assert.Contains("still checking", (await Enter(form.UserName)).Message);
        Assert.Null((await Enter(form.UserName, "wrong")).Message);

        await Approve(s.Id);
        var account = (await Enter(form.UserName!.ToUpper())).Account!;
        Assert.Equal("Owner", account.CustomerName); // the name on the plot record, not the one typed
        Assert.Equal(account.Id, (await f.LoadAsync(r.Id)).PortalAccountId);
        Assert.Equal(2, await f.Read(db => db.CustomerFiles.CountAsync(x => x.PortalAccountId == account.Id)));
        await Refused("already approved", () => Approve(s.Id));

        // The customer can look, but works on the request only once it is paid.
        await Refused("payment", () => f.Customer<RequestService>(x => x.UploadByCustomerAsync(r.Documents[0].Id, account.Id, Pdf())));
        await f.PayAsync(await f.NewChallanAsync(r.Id));
        Assert.Equal(account.Id, (await f.LoadAsync(r.Id)).PortalAccountId);
        await f.Customer<RequestService>(x => x.UploadByCustomerAsync(r.Documents[0].Id, account.Id, Pdf()));
    }

    [Fact]
    public async Task Details_that_do_not_match_the_plot_record_never_open_an_account()
    {
        var plot = await f.NewPlotAsync();
        var form = Form(plot, "22222-2222222-2");
        var s = await SignUp(form); // the visitor is not told that anything is wrong
        await Refused("do not match", () => Approve(s.Id));
        await Refused("remark", () => f.Staff<CustomerAccountService>(x => x.RejectAsync(s.Id, " ")));
        await f.Staff<CustomerAccountService>(x => x.RejectAsync(s.Id, "Wrong CNIC."));
        Assert.Contains("Wrong CNIC", (await Enter(form.UserName)).Message);
        await Approve((await SignUp(Form(plot))).Id); // the rejected form gave the user name back
        Assert.NotNull((await Enter(form.UserName)).Account);
    }

    [Fact]
    public async Task An_incomplete_or_duplicate_sign_up_is_refused()
    {
        var plot = await f.NewPlotAsync();
        await Refused("NOC", () => f.Customer<CustomerAccountService>(s => s.SignUpAsync(Form(plot), null, Pdf(), null)));
        await Refused("do not match its file type", () => f.Customer<CustomerAccountService>(s => s.SignUpAsync(Form(plot), null, Pdf(), File("noc.pdf", "<html>"u8.ToArray()))));
        var weak = Form(plot);
        weak.Password = weak.ConfirmPassword = "short1";
        await Refused("password", () => SignUp(weak));
        await SignUp(Form(plot));
        await Refused("taken", () => SignUp(Form(plot)));
    }

    [Fact]
    public async Task Staff_create_an_account_with_a_temporary_password()
    {
        var plot = await f.NewPlotAsync();
        var form = Form(plot);
        var a = await f.As(true, p => p.GetRequiredService<CustomerAccountService>().CreateAsync(plot.Ref, form));
        await Refused("already has an account", () => f.Staff<CustomerAccountService>(s => s.CreateAsync(plot.Ref, form)));
        Assert.True((await Enter(form.UserName)).Account!.MustChangePassword);
        await Refused("current password", () => f.Customer<CustomerAccountService>(s => s.ChangePasswordAsync(a.Id, null, "wrong", "Another-Pass-2", "Another-Pass-2", false)));
        await f.Customer<CustomerAccountService>(s => s.ChangePasswordAsync(a.Id, null, Password, "Another-Pass-2", "Another-Pass-2", false));
        Assert.Null((await Enter(form.UserName)).Account);
        Assert.False((await Enter(form.UserName, "Another-Pass-2")).Account!.MustChangePassword);
        Assert.Equal(a.Id, (await f.NewRequestAsync(plot)).PortalAccountId);
    }

    [Fact]
    public async Task Password_sign_in_locks_and_follows_the_plot_record()
    {
        var plot = await f.NewPlotAsync();
        var form = Form(plot);
        var a = await f.As(true, p => p.GetRequiredService<CustomerAccountService>().CreateAsync(plot.Ref, form));
        for (var i = 0; i < 5; i++) Assert.Null((await Enter(form.UserName, "wrong")).Account);
        Assert.Null((await Enter(form.UserName)).Account);
        f.Time.Shift(TimeSpan.FromMinutes(16));
        Assert.NotNull((await Enter(form.UserName)).Account);
        await f.Staff<PortalAccessService>(s => s.SetBlockedAsync(a.Id, true));
        Assert.Null((await Enter(form.UserName)).Account);
        await f.Staff<PortalAccessService>(s => s.SetBlockedAsync(a.Id, false));
        await f.Sql("UPDATE MEM_PLOT SET CNIC = '99999-9999999-9' WHERE PLOT_ID = @p0", int.Parse(plot.Ref));
        Assert.Null((await Enter(form.UserName)).Account);
    }

    [Fact]
    public async Task A_customer_without_a_password_chooses_one_after_a_code()
    {
        var r = await f.PaidRequestAsync();
        var id = r.PortalAccountId!.Value;
        await Refused("current password", () => f.Customer<CustomerAccountService>(s => s.ChangePasswordAsync(id, "coded", null, Password, Password, false)));
        await f.Customer<CustomerAccountService>(s => s.ChangePasswordAsync(id, "coded", null, Password, Password, true));
        Assert.Equal(id, (await Enter("coded")).Account!.Id);
        Assert.DoesNotContain(await f.Read(db => db.AuditLogs.Where(a => a.Entity == nameof(PortalAccount)).Select(a => a.Changes!).ToListAsync()), c => c.Contains("AQAAAA"));
    }
}
