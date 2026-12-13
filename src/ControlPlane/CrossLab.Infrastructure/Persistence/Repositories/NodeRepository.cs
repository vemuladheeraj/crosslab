using CrossLab.Application.Abstractions;
using CrossLab.Domain.Nodes;
using Microsoft.EntityFrameworkCore;

namespace CrossLab.Infrastructure.Persistence.Repositories;

internal sealed class NodeRepository(CrossLabDbContext db) : INodeRepository
{
    public Task<ExecutionNode?> FindByIdAsync(Guid id, CancellationToken cancellationToken) =>
        db.Nodes.FirstOrDefaultAsync(n => n.Id == id, cancellationToken);

    public Task<ExecutionNode?> FindByNameAsync(string name, CancellationToken cancellationToken) =>
        db.Nodes.FirstOrDefaultAsync(n => n.Name == name, cancellationToken);

    public async Task<IReadOnlyList<ExecutionNode>> ListAsync(CancellationToken cancellationToken) =>
        await db.Nodes.AsNoTracking().OrderBy(n => n.Name).ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<ExecutionNode>> ListStaleAsync(DateTimeOffset cutoff, CancellationToken cancellationToken) =>
        await db.Nodes
            .Where(n => n.Status != NodeStatus.Offline && n.LastHeartbeatAt < cutoff)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public void Add(ExecutionNode node) => db.Nodes.Add(node);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}
