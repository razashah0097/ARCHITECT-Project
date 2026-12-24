using ArchitectPortal.Domain.Abstractions;
using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Entities;
using ArchitectPortal.Domain.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static ArchitectPortal.Tests.PortalFixture;

namespace ArchitectPortal.Tests;

public class InspectionTests : IClassFixture<PortalFixture>
{
    private readonly PortalFixture _f;

    public InspectionTests(PortalFixture f)
    {
        _f = f;
    }

    private static UploadedFile Photo() => File("site.png", [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0]);

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(5));

    private static async Task Refused(string part, Func<Task> act)
    {
        Assert.Contains(
            part,
            (await Assert.ThrowsAnyAsync<DomainRuleException>(act)).Message,
            StringComparison.OrdinalIgnoreCase
        );
    }

    private Task<int> StaffIdAsync(string name)
    {
        return _f.Read(db => db.StaffUsers.Where(u => u.UserName == name).Select(u => u.Id).SingleAsync());
    }

    private Task AsUser(int id, Func<InspectionService, Task> work)
    {
        return _f.As(true, async p =>
        {
            p.GetRequiredService<TestUser>().StaffId = id;
            await work(p.GetRequiredService<InspectionService>());
            return 0;
        });
    }

    private async Task<ArchRequest> IssuedAsync()
    {
        var request = await _f.PaidRequestAsync();
        foreach (var document in request.Documents)
        {
            await _f.Staff<RequestService>(s => s.UploadByStaffAsync(document.Id, Pdf()));
            await _f.Staff<RequestService>(s => s.ReviewDocumentAsync(document.Id, true, null));
        }

        await _f.Staff<RequestService>(s => s.ChangeStatusAsync(request.Id, RequestStatus.DrawingInProgress, null));
        await _f.Staff<RequestService>(s =>
            s.UploadDrawingAsync(request.Id, "Structure", Discipline.Structure, true, Pdf())
        );
        await _f.Staff<RequestService>(s => s.ChangeStatusAsync(request.Id, RequestStatus.Completed, null)); // building starts after the design is finished
        return await _f.LoadAsync(request.Id);
    }

    private Task<IReadOnlyList<StageState>> Stages(int requestId)
    {
        return _f.As(true, p => p.GetRequiredService<InspectionService>().StagesAsync(requestId));
    }

    private Task<Inspection> Ask(ArchRequest request, int stage, string? note = null, params UploadedFile[] evidence)
    {
        return _f.As(false, p =>
            p.GetRequiredService<InspectionService>()
                .RequestVisitAsync(
                    request.Id,
                    stage,
                    request.PortalAccountId,
                    Today,
                    VisitSlot.Morning,
                    true,
                    note,
                    evidence
                )
        );
    }

    private async Task<FindingsForm> FindingsAsync(int id, CheckResult result)
    {
        var inspection = await _f.Read(db =>
            db.Inspections.AsNoTracking().Include(x => x.Checks).SingleAsync(x => x.Id == id)
        );
        return new FindingsForm
        {
            InspectedOn = Today,
            DrawingId = await _f.Read(db =>
                db.Drawings.Where(d => d.RequestId == inspection.RequestId).MaxAsync(d => d.Id)
            ),
            Checks = inspection.Checks.Select(c => new CheckForm { Id = c.Id, Result = result }).ToList(),
        };
    }

    [Fact]
    public async Task From_request_through_hold_to_release()
    {
        var engineer = await StaffIdAsync("engineer");
        var request = await IssuedAsync();
        var stages = await Stages(request.Id);
        Assert.Equal(8, stages.Count);
        Assert.Null(stages[0].Blocker);
        await Refused("must be released first", () => Ask(request, stages[1].Stage.Id));

        var inspection = await Ask(request, stages[0].Stage.Id);
        await Refused("already requested", () => Ask(request, stages[0].Stage.Id));
        await Refused("Arrange the visit", () =>
            AsUser(engineer, s => s.SaveFindingsAsync(inspection.Id, new FindingsForm(), []))
        );
        await Refused("structural engineer", () =>
            _f.Staff<InspectionService>(s => s.ScheduleAsync(inspection.Id, Today, VisitSlot.Morning, _f.StaffId))
        );
        await _f.Staff<InspectionService>(s => s.ScheduleAsync(inspection.Id, Today, VisitSlot.Afternoon, engineer));
        await Refused("Only the engineer", () =>
            _f.Staff<InspectionService>(s => s.SaveFindingsAsync(inspection.Id, new FindingsForm(), []))
        );

        var form = await FindingsAsync(inspection.Id, CheckResult.Deviation);
        await AsUser(engineer, s => s.SaveFindingsAsync(inspection.Id, form, []));
        await Refused("site photo", () => AsUser(engineer, s => s.DecideAsync(inspection.Id, InspectionStatus.Hold)));
        form.Observations = "Grid is off by 200 mm";
        form.ResponsibleParty = "Contractor";
        form.CorrectionDue = Today.AddDays(3);
        await AsUser(engineer, s => s.SaveFindingsAsync(inspection.Id, form, [Photo()]));
        await Refused("deviation", () =>
            AsUser(engineer, s => s.DecideAsync(inspection.Id, InspectionStatus.Released))
        );
        await AsUser(engineer, s => s.DecideAsync(inspection.Id, InspectionStatus.Hold));
        await Refused("closed", () => AsUser(engineer, s => s.DecideAsync(inspection.Id, InspectionStatus.Released)));
        await Refused("must be released first", () => Ask(request, stages[1].Stage.Id));

        await Refused("what was corrected", () => Ask(request, stages[0].Stage.Id));
        var again = await Ask(request, stages[0].Stage.Id, "Grid set out again", Photo());
        Assert.Equal(2, again.VisitNo);
        await _f.Staff<InspectionService>(s => s.ScheduleAsync(again.Id, Today, VisitSlot.Morning, engineer));
        await AsUser(engineer, async s =>
            await s.SaveFindingsAsync(again.Id, await FindingsAsync(again.Id, CheckResult.Acceptable), [Photo()])
        );
        await AsUser(engineer, s => s.DecideAsync(again.Id, InspectionStatus.Released));

        await AsUser(engineer, s => s.SetAsideAsync(request.Id, stages[1].Stage.Id, "Existing foundation"));
        stages = await Stages(request.Id);
        Assert.True(stages[0].Cleared && stages[1].Cleared);
        Assert.Null(stages[2].Blocker);

        var k = await _f.As(true, p => p.GetRequiredService<InspectionService>().KpisAsync(Today.AddDays(-1), Today));
        Assert.Equal((1, 0, 1), (k.FirstVisits, k.FirstVisitsReleased, k.Closed));
        Assert.Equal(1, k.ByStage.Single().Repeats);
        Assert.Contains(
            await _f.Read(db =>
                db.Notifications.Where(n => n.PortalAccountId == request.PortalAccountId).ToListAsync()
            ),
            n => n.Title.Contains("on hold") && n.Link == $"/inspections/{inspection.Id}"
        );
    }

    [Fact]
    public async Task A_superseded_drawing_cannot_carry_a_release()
    {
        var engineer = await StaffIdAsync("engineer");
        var request = await IssuedAsync();
        var inspection = await Ask(request, (await Stages(request.Id))[0].Stage.Id);
        await _f.Staff<InspectionService>(s => s.ScheduleAsync(inspection.Id, Today, VisitSlot.Morning, engineer));
        await AsUser(engineer, async s =>
            await s.SaveFindingsAsync(
                inspection.Id,
                await FindingsAsync(inspection.Id, CheckResult.Acceptable),
                [Photo()]
            )
        );
        await _f.Sql(
            "INSERT INTO ARCH_DRAWING (REQUEST_ID, TITLE, VERSION, DISCIPLINE, SHARED_WITH_CUSTOMER, FILE_ID) SELECT REQUEST_ID, TITLE, 2, DISCIPLINE, 1, FILE_ID FROM ARCH_DRAWING WHERE REQUEST_ID = @p0",
            request.Id
        );
        await Refused("superseded", () =>
            AsUser(engineer, s => s.DecideAsync(inspection.Id, InspectionStatus.Released))
        );
    }

    [Fact]
    public async Task Visits_need_an_issued_drawing_and_the_right_customer()
    {
        var unpaid = await _f.PaidRequestAsync();
        var stage = (await Stages(unpaid.Id))[0];
        Assert.Contains("issued a drawing", stage.Blocker);
        var request = await IssuedAsync();
        await Assert.ThrowsAsync<NotFoundException>(() =>
            _f.Customer<InspectionService>(s =>
                s.RequestVisitAsync(
                    request.Id,
                    stage.Stage.Id,
                    unpaid.PortalAccountId,
                    Today,
                    VisitSlot.Morning,
                    true,
                    null,
                    []
                )
            )
        );
        await Refused("ready", () =>
            _f.Customer<InspectionService>(s =>
                s.RequestVisitAsync(
                    request.Id,
                    stage.Stage.Id,
                    request.PortalAccountId,
                    Today,
                    VisitSlot.Morning,
                    false,
                    null,
                    []
                )
            )
        );
        var inspection = await Ask(request, stage.Stage.Id);
        await Assert.ThrowsAsync<NotFoundException>(() =>
            _f.Customer<InspectionService>(s => s.CancelAsync(inspection.Id, unpaid.PortalAccountId, "No"))
        );
        await _f.Customer<InspectionService>(s => s.CancelAsync(inspection.Id, request.PortalAccountId, "Rain"));
        Assert.Equal(1, (await Ask(request, stage.Stage.Id)).VisitNo); // a cancelled visit is not a visit
    }

    [Fact]
    public async Task Changing_a_checklist_leaves_requested_visits_alone()
    {
        await _f.Staff<InspectionService>(s => s.SaveStageAsync(0, "Extra stage", null, 5, true, "One\nTwo\n"));
        var request = await IssuedAsync();
        var stage = (await Stages(request.Id)).Single(s => s.Stage.Name == "Extra stage").Stage;
        var inspection = await Ask(request, stage.Id);
        await _f.Staff<InspectionService>(s => s.SaveStageAsync(stage.Id, "Extra stage", null, 5, false, "Two\nThree"));
        Assert.Equal(
            ["One", "Two"],
            await _f.Read(db =>
                db.Inspections.Where(x => x.Id == inspection.Id)
                    .SelectMany(x => x.Checks)
                    .OrderBy(c => c.Id)
                    .Select(c => c.Text)
                    .ToListAsync()
            )
        );
        Assert.Equal(
            ["Two", "Three"],
            await _f.Read(db =>
                db.InspectionStageItems.Where(x => x.StageId == stage.Id)
                    .OrderBy(x => x.SortOrder)
                    .Select(x => x.Text)
                    .ToListAsync()
            )
        );
    }
}
