using CrossLab.Domain.Nodes;

namespace CrossLab.Application.Abstractions;

public interface INodeRepository
{
    Task<ExecutionNode?> FindByIdAsync(Guid id, CancellationToken cancellationToken);

    Task<ExecutionNode?> FindByNameAsync(string name, CancellationToken cancellationToken);

    Task<IReadOnlyList<ExecutionNode>> ListAsync(CancellationToken cancellationToken);

    /// <summary>Nodes that are not offline and were last seen before <paramref name="cutoff"/>.</summary>
    Task<IReadOnlyList<ExecutionNode>> ListStaleAsync(DateTimeOffset cutoff, CancellationToken cancellationToken);

    void Add(ExecutionNode node);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}
