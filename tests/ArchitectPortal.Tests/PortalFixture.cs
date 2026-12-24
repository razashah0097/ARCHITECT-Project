using ArchitectPortal.Data;
using ArchitectPortal.Domain;
using ArchitectPortal.Domain.Abstractions;
using ArchitectPortal.Domain.Entities;
using ArchitectPortal.Domain.Services;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ArchitectPortal.Tests;

/// <summary>
/// A throwaway database on a real SQL Server. Set ARCHPORTAL_TEST_SQL to choose the server; on Windows the
/// default is LocalDB.
/// </summary>
public class PortalFixture : IAsyncLifetime
{
    private readonly string _database = "ArchPortalTest_" + Guid.NewGuid().ToString("N");
    private readonly string _files = Path.Combine(Path.GetTempPath(), "archportal-" + Guid.NewGuid().ToString("N"));
    private ServiceProvider _services = null!;
    private int _plot = 1000;

    public TestClock Time { get; } = new();
    public TestSms Sms { get; } = new();
    public string Connection { get; private set; } = "";
    public int StaffId { get; private set; }

    public async Task InitializeAsync()
    {
        var server = Environment.GetEnvironmentVariable("ARCHPORTAL_TEST_SQL")
            ?? @"Server=(localdb)\MSSQLLocalDB;Trusted_Connection=True;TrustServerCertificate=True";
        Connection = new SqlConnectionStringBuilder(server) { InitialCatalog = _database }.ConnectionString;
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Portal"] = Connection,
                    ["FileStorage:RootPath"] = _files,
                }
            )
            .Build();
        var services = new ServiceCollection().AddLogging().AddPortalDomain().AddPortalData(config);
        services.AddSingleton<TimeProvider>(Time);
        services.AddSingleton<ISmsSender>(Sms);
        services.AddSingleton<IRealtimeNotifier, SilentNotifier>();
        services.AddScoped<TestUser>();
        services.AddScoped<ICurrentUser>(p => p.GetRequiredService<TestUser>());
        _services = services.BuildServiceProvider();

        await using var scope = _services.CreateAsyncScope();
        var setup = scope.ServiceProvider.GetRequiredService<DatabaseSetup>();
        await setup.MigrateAsync();
        await setup.SeedDemoAsync();
        await setup.SeedAsync(config);
        StaffId = await scope
            .ServiceProvider.GetRequiredService<IPortalDb>()
            .StaffUsers.Where(u => u.UserName == "architect")
            .Select(u => u.Id)
            .SingleAsync();
    }

    public async Task DisposeAsync()
    {
        await using (var scope = _services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<PortalDbContext>().Database.EnsureDeletedAsync();
        await _services.DisposeAsync();
        if (Directory.Exists(_files))
        {
            Directory.Delete(_files, true);
        }
    }

    /// <summary>Runs one unit of work the way one web request does.</summary>
    public async Task<T> As<T>(bool staff, Func<IServiceProvider, Task<T>> work)
    {
        await using var scope = _services.CreateAsyncScope();
        var user = scope.ServiceProvider.GetRequiredService<TestUser>();
        user.StaffId = staff ? StaffId : null;
        user.Name = staff ? "Test Staff" : "Test Customer";
        return await work(scope.ServiceProvider);
    }

    public Task Staff<TService>(Func<TService, Task> work)
        where TService : notnull
    {
        return As(true, async p =>
        {
            await work(p.GetRequiredService<TService>());
            return 0;
        });
    }

    public Task Customer<TService>(Func<TService, Task> work)
        where TService : notnull
    {
        return As(false, async p =>
        {
            await work(p.GetRequiredService<TService>());
            return 0;
        });
    }

    public Task<T> Read<T>(Func<IPortalDb, Task<T>> work) => As(true, p => work(p.GetRequiredService<IPortalDb>()));

    /// <summary>Adds a plot of its own, so that tests do not get in each other's way.</summary>
    public async Task<TestPlot> NewPlotAsync(string size = "5 Marla", decimal area = 1125)
    {
        var id = Interlocked.Increment(ref _plot);
        var cnic = $"11111-{id:D7}-1";
        await Sql(
            "INSERT INTO MEM_PLOT VALUES (@p0, 'P1', 'Project', @p1, 'a', @p2, @p3, NULL, 'Owner', @p4, '03001234567')",
            id,
            $"T{id}",
            size,
            area,
            cnic
        );
        return new TestPlot(id.ToString(), $"T{id}", cnic);
    }

    public Task Sql(string sql, params object[] args)
    {
        return As(true, async p =>
            await p.GetRequiredService<PortalDbContext>().Database.ExecuteSqlRawAsync(sql, args)
        );
    }

    public Task<ArchRequest> NewRequestAsync(TestPlot plot, DesignInfo? design = null)
    {
        return As(true, p =>
            p.GetRequiredService<RequestService>().CreateAsync(plot.Ref, null, null, design ?? new DesignInfo())
        );
    }

    public Task<Challan> NewChallanAsync(int requestId)
    {
        return As(true, p => p.GetRequiredService<ChallanService>().GenerateAsync(requestId));
    }

    public Task PayAsync(Challan challan)
    {
        return Staff<ChallanService>(s =>
            s.VerifyPaymentAsync(challan.Id, challan.IssueDate, challan.Amount, "BR-" + challan.ChallanNo)
        );
    }

    public async Task<ArchRequest> PaidRequestAsync()
    {
        var request = await NewRequestAsync(await NewPlotAsync());
        await PayAsync(await NewChallanAsync(request.Id));
        return await LoadAsync(request.Id);
    }

    public Task<ArchRequest> LoadAsync(int id)
    {
        return Read(db =>
            db.Requests.AsNoTracking()
                .Include(r => r.Documents)
                .Include(r => r.Challans)
                .Include(r => r.History)
                .Include(r => r.Messages)
                .SingleAsync(r => r.Id == id)
        );
    }

    public static UploadedFile Pdf(string name = "scan.pdf") => File(name, "%PDF-1.7 test"u8.ToArray());

    public static UploadedFile File(string name, byte[] bytes) => new(name, new MemoryStream(bytes), bytes.Length);
}

public record TestPlot(string Ref, string PlotNo, string Cnic);

public class TestUser : ICurrentUser
{
    public string Name { get; set; } = "Test";
    public int? StaffId { get; set; }
    public string? IpAddress => "127.0.0.1";
}

public class TestClock : TimeProvider
{
    private readonly AsyncLocal<TimeSpan> _shift = new();

    public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + _shift.Value;

    /// <summary>Moves the clock for the current test only.</summary>
    public void Shift(TimeSpan by) => _shift.Value = by;
}

public class TestSms : ISmsSender
{
    private readonly System.Collections.Concurrent.ConcurrentQueue<string> _sent = new();
    public int Count => _sent.Count;

    public Task SendAsync(string phone, string text, CancellationToken ct = default)
    {
        _sent.Enqueue(text);
        return Task.CompletedTask;
    }
}

public class SilentNotifier : IRealtimeNotifier
{
    public Task RequestChangedAsync(int requestId, int? portalAccountId, CancellationToken ct = default)
    {
        return Task.CompletedTask;
    }

    public Task NotifiedAsync(IReadOnlyCollection<int> staffIds, int? portalAccountId, CancellationToken ct = default)
    {
        return Task.CompletedTask;
    }
}
