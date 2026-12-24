using ArchitectPortal.Domain.Abstractions;
using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Entities;
using ArchitectPortal.Domain.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static ArchitectPortal.Tests.PortalFixture;

namespace ArchitectPortal.Tests;

public class InspectionTests(PortalFixture f) : IClassFixture<PortalFixture>
{
    private static UploadedFile Photo() => File("site.png", [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0]);
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(5));
    private static async Task Refused(string part, Func<Task> act) =>
        Assert.Contains(part, (await Assert.ThrowsAnyAsync<DomainRuleException>(act)).Message, StringComparison.OrdinalIgnoreCase);

    private Task<int> StaffIdAsync(string name) => f.Read(db => db.StaffUsers.Where(u => u.UserName == name).Select(u => u.Id).SingleAsync());

    private Task AsUser(int id, Func<InspectionService, Task> work) => f.As(true, async p =>
    {
        p.GetRequiredService<TestUser>().StaffId = id;
        await work(p.GetRequiredService<InspectionService>());
        return 0;
    });

    private async Task<ArchRequest> IssuedAsync()
    {
        var r = await f.PaidRequestAsync();
        foreach (var d in r.Documents)
        {
            await f.Staff<RequestService>(s => s.UploadByStaffAsync(d.Id, Pdf()));
            await f.Staff<RequestService>(s => s.ReviewDocumentAsync(d.Id, true, null));
        }
        await f.Staff<RequestService>(s => s.ChangeStatusAsync(r.Id, RequestStatus.DrawingInProgress, null));
        await f.Staff<RequestService>(s => s.UploadDrawingAsync(r.Id, "Structure", Discipline.Structure, true, Pdf()));
        await f.Staff<RequestService>(s => s.ChangeStatusAsync(r.Id, RequestStatus.Completed, null)); // building starts after the design is finished
        return await f.LoadAsync(r.Id);
    }

    private Task<IReadOnlyList<StageState>> Stages(int requestId) => f.As(true, p => p.GetRequiredService<InspectionService>().StagesAsync(requestId));

    private Task<Inspection> Ask(ArchRequest r, int stage, string? note = null, params UploadedFile[] evidence) =>
        f.As(false, p => p.GetRequiredService<InspectionService>().RequestVisitAsync(r.Id, stage, r.PortalAccountId, Today, VisitSlot.Morning, true, note, evidence));

    private async Task<FindingsForm> FindingsAsync(int id, CheckResult result)
    {
        var i = await f.Read(db => db.Inspections.AsNoTracking().Include(x => x.Checks).SingleAsync(x => x.Id == id));
        return new FindingsForm
        {
            InspectedOn = Today, DrawingId = await f.Read(db => db.Drawings.Where(d => d.RequestId == i.RequestId).MaxAsync(d => d.Id)),
            Checks = i.Checks.Select(c => new CheckForm { Id = c.Id, Result = result }).ToList()
        };
    }

    [Fact]
    public async Task From_request_through_hold_to_release()
    {
        var engineer = await StaffIdAsync("engineer");
        var r = await IssuedAsync();
        var stages = await Stages(r.Id);
        Assert.Equal(8, stages.Count);
        Assert.Null(stages[0].Blocker);
        await Refused("must be released first", () => Ask(r, stages[1].Stage.Id));

        var i = await Ask(r, stages[0].Stage.Id);
        await Refused("already requested", () => Ask(r, stages[0].Stage.Id));
        await Refused("Arrange the visit", () => AsUser(engineer, s => s.SaveFindingsAsync(i.Id, new FindingsForm(), [])));
        await Refused("structural engineer", () => f.Staff<InspectionService>(s => s.ScheduleAsync(i.Id, Today, VisitSlot.Morning, f.StaffId)));
        await f.Staff<InspectionService>(s => s.ScheduleAsync(i.Id, Today, VisitSlot.Afternoon, engineer));
        await Refused("Only the engineer", () => f.Staff<InspectionService>(s => s.SaveFindingsAsync(i.Id, new FindingsForm(), [])));

        var form = await FindingsAsync(i.Id, CheckResult.Deviation);
        await AsUser(engineer, s => s.SaveFindingsAsync(i.Id, form, []));
        await Refused("site photo", () => AsUser(engineer, s => s.DecideAsync(i.Id, InspectionStatus.Hold)));
        (form.Observations, form.ResponsibleParty, form.CorrectionDue) = ("Grid is off by 200 mm", "Contractor", Today.AddDays(3));
        await AsUser(engineer, s => s.SaveFindingsAsync(i.Id, form, [Photo()]));
        await Refused("deviation", () => AsUser(engineer, s => s.DecideAsync(i.Id, InspectionStatus.Released)));
        await AsUser(engineer, s => s.DecideAsync(i.Id, InspectionStatus.Hold));
        await Refused("closed", () => AsUser(engineer, s => s.DecideAsync(i.Id, InspectionStatus.Released)));
        await Refused("must be released first", () => Ask(r, stages[1].Stage.Id));

        await Refused("what was corrected", () => Ask(r, stages[0].Stage.Id));
        var again = await Ask(r, stages[0].Stage.Id, "Grid set out again", Photo());
        Assert.Equal(2, again.VisitNo);
        await f.Staff<InspectionService>(s => s.ScheduleAsync(again.Id, Today, VisitSlot.Morning, engineer));
        await AsUser(engineer, async s => await s.SaveFindingsAsync(again.Id, await FindingsAsync(again.Id, CheckResult.Acceptable), [Photo()]));
        await AsUser(engineer, s => s.DecideAsync(again.Id, InspectionStatus.Released));

        await AsUser(engineer, s => s.SetAsideAsync(r.Id, stages[1].Stage.Id, "Existing foundation"));
        stages = await Stages(r.Id);
        Assert.True(stages[0].Cleared && stages[1].Cleared);
        Assert.Null(stages[2].Blocker);

        var k = await f.As(true, p => p.GetRequiredService<InspectionService>().KpisAsync(Today.AddDays(-1), Today));
        Assert.Equal((1, 0, 1), (k.FirstVisits, k.FirstVisitsReleased, k.Closed));
        Assert.Equal(1, k.ByStage.Single().Repeats);
        Assert.Contains(await f.Read(db => db.Notifications.Where(n => n.PortalAccountId == r.PortalAccountId).ToListAsync()), n => n.Title.Contains("on hold") && n.Link == $"/inspections/{i.Id}");
    }

    [Fact]
    public async Task A_superseded_drawing_cannot_carry_a_release()
    {
        var engineer = await StaffIdAsync("engineer");
        var r = await IssuedAsync();
        var i = await Ask(r, (await Stages(r.Id))[0].Stage.Id);
        await f.Staff<InspectionService>(s => s.ScheduleAsync(i.Id, Today, VisitSlot.Morning, engineer));
        await AsUser(engineer, async s => await s.SaveFindingsAsync(i.Id, await FindingsAsync(i.Id, CheckResult.Acceptable), [Photo()]));
        await f.Sql("INSERT INTO ARCH_DRAWING (REQUEST_ID, TITLE, VERSION, DISCIPLINE, SHARED_WITH_CUSTOMER, FILE_ID) SELECT REQUEST_ID, TITLE, 2, DISCIPLINE, 1, FILE_ID FROM ARCH_DRAWING WHERE REQUEST_ID = @p0", r.Id);
        await Refused("superseded", () => AsUser(engineer, s => s.DecideAsync(i.Id, InspectionStatus.Released)));
    }

    [Fact]
    public async Task Visits_need_an_issued_drawing_and_the_right_customer()
    {
        var unpaid = await f.PaidRequestAsync();
        var stage = (await Stages(unpaid.Id))[0];
        Assert.Contains("issued a drawing", stage.Blocker);
        var r = await IssuedAsync();
        await Assert.ThrowsAsync<NotFoundException>(() => f.Customer<InspectionService>(s => s.RequestVisitAsync(r.Id, stage.Stage.Id, unpaid.PortalAccountId, Today, VisitSlot.Morning, true, null, [])));
        await Refused("ready", () => f.Customer<InspectionService>(s => s.RequestVisitAsync(r.Id, stage.Stage.Id, r.PortalAccountId, Today, VisitSlot.Morning, false, null, [])));
        var i = await Ask(r, stage.Stage.Id);
        await Assert.ThrowsAsync<NotFoundException>(() => f.Customer<InspectionService>(s => s.CancelAsync(i.Id, unpaid.PortalAccountId, "No")));
        await f.Customer<InspectionService>(s => s.CancelAsync(i.Id, r.PortalAccountId, "Rain"));
        Assert.Equal(1, (await Ask(r, stage.Stage.Id)).VisitNo); // a cancelled visit is not a visit
    }

    [Fact]
    public async Task Changing_a_checklist_leaves_requested_visits_alone()
    {
        await f.Staff<InspectionService>(s => s.SaveStageAsync(0, "Extra stage", null, 5, true, "One\nTwo\n"));
        var r = await IssuedAsync();
        var stage = (await Stages(r.Id)).Single(s => s.Stage.Name == "Extra stage").Stage;
        var i = await Ask(r, stage.Id);
        await f.Staff<InspectionService>(s => s.SaveStageAsync(stage.Id, "Extra stage", null, 5, false, "Two\nThree"));
        Assert.Equal(["One", "Two"], await f.Read(db => db.Inspections.Where(x => x.Id == i.Id).SelectMany(x => x.Checks).OrderBy(c => c.Id).Select(c => c.Text).ToListAsync()));
        Assert.Equal(["Two", "Three"], await f.Read(db => db.InspectionStageItems.Where(x => x.StageId == stage.Id).OrderBy(x => x.SortOrder).Select(x => x.Text).ToListAsync()));
    }
}
