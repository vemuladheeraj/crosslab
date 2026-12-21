using CrossLab.Application.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace CrossLab.Infrastructure.Persistence;

/// <summary>Used only by <c>dotnet ef</c> to create migrations; it never connects to a database.</summary>
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<CrossLabDbContext>
{
    public CrossLabDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<CrossLabDbContext>()
            .UseNpgsql("Host=localhost;Database=crosslab;Username=crosslab;Password=design-time-only")
            .Options;
        return new CrossLabDbContext(options, new AccessContext());
    }
}
