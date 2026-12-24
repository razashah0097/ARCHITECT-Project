using ArchitectPortal.Domain.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace ArchitectPortal.Data;

/// <summary>Used by "dotnet ef" only.</summary>
public class DesignTimeFactory : IDesignTimeDbContextFactory<PortalDbContext>
{
    public PortalDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<PortalDbContext>()
            .UseSqlServer("Server=.;Database=ArchitectPortal")
            .Options;

        return new PortalDbContext(options, new Tooling(), TimeProvider.System);
    }

    private sealed class Tooling : ICurrentUser
    {
        public string Name => "Tooling";
        public int? StaffId => null;
        public string? IpAddress => null;
    }
}
