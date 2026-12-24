using ArchitectPortal.Data.Plots;
using ArchitectPortal.Domain.Abstractions;
using Microsoft.Extensions.Options;

namespace ArchitectPortal.Tests;

public class PlotDirectoryTests(PortalFixture f) : IClassFixture<PortalFixture>
{
    private static PlotDirectory Open(string provider, string connection) =>
        new(Options.Create(new PlotSourceOptions { Provider = provider, ConnectionString = connection }));

    [Fact] public Task Reads_from_sql_server() => CheckAsync(Open("SqlServer", f.Connection));

    /// <summary>Runs when ARCHPORTAL_TEST_ORACLE points at a database with the sample MEM_PLOT rows and view.</summary>
    [OracleFact] public Task Reads_from_oracle() => CheckAsync(Open("Oracle", OracleFactAttribute.Connection!));

    private static async Task CheckAsync(PlotDirectory d)
    {
        var one = Assert.Single(await d.SearchAsync(" 12-b ", "c", null));
        Assert.Equal(("3", "P1", "1 Kanal", 4500m, "Sample Customer Three", "03000000003"),
            (one.PlotRef, one.ProjectId, one.PlotSize, one.PlotAreaSqft, one.CustomerName, one.ContactNo));
        Assert.Equal(2, (await d.SearchAsync("101", "A", null)).Count); // the same plot number in two projects
        Assert.Single(await d.SearchAsync("101", "A", "00000-0000004-4"));
        Assert.Equal("5", Assert.Single(await d.SearchAsync(null, null, "0000000000055")).PlotRef);
        Assert.Null((await d.FindAsync("5"))!.ContactNo);
        Assert.Null(await d.FindAsync("nothing"));
        Assert.Empty(await d.SearchAsync(null, "A", null));
        Assert.Empty(await d.SearchAsync("' OR 1=1 --", null, null));
    }

    [Theory, InlineData("SqlServer", "Server=127.0.0.1,1;Connect Timeout=1;User Id=x;Password=x;TrustServerCertificate=True"),
     InlineData("Oracle", "Data Source=127.0.0.1:1/x;User Id=x;Password=x;Connection Timeout=1")]
    public Task Says_so_when_the_plot_database_is_down(string provider, string connection) =>
        Assert.ThrowsAsync<PlotDirectoryUnavailableException>(() => Open(provider, connection).FindAsync("1"));
}

public class OracleFactAttribute : FactAttribute
{
    public static string? Connection => Environment.GetEnvironmentVariable("ARCHPORTAL_TEST_ORACLE");
    public OracleFactAttribute() { if (string.IsNullOrEmpty(Connection)) Skip = "ARCHPORTAL_TEST_ORACLE is not set."; }
}
