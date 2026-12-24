using ArchitectPortal.Data.Plots;
using ArchitectPortal.Data.Storage;
using ArchitectPortal.Domain.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ArchitectPortal.Data;

public static class DependencyInjection
{
    public static IServiceCollection AddPortalData(this IServiceCollection services, IConfiguration config)
    {
        var connection = config.GetConnectionString("Portal");
        if (connection == null)
        {
            throw new InvalidOperationException("ConnectionStrings:Portal is not set.");
        }

        services.AddDbContext<PortalDbContext>(o =>
            o.UseSqlServer(connection, s => s.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery))
        );
        services.AddScoped<IPortalDb>(p => p.GetRequiredService<PortalDbContext>());
        services.Configure<PlotSourceOptions>(config.GetSection("PlotSource"));
        // Without its own connection string, a SQL Server plot view is expected in the portal database.
        services.PostConfigure<PlotSourceOptions>(o =>
        {
            if (string.IsNullOrWhiteSpace(o.ConnectionString) && !o.IsOracle)
            {
                o.ConnectionString = connection;
            }
        });
        services.AddSingleton<IPlotDirectory, PlotDirectory>();
        services.Configure<FileStorageOptions>(config.GetSection("FileStorage"));
        services.AddSingleton<IFileStore, DiskFileStore>();
        services.AddScoped<DatabaseSetup>();
        return services;
    }
}
