using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Entities;
using ArchitectPortal.Domain.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static ArchitectPortal.Tests.PortalFixture;

namespace ArchitectPortal.Tests;

public class WorkflowTests : IClassFixture<PortalFixture>
{
    private readonly PortalFixture _f;

    public WorkflowTests(PortalFixture f)
    {
        _f = f;
    }

    private static async Task Refused(string part, Func<Task> act)
    {
        Assert.Contains(
            part,
            (await Assert.ThrowsAnyAsync<DomainRuleException>(act)).Message,
            StringComparison.OrdinalIgnoreCase
        );
    }

    [Fact]
    public async Task The_whole_process_from_visit_to_drawing()
    {
        var plot = await _f.NewPlotAsync();
        var request = await _f.NewRequestAsync(plot);
        Assert.StartsWith("ADR-", request.RequestNo);
        Assert.All(request.Documents, d => Assert.Equal(DocumentStatus.Required, d.Status));

        await _f.Staff<RequestService>(s => s.UploadByStaffAsync(request.Documents[0].Id, Pdf()));
        var challan = await _f.NewChallanAsync(request.Id);
        Assert.Equal(22500, challan.Amount);
        request = await _f.LoadAsync(request.Id);
        Assert.Equal(RequestStatus.AwaitingPayment, request.Status);
        Assert.Equal(DocumentStatus.Uploaded, request.Documents[0].Status);
        Assert.All(request.Documents.Skip(1), d => Assert.Equal(DocumentStatus.Pending, d.Status));
        Assert.Null(request.PortalAccountId);

        await _f.PayAsync(challan);
        request = await _f.LoadAsync(request.Id);
        Assert.Equal(PaymentStatus.Paid, request.PaymentStatus);
        Assert.Equal(RequestStatus.AwaitingCustomer, request.Status);
        var account = request.PortalAccountId!.Value;

        var code = await _f.As(false, p =>
            p.GetRequiredService<PortalAccessService>()
                .RequestCodeAsync(plot.PlotNo.ToLower(), "A ", plot.Cnic.Replace("-", ""))
        );
        Assert.NotNull(
            await _f.As(false, p =>
                p.GetRequiredService<PortalAccessService>().VerifyCodeAsync(plot.PlotNo, "a", plot.Cnic, code)
            )
        );

        await _f.Staff<RequestService>(s => s.SendByStaffAsync(request.Id, "How many floors?", true, null));
        foreach (var firstDocument in request.Documents.Skip(1))
        {
            await _f.Customer<RequestService>(s => s.UploadByCustomerAsync(firstDocument.Id, account, Pdf()));
        }

        Assert.Equal(RequestStatus.AwaitingCustomer, (await _f.LoadAsync(request.Id)).Status); // the question is still open
        var question = (await _f.LoadAsync(request.Id)).Messages.Single();
        await _f.Customer<RequestService>(s =>
            s.SendByCustomerAsync(request.Id, account, "Two", question.Id, false, Pdf())
        );
        Assert.Equal(RequestStatus.UnderReview, (await _f.LoadAsync(request.Id)).Status);

        await Refused("not accepted yet", () =>
            _f.Staff<RequestService>(s => s.ChangeStatusAsync(request.Id, RequestStatus.DrawingInProgress, null))
        );
        await _f.Staff<RequestService>(s => s.StartVerificationAsync(request.Documents[0].Id));
        await Refused("being checked", () =>
            _f.Customer<RequestService>(s => s.UploadByCustomerAsync(request.Documents[0].Id, account, Pdf()))
        );
        foreach (var d in request.Documents)
        {
            await _f.Staff<RequestService>(s => s.ReviewDocumentAsync(d.Id, true, null));
        }

        await _f.Staff<RequestService>(s =>
            s.ChangeStatusAsync(request.Id, RequestStatus.DrawingInProgress, "Started")
        );
        await _f.Staff<RequestService>(s =>
            s.UploadDrawingAsync(
                request.Id,
                "Plan",
                Discipline.Structure,
                false,
                File("p.dwg", "AC1032 test"u8.ToArray())
            )
        );
        Assert.Equal(RequestStatus.DrawingInProgress, (await _f.LoadAsync(request.Id)).Status);
        await _f.Staff<RequestService>(s =>
            s.UploadDrawingAsync(request.Id, "Plan", Discipline.Structure, true, Pdf())
        );
        await _f.Staff<RequestService>(s => s.ChangeStatusAsync(request.Id, RequestStatus.Completed, null));
        Assert.Equal(
            [1, 2],
            await _f.Read(db =>
                db.Drawings.Where(d => d.RequestId == request.Id)
                    .OrderBy(d => d.Id)
                    .Select(d => d.Version)
                    .ToListAsync()
            )
        );
        await Refused("completed", () =>
            _f.Customer<RequestService>(s => s.SendByCustomerAsync(request.Id, account, "Hi", null, false, null))
        );

        // The same customer comes back: the new request joins the account that exists.
        Assert.Equal(account, (await _f.NewRequestAsync(plot)).PortalAccountId);
    }

    [Fact]
    public async Task Rejecting_needs_a_remark_and_goes_back_to_the_customer()
    {
        var request = await _f.PaidRequestAsync();
        var doc = request.Documents[0].Id;
        await _f.Customer<RequestService>(s => s.UploadByCustomerAsync(doc, request.PortalAccountId!.Value, Pdf()));
        await Refused("remark", () => _f.Staff<RequestService>(s => s.ReviewDocumentAsync(doc, false, " ")));
        await _f.Staff<RequestService>(s => s.ReviewDocumentAsync(doc, false, "Blurred"));
        Assert.Equal(
            ("Blurred", DocumentStatus.Rejected),
            await _f.Read(async db =>
            {
                var firstDocument = await db.RequestDocuments.SingleAsync(x => x.Id == doc);
                return (firstDocument.Remarks!, firstDocument.Status);
            })
        );
        Assert.True(
            await _f.Read(db =>
                db.Notifications.AnyAsync(n => n.PortalAccountId == request.PortalAccountId && n.Body == "Blurred")
            )
        );
        await _f.Customer<RequestService>(s =>
            s.UploadByCustomerAsync(doc, request.PortalAccountId!.Value, Pdf("again.pdf"))
        );
        Assert.Equal(2, await _f.Read(db => db.Files.CountAsync(x => x.RequestDocumentId == doc)));
    }

    [Fact]
    public async Task An_optional_document_does_not_hold_the_request_up()
    {
        var request = await _f.PaidRequestAsync();
        foreach (var firstDocument in request.Documents.Where(d => d.Mandatory))
        {
            await _f.Customer<RequestService>(s =>
                s.UploadByCustomerAsync(firstDocument.Id, request.PortalAccountId!.Value, Pdf())
            );
        }

        request = await _f.LoadAsync(request.Id);
        Assert.Contains(request.Documents, d => d.Status == DocumentStatus.Pending);
        Assert.Equal(RequestStatus.UnderReview, request.Status);
    }

    [Fact]
    public async Task Architect_papers_are_asked_for_only_when_the_design_is_out_of_house()
    {
        const string letter = "Architect letter";
        var request = await _f.NewRequestAsync(await _f.NewPlotAsync());
        Assert.DoesNotContain(request.Documents, d => d.Name == letter);
        await _f.Staff<RequestService>(s =>
            s.SetDesignAsync(
                request.Id,
                new DesignInfo(DesignProcess: DesignProcess.OutOfHouse, ArchitectName: " A. Designer ")
            )
        );
        request = await _f.LoadAsync(request.Id);
        Assert.True(request.Documents.Single(d => d.Name == letter).Mandatory);
        Assert.Equal("A. Designer", request.ArchitectName);
        await _f.Staff<RequestService>(s =>
            s.UploadByStaffAsync(request.Documents.Single(d => d.Name == letter).Id, Pdf())
        );
        await _f.Staff<RequestService>(s => s.SetDesignAsync(request.Id, new DesignInfo()));
        request = await _f.LoadAsync(request.Id);
        Assert.False(request.Documents.Single(d => d.Name == letter).Mandatory);
        Assert.DoesNotContain(request.Documents, d => d.Name == "Architect degree");
        await Refused("Choose the design", () =>
            _f.Staff<RequestService>(s => s.SetDesignAsync(request.Id, new DesignInfo(Urgency: 0)))
        );
        var other = await _f.NewRequestAsync(
            await _f.NewPlotAsync(),
            new DesignInfo(DesignProcess: DesignProcess.OutOfHouse)
        );
        Assert.Contains(other.Documents, d => d.Name == letter);
    }

    [Fact]
    public async Task A_customer_cannot_touch_another_customers_request()
    {
        var mine = await _f.PaidRequestAsync();
        var theirs = await _f.PaidRequestAsync();
        var me = mine.PortalAccountId!.Value;
        await Assert.ThrowsAsync<NotFoundException>(() =>
            _f.Customer<RequestService>(s => s.UploadByCustomerAsync(theirs.Documents[0].Id, me, Pdf()))
        );
        await Assert.ThrowsAsync<NotFoundException>(() =>
            _f.Customer<RequestService>(s => s.SendByCustomerAsync(theirs.Id, me, "x", null, false, null))
        );
        await _f.Staff<RequestService>(s => s.SendByStaffAsync(theirs.Id, "Q", true, null));
        var question = (await _f.LoadAsync(theirs.Id)).Messages.Single().Id;
        await Assert.ThrowsAsync<NotFoundException>(() =>
            _f.Customer<RequestService>(s => s.SendByCustomerAsync(mine.Id, me, "x", question, false, null))
        );
    }

    [Fact]
    public async Task Payment_must_match_the_challan()
    {
        var challan = await _f.NewChallanAsync((await _f.NewRequestAsync(await _f.NewPlotAsync())).Id);
        Task Pay(DateOnly on, decimal amount, string reference) =>
            _f.Staff<ChallanService>(s => s.VerifyPaymentAsync(challan.Id, on, amount, reference));
        await Refused("must equal", () => Pay(challan.IssueDate, challan.Amount - 1, "A"));
        await Refused("future", () => Pay(challan.IssueDate.AddDays(1), challan.Amount, "A"));
        await Refused("before the challan", () => Pay(challan.IssueDate.AddDays(-1), challan.Amount, "A"));
        await Refused("bank reference", () => Pay(challan.IssueDate, challan.Amount, " "));
        await Pay(challan.IssueDate, challan.Amount, "same-ref");
        await Refused("is paid", () => Pay(challan.IssueDate, challan.Amount, "B"));
        var other = await _f.NewChallanAsync((await _f.NewRequestAsync(await _f.NewPlotAsync())).Id);
        await Refused("already recorded", () =>
            _f.Staff<ChallanService>(s => s.VerifyPaymentAsync(other.Id, other.IssueDate, other.Amount, "SAME-REF"))
        );
    }

    [Fact]
    public async Task An_expired_challan_counts_if_the_deposit_was_in_time()
    {
        var request = await _f.NewRequestAsync(await _f.NewPlotAsync());
        var first = await _f.NewChallanAsync(request.Id);
        await Refused("already open", () => _f.NewChallanAsync(request.Id));
        _f.Time.Shift(TimeSpan.FromDays(16));
        await _f.Staff<ChallanService>(s => s.ExpireOverdueAsync());
        Assert.Equal(PaymentStatus.Expired, (await _f.LoadAsync(request.Id)).PaymentStatus);
        var second = await _f.NewChallanAsync(request.Id);
        await Refused("after the due date", () =>
            _f.Staff<ChallanService>(s =>
                s.VerifyPaymentAsync(first.Id, first.DueDate.AddDays(1), first.Amount, "LATE")
            )
        );
        await _f.Staff<ChallanService>(s => s.VerifyPaymentAsync(first.Id, first.DueDate, first.Amount, "INTIME"));
        request = await _f.LoadAsync(request.Id);
        Assert.Equal(PaymentStatus.Paid, request.PaymentStatus);
        Assert.Equal(PaymentStatus.Cancelled, request.Challans.Single(c => c.Id == second.Id).Status);
    }

    [Fact]
    public async Task Two_people_cannot_open_two_requests_for_one_plot()
    {
        var plot = await _f.NewPlotAsync();
        var tries = await Task.WhenAll(
            Enumerable
                .Range(0, 4)
                .Select(async _ =>
                {
                    try
                    {
                        await _f.NewRequestAsync(plot);
                        return true;
                    }
                    catch (DomainRuleException)
                    {
                        return false;
                    }
                })
        );
        Assert.Single(tries, ok => ok);
    }

    [Fact]
    public async Task Cancelling_a_request_closes_its_challan_and_frees_the_plot()
    {
        var plot = await _f.NewPlotAsync();
        var request = await _f.NewRequestAsync(plot);
        await _f.NewChallanAsync(request.Id);
        await Refused("reason", () =>
            _f.Staff<RequestService>(s => s.ChangeStatusAsync(request.Id, RequestStatus.Cancelled, null))
        );
        await _f.Staff<RequestService>(s => s.ChangeStatusAsync(request.Id, RequestStatus.Cancelled, "Withdrawn"));
        Assert.Equal(PaymentStatus.Cancelled, (await _f.LoadAsync(request.Id)).Challans.Single().Status);
        await _f.NewRequestAsync(plot);
    }

    [Theory]
    [InlineData("virus.exe", "%PDF-")]
    [InlineData("page.html", "<html>")]
    [InlineData("fake.pdf", "MZ this is a program")]
    [InlineData("empty.pdf", "")]
    public async Task Wrong_files_are_refused(string name, string content)
    {
        var request = await _f.NewRequestAsync(await _f.NewPlotAsync());
        await Assert.ThrowsAsync<DomainRuleException>(() =>
            _f.Staff<RequestService>(s =>
                s.UploadByStaffAsync(request.Documents[0].Id, File(name, System.Text.Encoding.ASCII.GetBytes(content)))
            )
        );
    }

    [Fact]
    public async Task Fee_plans_do_not_overlap_and_the_projects_own_plan_wins()
    {
        var day = new DateOnly(2026, 1, 1);
        FeePlan New(string? project, decimal rate) =>
            new()
            {
                PlotSize = "7 Marla",
                ProjectId = project,
                RatePerSqft = rate,
                EffectiveFrom = day,
            };
        await _f.Staff<FeeService>(s => s.SaveAsync(New(null, 10)));
        await _f.Staff<FeeService>(s => s.SaveAsync(New("P1", 12)));
        await Refused("already covers", () => _f.Staff<FeeService>(s => s.SaveAsync(New("P1", 13))));
        await _f.Staff<FeeService>(async s =>
        {
            Assert.Equal(12, (await s.FindPlanAsync("P1", "7 marla", day))!.RatePerSqft);
            Assert.Equal(10, (await s.FindPlanAsync("P2", "7 Marla", day))!.RatePerSqft);
            Assert.Null(await s.FindPlanAsync("P1", "7 Marla", day.AddDays(-1)));
        });
    }

    [Fact]
    public async Task Audit_trail_records_who_changed_what_without_secrets()
    {
        var request = await _f.PaidRequestAsync();
        var logs = await _f.Read(db =>
            db.AuditLogs.Where(a => a.Entity == nameof(ArchRequest) && a.EntityId == request.Id.ToString())
                .ToListAsync()
        );
        Assert.Contains(logs, a => a is { Action: "Added", Actor: "Test Staff" });
        Assert.Contains(logs, a => a.Action == "Modified" && a.Changes!.Contains("\"to\":\"Paid\""));
        var users = await _f.Read(db =>
            db.AuditLogs.Where(a => a.Entity == nameof(StaffUser)).Select(a => a.Changes!).ToListAsync()
        );
        Assert.All(users, c => Assert.Contains("\"PasswordHash\":\"(hidden)\"", c));
    }
}
