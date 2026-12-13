using CrossLab.Domain.Nodes;
using Microsoft.EntityFrameworkCore;

namespace CrossLab.Infrastructure.Persistence;

public sealed class CrossLabDbContext(DbContextOptions<CrossLabDbContext> options) : DbContext(options)
{
    public DbSet<ExecutionNode> Nodes => Set<ExecutionNode>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(CrossLabDbContext).Assembly);
    }
}
