using CrossLab.Contracts.Sessions;

namespace CrossLab.NodeAgent.Runtime;

/// <summary>Where a browser runtime can be reached from the agent.</summary>
public sealed record RuntimeEndpoints(Uri WebDriver, Uri Viewer);

public sealed record RuntimeInstance(Guid SessionId, bool Running);

/// <summary>
/// Hosts isolated browsers. The control plane knows nothing about how; a Windows-native adapter can
/// implement this later.
/// </summary>
public interface IBrowserRuntime
{
    /// <returns>Capability tags, empty if this runtime cannot work on this machine.</returns>
    Task<IReadOnlyList<string>> DiscoverAsync(CancellationToken cancellationToken);

    /// <summary>Makes sure the image is present, then creates and starts the browser.</summary>
    Task StartAsync(SessionAssignment assignment, CancellationToken cancellationToken);

    Task<RuntimeEndpoints?> GetEndpointsAsync(Guid sessionId, CancellationToken cancellationToken);

    Task<IReadOnlyList<RuntimeInstance>> ListAsync(CancellationToken cancellationToken);

    Task<string> GetLogAsync(Guid sessionId, CancellationToken cancellationToken);

    /// <summary>Removes everything belonging to the session. Safe to call when nothing exists.</summary>
    Task RemoveAsync(Guid sessionId, CancellationToken cancellationToken);
}
