using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Entities;
using ArchitectPortal.Domain.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace ArchitectPortal.Data;

public class DatabaseSetup
{
    public const string DemoPassword = "Demo-Pass-2026";

    /// <summary>The eight stages of the quality SOP proposal, as a starting point for the structural engineer to edit.</summary>
    private static readonly (string Name, string Scope, string[] Checks)[] Stages =
    [
        (
            "Pre-start and setting out",
            "Plot identity, approved structural drawings, grid and levels where applicable.",
            [
                "Plot identity matches the record",
                "Approved structural drawings are at the site",
                "Grid lines are set out as drawn",
                "Levels are set out as drawn",
            ]
        ),
        (
            "Excavation and founding level",
            "Excavation dimensions, levels and founding condition as required by design.",
            ["Excavation dimensions", "Founding level", "Founding condition as the design requires"]
        ),
        (
            "Foundation reinforcement",
            "Rebar size and spacing, cover, formwork, starter bars and embedded items before pour.",
            ["Rebar size and spacing", "Concrete cover", "Formwork", "Starter bars", "Embedded items"]
        ),
        (
            "Foundation concrete and backfill",
            "Required concrete records and curing. Backfill only after the required checks.",
            ["Concrete records", "Curing", "Checks complete before backfill"]
        ),
        (
            "Plinth and ground beam",
            "Reinforcement, dimensions, levels, services coordination and formwork.",
            ["Reinforcement", "Dimensions", "Levels", "Services coordination", "Formwork"]
        ),
        (
            "Columns and vertical members",
            "Bars, ties, cover, alignment and dimensions before concrete placement.",
            ["Bars", "Ties", "Concrete cover", "Alignment", "Dimensions"]
        ),
        (
            "Beam and slab reinforcement",
            "Formwork, reinforcement, openings, sleeves and MEP coordination before pour.",
            ["Formwork", "Reinforcement", "Openings", "Sleeves", "MEP coordination"]
        ),
        (
            "Roof slab and closeout",
            "Relevant final structural-stage checks, outstanding findings and records.",
            ["Final structural checks", "Earlier findings are closed", "Records are complete"]
        ),
    ];

    private readonly PortalDbContext _db;
    private readonly StaffService _staff;
    private readonly PortalClock _clock;

    public DatabaseSetup(PortalDbContext db, StaffService staff, PortalClock clock)
    {
        _db = db;
        _staff = staff;
        _clock = clock;
    }

    public Task MigrateAsync() => _db.Database.MigrateAsync();

    /// <summary>First run only: a starting document list and the first administrator.</summary>
    public async Task SeedAsync(IConfiguration config)
    {
        if (!await _db.DocumentTypes.AnyAsync())
        {
            string[] names = ["CNIC copy", "Allotment letter", "Possession letter", "Site plan"];
            _db.DocumentTypes.AddRange(names.Select((n, i) => new DocumentType { Name = n, SortOrder = (i + 1) * 10 }));
            _db.DocumentTypes.Add(
                new DocumentType
                {
                    Name = "Previous approved drawing",
                    Mandatory = false,
                    SortOrder = 50,
                }
            );
            string[] architect = ["Architect letter", "Architect PCATP registration", "Architect degree"];
            _db.DocumentTypes.AddRange(
                architect.Select(
                    (n, i) =>
                        new DocumentType
                        {
                            Name = n,
                            SortOrder = (i + 6) * 10,
                            OutOfHouseOnly = true,
                        }
                )
            );
            await _db.SaveChangesAsync();
        }

        if (!await _db.InspectionStages.AnyAsync())
        {
            _db.InspectionStages.AddRange(
                Stages.Select(
                    (s, n) =>
                        new InspectionStage
                        {
                            Name = s.Name,
                            Scope = s.Scope,
                            SortOrder = (n + 1) * 10,
                            Items = s
                                .Checks.Select((c, k) => new InspectionStageItem { Text = c, SortOrder = (k + 1) * 10 })
                                .ToList(),
                        }
                )
            );
            await _db.SaveChangesAsync();
        }

        var password = config["Seed:AdminPassword"];
        if (!string.IsNullOrEmpty(password) && !await _db.StaffUsers.AnyAsync())
        {
            await _staff.CreateAsync(
                config["Seed:AdminUserName"] ?? "admin",
                "System Administrator",
                StaffRole.SystemAdministrator,
                password
            );
        }
    }

    /// <summary>Development only: sample plots, a fee plan and one user for each role.</summary>
    public async Task SeedDemoAsync()
    {
        using var reader = new StreamReader(
            typeof(DatabaseSetup).Assembly.GetManifestResourceStream("sample-plot-source.sql")!
        );
        foreach (
            var batch in (await reader.ReadToEndAsync()).Split(
                "\nGO",
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
            )
        )
        {
            await _db.Database.ExecuteSqlRawAsync(batch);
        }

        if (!await _db.FeePlans.AnyAsync())
        {
            var from = new DateOnly(_clock.Today.Year, 1, 1);
            _db.FeePlans.AddRange(
                new FeePlan
                {
                    PlotSize = "5 Marla",
                    RatePerSqft = 20,
                    MinAmount = 15000,
                    EffectiveFrom = from,
                },
                new FeePlan
                {
                    PlotSize = "10 Marla",
                    RatePerSqft = 22,
                    MinAmount = 30000,
                    EffectiveFrom = from,
                },
                new FeePlan
                {
                    PlotSize = "1 Kanal",
                    RatePerSqft = 25,
                    MinAmount = 60000,
                    EffectiveFrom = from,
                    ChargeBasis = ChargeBasis.CoveredArea,
                }
            );
            await _db.SaveChangesAsync();
        }

        (string, string, StaffRole)[] users =
        [
            ("admin", "Demo Administrator", StaffRole.SystemAdministrator),
            ("architect", "Demo Architect", StaffRole.ArchitectDepartment),
            ("verifier", "Demo Verification Officer", StaffRole.DocumentVerificationOfficer),
            ("accounts", "Demo Accounts Officer", StaffRole.AccountsDepartment),
            ("head", "Demo Department Head", StaffRole.DepartmentHead),
            ("engineer", "Demo Structural Engineer", StaffRole.StructuralEngineer),
        ];
        foreach (var (name, full, role) in users)
        {
            if (!await _db.StaffUsers.AnyAsync(u => u.UserName == name))
            {
                await _staff.CreateAsync(name, full, role, DemoPassword, mustChange: false);
            }
        }
    }
}
