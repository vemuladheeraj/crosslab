using CrossLab.Application.Abstractions;
using CrossLab.Domain.Nodes;

namespace CrossLab.UnitTests;

internal sealed class FakeNodeRepository : INodeRepository
{
    public List<ExecutionNode> Nodes { get; } = [];

    public int SaveCount { get; private set; }

    public Task<ExecutionNode?> FindByIdAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Nodes.FirstOrDefault(n => n.Id == id));

    public Task<ExecutionNode?> FindByNameAsync(string name, CancellationToken cancellationToken) =>
        Task.FromResult(Nodes.FirstOrDefault(n => n.Name == name));

    public Task<IReadOnlyList<ExecutionNode>> ListAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ExecutionNode>>(Nodes.OrderBy(n => n.Name).ToList());

    public Task<IReadOnlyList<ExecutionNode>> ListStaleAsync(DateTimeOffset cutoff, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ExecutionNode>>(
            Nodes.Where(n => n.Status != NodeStatus.Offline && n.LastHeartbeatAt < cutoff).ToList());

    public void Add(ExecutionNode node) => Nodes.Add(node);

    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        SaveCount++;
        return Task.CompletedTask;
    }
}

internal sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}
