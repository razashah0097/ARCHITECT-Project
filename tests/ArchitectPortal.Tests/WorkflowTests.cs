using ArchitectPortal.Domain.Abstractions;
using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Entities;
using ArchitectPortal.Domain.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static ArchitectPortal.Tests.PortalFixture;

namespace ArchitectPortal.Tests;

public class WorkflowTests(PortalFixture f) : IClassFixture<PortalFixture>
{
    private static async Task Refused(string part, Func<Task> act) =>
        Assert.Contains(part, (await Assert.ThrowsAnyAsync<DomainRuleException>(act)).Message, StringComparison.OrdinalIgnoreCase);

    [Fact]
    public async Task The_whole_process_from_visit_to_drawing()
    {
        var plot = await f.NewPlotAsync();
        var r = await f.NewRequestAsync(plot);
        Assert.StartsWith("ADR-", r.RequestNo);
        Assert.All(r.Documents, d => Assert.Equal(DocumentStatus.Required, d.Status));

        await f.Staff<RequestService>(s => s.UploadByStaffAsync(r.Documents[0].Id, Pdf()));
        var challan = await f.NewChallanAsync(r.Id);
        Assert.Equal(22500, challan.Amount);
        r = await f.LoadAsync(r.Id);
        Assert.Equal(RequestStatus.AwaitingPayment, r.Status);
        Assert.Equal(DocumentStatus.Uploaded, r.Documents[0].Status);
        Assert.All(r.Documents.Skip(1), d => Assert.Equal(DocumentStatus.Pending, d.Status));
        Assert.Null(r.PortalAccountId);

        await f.PayAsync(challan);
        r = await f.LoadAsync(r.Id);
        Assert.Equal(PaymentStatus.Paid, r.PaymentStatus);
        Assert.Equal(RequestStatus.AwaitingCustomer, r.Status);
        var account = r.PortalAccountId!.Value;

        var code = await f.As(false, p => p.GetRequiredService<PortalAccessService>().RequestCodeAsync(plot.PlotNo.ToLower(), "A ", plot.Cnic.Replace("-", "")));
        Assert.NotNull(await f.As(false, p => p.GetRequiredService<PortalAccessService>().VerifyCodeAsync(plot.PlotNo, "a", plot.Cnic, code)));

        await f.Staff<RequestService>(s => s.SendByStaffAsync(r.Id, "How many floors?", true, null));
        foreach (var d in r.Documents.Skip(1)) await f.Customer<RequestService>(s => s.UploadByCustomerAsync(d.Id, account, Pdf()));
        Assert.Equal(RequestStatus.AwaitingCustomer, (await f.LoadAsync(r.Id)).Status); // the question is still open
        var question = (await f.LoadAsync(r.Id)).Messages.Single();
        await f.Customer<RequestService>(s => s.SendByCustomerAsync(r.Id, account, "Two", question.Id, false, Pdf()));
        Assert.Equal(RequestStatus.UnderReview, (await f.LoadAsync(r.Id)).Status);

        await Refused("not accepted yet", () => f.Staff<RequestService>(s => s.ChangeStatusAsync(r.Id, RequestStatus.DrawingInProgress, null)));
        await f.Staff<RequestService>(s => s.StartVerificationAsync(r.Documents[0].Id));
        await Refused("being checked", () => f.Customer<RequestService>(s => s.UploadByCustomerAsync(r.Documents[0].Id, account, Pdf())));
        foreach (var d in r.Documents) await f.Staff<RequestService>(s => s.ReviewDocumentAsync(d.Id, true, null));

        await f.Staff<RequestService>(s => s.ChangeStatusAsync(r.Id, RequestStatus.DrawingInProgress, "Started"));
        await f.Staff<RequestService>(s => s.UploadDrawingAsync(r.Id, "Plan", Discipline.Structure, false, File("p.dwg", "AC1032 test"u8.ToArray())));
        Assert.Equal(RequestStatus.DrawingInProgress, (await f.LoadAsync(r.Id)).Status);
        await f.Staff<RequestService>(s => s.UploadDrawingAsync(r.Id, "Plan", Discipline.Structure, true, Pdf()));
        await f.Staff<RequestService>(s => s.ChangeStatusAsync(r.Id, RequestStatus.Completed, null));
        Assert.Equal([1, 2], await f.Read(db => db.Drawings.Where(d => d.RequestId == r.Id).OrderBy(d => d.Id).Select(d => d.Version).ToListAsync()));
        await Refused("completed", () => f.Customer<RequestService>(s => s.SendByCustomerAsync(r.Id, account, "Hi", null, false, null)));

        // The same customer comes back: the new request joins the account that exists.
        Assert.Equal(account, (await f.NewRequestAsync(plot)).PortalAccountId);
    }

    [Fact]
    public async Task Rejecting_needs_a_remark_and_goes_back_to_the_customer()
    {
        var r = await f.PaidRequestAsync();
        var doc = r.Documents[0].Id;
        await f.Customer<RequestService>(s => s.UploadByCustomerAsync(doc, r.PortalAccountId!.Value, Pdf()));
        await Refused("remark", () => f.Staff<RequestService>(s => s.ReviewDocumentAsync(doc, false, " ")));
        await f.Staff<RequestService>(s => s.ReviewDocumentAsync(doc, false, "Blurred"));
        Assert.Equal(("Blurred", DocumentStatus.Rejected), await f.Read(async db => { var d = await db.RequestDocuments.SingleAsync(x => x.Id == doc); return (d.Remarks!, d.Status); }));
        Assert.True(await f.Read(db => db.Notifications.AnyAsync(n => n.PortalAccountId == r.PortalAccountId && n.Body == "Blurred")));
        await f.Customer<RequestService>(s => s.UploadByCustomerAsync(doc, r.PortalAccountId!.Value, Pdf("again.pdf")));
        Assert.Equal(2, await f.Read(db => db.Files.CountAsync(x => x.RequestDocumentId == doc)));
    }

    [Fact]
    public async Task An_optional_document_does_not_hold_the_request_up()
    {
        var r = await f.PaidRequestAsync();
        foreach (var d in r.Documents.Where(d => d.Mandatory)) await f.Customer<RequestService>(s => s.UploadByCustomerAsync(d.Id, r.PortalAccountId!.Value, Pdf()));
        r = await f.LoadAsync(r.Id);
        Assert.Contains(r.Documents, d => d.Status == DocumentStatus.Pending);
        Assert.Equal(RequestStatus.UnderReview, r.Status);
    }

    [Fact]
    public async Task Architect_papers_are_asked_for_only_when_the_design_is_out_of_house()
    {
        const string letter = "Architect letter";
        var r = await f.NewRequestAsync(await f.NewPlotAsync());
        Assert.DoesNotContain(r.Documents, d => d.Name == letter);
        await f.Staff<RequestService>(s => s.SetDesignAsync(r.Id, new DesignInfo(DesignProcess: DesignProcess.OutOfHouse, ArchitectName: " A. Designer ")));
        r = await f.LoadAsync(r.Id);
        Assert.True(r.Documents.Single(d => d.Name == letter).Mandatory);
        Assert.Equal("A. Designer", r.ArchitectName);
        await f.Staff<RequestService>(s => s.UploadByStaffAsync(r.Documents.Single(d => d.Name == letter).Id, Pdf()));
        await f.Staff<RequestService>(s => s.SetDesignAsync(r.Id, new DesignInfo()));
        r = await f.LoadAsync(r.Id);
        Assert.False(r.Documents.Single(d => d.Name == letter).Mandatory);
        Assert.DoesNotContain(r.Documents, d => d.Name == "Architect degree");
        await Refused("Choose the design", () => f.Staff<RequestService>(s => s.SetDesignAsync(r.Id, new DesignInfo(Urgency: 0))));
        var other = await f.NewRequestAsync(await f.NewPlotAsync(), new DesignInfo(DesignProcess: DesignProcess.OutOfHouse));
        Assert.Contains(other.Documents, d => d.Name == letter);
    }

    [Fact]
    public async Task A_customer_cannot_touch_another_customers_request()
    {
        var mine = await f.PaidRequestAsync();
        var theirs = await f.PaidRequestAsync();
        var me = mine.PortalAccountId!.Value;
        await Assert.ThrowsAsync<NotFoundException>(() => f.Customer<RequestService>(s => s.UploadByCustomerAsync(theirs.Documents[0].Id, me, Pdf())));
        await Assert.ThrowsAsync<NotFoundException>(() => f.Customer<RequestService>(s => s.SendByCustomerAsync(theirs.Id, me, "x", null, false, null)));
        await f.Staff<RequestService>(s => s.SendByStaffAsync(theirs.Id, "Q", true, null));
        var question = (await f.LoadAsync(theirs.Id)).Messages.Single().Id;
        await Assert.ThrowsAsync<NotFoundException>(() => f.Customer<RequestService>(s => s.SendByCustomerAsync(mine.Id, me, "x", question, false, null)));
    }

    [Fact]
    public async Task Payment_must_match_the_challan()
    {
        var c = await f.NewChallanAsync((await f.NewRequestAsync(await f.NewPlotAsync())).Id);
        Task Pay(DateOnly on, decimal amount, string reference) => f.Staff<ChallanService>(s => s.VerifyPaymentAsync(c.Id, on, amount, reference));
        await Refused("must equal", () => Pay(c.IssueDate, c.Amount - 1, "A"));
        await Refused("future", () => Pay(c.IssueDate.AddDays(1), c.Amount, "A"));
        await Refused("before the challan", () => Pay(c.IssueDate.AddDays(-1), c.Amount, "A"));
        await Refused("bank reference", () => Pay(c.IssueDate, c.Amount, " "));
        await Pay(c.IssueDate, c.Amount, "same-ref");
        await Refused("is paid", () => Pay(c.IssueDate, c.Amount, "B"));
        var other = await f.NewChallanAsync((await f.NewRequestAsync(await f.NewPlotAsync())).Id);
        await Refused("already recorded", () => f.Staff<ChallanService>(s => s.VerifyPaymentAsync(other.Id, other.IssueDate, other.Amount, "SAME-REF")));
    }

    [Fact]
    public async Task An_expired_challan_counts_if_the_deposit_was_in_time()
    {
        var r = await f.NewRequestAsync(await f.NewPlotAsync());
        var first = await f.NewChallanAsync(r.Id);
        await Refused("already open", () => f.NewChallanAsync(r.Id));
        f.Time.Shift(TimeSpan.FromDays(16));
        await f.Staff<ChallanService>(s => s.ExpireOverdueAsync());
        Assert.Equal(PaymentStatus.Expired, (await f.LoadAsync(r.Id)).PaymentStatus);
        var second = await f.NewChallanAsync(r.Id);
        await Refused("after the due date", () => f.Staff<ChallanService>(s => s.VerifyPaymentAsync(first.Id, first.DueDate.AddDays(1), first.Amount, "LATE")));
        await f.Staff<ChallanService>(s => s.VerifyPaymentAsync(first.Id, first.DueDate, first.Amount, "INTIME"));
        r = await f.LoadAsync(r.Id);
        Assert.Equal(PaymentStatus.Paid, r.PaymentStatus);
        Assert.Equal(PaymentStatus.Cancelled, r.Challans.Single(c => c.Id == second.Id).Status);
    }

    [Fact]
    public async Task Two_people_cannot_open_two_requests_for_one_plot()
    {
        var plot = await f.NewPlotAsync();
        var tries = await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ =>
        {
            try { await f.NewRequestAsync(plot); return true; }
            catch (DomainRuleException) { return false; }
        }));
        Assert.Single(tries, ok => ok);
    }

    [Fact]
    public async Task Cancelling_a_request_closes_its_challan_and_frees_the_plot()
    {
        var plot = await f.NewPlotAsync();
        var r = await f.NewRequestAsync(plot);
        await f.NewChallanAsync(r.Id);
        await Refused("reason", () => f.Staff<RequestService>(s => s.ChangeStatusAsync(r.Id, RequestStatus.Cancelled, null)));
        await f.Staff<RequestService>(s => s.ChangeStatusAsync(r.Id, RequestStatus.Cancelled, "Withdrawn"));
        Assert.Equal(PaymentStatus.Cancelled, (await f.LoadAsync(r.Id)).Challans.Single().Status);
        await f.NewRequestAsync(plot);
    }

    [Theory]
    [InlineData("virus.exe", "%PDF-")]
    [InlineData("page.html", "<html>")]
    [InlineData("fake.pdf", "MZ this is a program")]
    [InlineData("empty.pdf", "")]
    public async Task Wrong_files_are_refused(string name, string content)
    {
        var r = await f.NewRequestAsync(await f.NewPlotAsync());
        await Assert.ThrowsAsync<DomainRuleException>(() => f.Staff<RequestService>(s =>
            s.UploadByStaffAsync(r.Documents[0].Id, File(name, System.Text.Encoding.ASCII.GetBytes(content)))));
    }

    [Fact]
    public async Task Fee_plans_do_not_overlap_and_the_projects_own_plan_wins()
    {
        var day = new DateOnly(2026, 1, 1);
        FeePlan New(string? project, decimal rate) => new() { PlotSize = "7 Marla", ProjectId = project, RatePerSqft = rate, EffectiveFrom = day };
        await f.Staff<FeeService>(s => s.SaveAsync(New(null, 10)));
        await f.Staff<FeeService>(s => s.SaveAsync(New("P1", 12)));
        await Refused("already covers", () => f.Staff<FeeService>(s => s.SaveAsync(New("P1", 13))));
        await f.Staff<FeeService>(async s =>
        {
            Assert.Equal(12, (await s.FindPlanAsync("P1", "7 marla", day))!.RatePerSqft);
            Assert.Equal(10, (await s.FindPlanAsync("P2", "7 Marla", day))!.RatePerSqft);
            Assert.Null(await s.FindPlanAsync("P1", "7 Marla", day.AddDays(-1)));
        });
    }

    [Fact]
    public async Task Audit_trail_records_who_changed_what_without_secrets()
    {
        var r = await f.PaidRequestAsync();
        var logs = await f.Read(db => db.AuditLogs.Where(a => a.Entity == nameof(ArchRequest) && a.EntityId == r.Id.ToString()).ToListAsync());
        Assert.Contains(logs, a => a is { Action: "Added", Actor: "Test Staff" });
        Assert.Contains(logs, a => a.Action == "Modified" && a.Changes!.Contains("\"to\":\"Paid\""));
        var users = await f.Read(db => db.AuditLogs.Where(a => a.Entity == nameof(StaffUser)).Select(a => a.Changes!).ToListAsync());
        Assert.All(users, c => Assert.Contains("\"PasswordHash\":\"(hidden)\"", c));
    }
}
