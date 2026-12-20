using CrossLab.Domain.Nodes;
using CrossLab.Domain.Sessions;
using Microsoft.EntityFrameworkCore;

namespace CrossLab.Infrastructure.Persistence;

public sealed class CrossLabDbContext(DbContextOptions<CrossLabDbContext> options) : DbContext(options)
{
    public DbSet<ExecutionNode> Nodes => Set<ExecutionNode>();

    public DbSet<BrowserSession> Sessions => Set<BrowserSession>();

    public DbSet<SessionEvent> SessionEvents => Set<SessionEvent>();

    public DbSet<SessionArtifact> SessionArtifacts => Set<SessionArtifact>();

    public DbSet<TestRun> TestRuns => Set<TestRun>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(CrossLabDbContext).Assembly);
    }
}
