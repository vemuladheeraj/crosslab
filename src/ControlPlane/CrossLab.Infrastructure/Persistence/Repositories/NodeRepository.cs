using CrossLab.Application.Abstractions;
using CrossLab.Domain.Nodes;
using Microsoft.EntityFrameworkCore;

namespace CrossLab.Infrastructure.Persistence.Repositories;

internal sealed class NodeRepository(CrossLabDbContext db) : INodeRepository
{
    public Task<ExecutionNode?> FindByIdAsync(Guid id, CancellationToken cancellationToken) =>
        db.Nodes.FirstOrDefaultAsync(n => n.Id == id, cancellationToken);

    public Task<ExecutionNode?> FindByNameAsync(Guid organizationId, string name, CancellationToken cancellationToken) =>
        db.Nodes.FirstOrDefaultAsync(n => n.OrganizationId == organizationId && n.Name == name, cancellationToken);

    public async Task<IReadOnlyList<ExecutionNode>> ListAsync(CancellationToken cancellationToken) =>
        await db.Nodes.AsNoTracking().OrderBy(n => n.Name).ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<ExecutionNode>> ListUsableAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await db.Nodes.IgnoreQueryFilters().AsNoTracking()
            .Where(n => n.OrganizationId == organizationId || n.IsShared)
            .OrderBy(n => n.Name)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public Task<ExecutionNode?> FindHostAsync(Guid id, CancellationToken cancellationToken) =>
        db.Nodes.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(n => n.Id == id, cancellationToken);

    public Task<NodePairingCode?> FindPairingCodeAsync(string codeHash, CancellationToken cancellationToken) =>
        db.PairingCodes.IgnoreQueryFilters().FirstOrDefaultAsync(c => c.CodeHash == codeHash, cancellationToken);

    public void Add(NodePairingCode code) => db.PairingCodes.Add(code);

    public async Task<IReadOnlyList<ExecutionNode>> ListStaleAsync(DateTimeOffset cutoff, CancellationToken cancellationToken) =>
        await db.Nodes
            .Where(n => n.Status != NodeStatus.Offline && n.Status != NodeStatus.Revoked && n.LastHeartbeatAt < cutoff)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public void Add(ExecutionNode node) => db.Nodes.Add(node);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveAsync(cancellationToken);
}
