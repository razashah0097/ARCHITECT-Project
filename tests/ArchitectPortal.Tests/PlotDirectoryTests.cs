using ArchitectPortal.Data;
using ArchitectPortal.Data.Plots;
using ArchitectPortal.Domain.Abstractions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace ArchitectPortal.Tests;

public class PlotDirectoryTests : IClassFixture<PortalFixture>
{
    private readonly PortalFixture _f;

    public PlotDirectoryTests(PortalFixture f)
    {
        _f = f;
    }

    private static PlotDirectory Open(string provider, string connection)
    {
        return new(Options.Create(new PlotSourceOptions { Provider = provider, ConnectionString = connection }));
    }

    [Fact]
    public Task Reads_from_sql_server() => CheckAsync(Open("SqlServer", _f.Connection));

    /// <summary>Runs when ARCHPORTAL_TEST_ORACLE points at a database with the sample MEM_PLOT rows and view.</summary>
    [OracleFact]
    public Task Reads_from_oracle() => CheckAsync(Open("Oracle", OracleFactAttribute.Connection!));

    private static async Task CheckAsync(PlotDirectory directory)
    {
        var one = Assert.Single(await directory.SearchAsync(" 12-b ", "c", null));
        Assert.Equal(
            ("3", "P1", "1 Kanal", 4500m, "Sample Customer Three", "03000000003"),
            (one.PlotRef, one.ProjectId, one.PlotSize, one.PlotAreaSqft, one.CustomerName, one.ContactNo)
        );
        Assert.Equal(2, (await directory.SearchAsync("101", "A", null)).Count); // the same plot number in two projects
        Assert.Single(await directory.SearchAsync("101", "A", "00000-0000004-4"));
        Assert.Equal("5", Assert.Single(await directory.SearchAsync(null, null, "0000000000055")).PlotRef);
        Assert.Null((await directory.FindAsync("5"))!.ContactNo);
        Assert.Null(await directory.FindAsync("nothing"));
        Assert.Empty(await directory.SearchAsync(null, "A", null));
        Assert.Empty(await directory.SearchAsync("' OR 1=1 --", null, null));
    }

    [
        Theory,
        InlineData("", "PlotSource:ConnectionString is empty"),
        InlineData("Server=localhost;Database=ArchitectPortal", "not a valid Oracle connection string")
    ]
    public void Oracle_needs_its_own_connection_string(string connection, string expected)
    {
        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:Portal"] = _f.Connection,
            ["PlotSource:Provider"] = "Oracle",
            ["PlotSource:ConnectionString"] = connection,
        };
        var config = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        using var services = new ServiceCollection().AddPortalData(config).BuildServiceProvider();
        var error = Assert.Throws<InvalidOperationException>(() => services.GetRequiredService<IPlotDirectory>());
        Assert.Contains(expected, error.Message);
    }

    [
        Theory,
        InlineData(
            "SqlServer",
            "Server=127.0.0.1,1;Connect Timeout=1;User Id=x;Password=x;TrustServerCertificate=True"
        ),
        InlineData("Oracle", "Data Source=127.0.0.1:1/x;User Id=x;Password=x;Connection Timeout=1")
    ]
    public Task Says_so_when_the_plot_database_is_down(string provider, string connection)
    {
        return Assert.ThrowsAsync<PlotDirectoryUnavailableException>(() => Open(provider, connection).FindAsync("1"));
    }
}

public class OracleFactAttribute : FactAttribute
{
    public static string? Connection => Environment.GetEnvironmentVariable("ARCHPORTAL_TEST_ORACLE");

    public OracleFactAttribute()
    {
        if (string.IsNullOrEmpty(Connection))
        {
            Skip = "ARCHPORTAL_TEST_ORACLE is not set.";
        }
    }
}
