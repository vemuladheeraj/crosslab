using CrossLab.Domain.Nodes;

namespace CrossLab.Application.Abstractions;

public interface INodeRepository
{
    Task<ExecutionNode?> FindByIdAsync(Guid id, CancellationToken cancellationToken);

    Task<ExecutionNode?> FindByNameAsync(Guid organizationId, string name, CancellationToken cancellationToken);

    /// <summary>Nodes of the current organization; every node in the system scope.</summary>
    Task<IReadOnlyList<ExecutionNode>> ListAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Nodes an organization may run sessions on: its own and shared ones. Shared nodes belong to somebody
    /// else, so callers must not show more than that they exist.
    /// </summary>
    Task<IReadOnlyList<ExecutionNode>> ListUsableAsync(Guid organizationId, CancellationToken cancellationToken);

    /// <summary>The node that hosts a session the caller was already allowed to see, even if it is a shared one.</summary>
    Task<ExecutionNode?> FindHostAsync(Guid id, CancellationToken cancellationToken);

    Task<NodePairingCode?> FindPairingCodeAsync(string codeHash, CancellationToken cancellationToken);

    void Add(NodePairingCode code);

    /// <summary>Nodes that are not offline and were last seen before <paramref name="cutoff"/>.</summary>
    Task<IReadOnlyList<ExecutionNode>> ListStaleAsync(DateTimeOffset cutoff, CancellationToken cancellationToken);

    void Add(ExecutionNode node);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}
