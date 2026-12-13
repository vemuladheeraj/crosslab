namespace CrossLab.NodeAgent.Runtime;

/// <summary>The last discovered runtime capabilities, reported with each heartbeat.</summary>
public sealed class RuntimeCapabilities(IBrowserRuntime runtime)
{
    private volatile IReadOnlyList<string> _current = [];

    public IReadOnlyList<string> Current => _current;

    public async Task RefreshAsync(CancellationToken cancellationToken) =>
        _current = await runtime.DiscoverAsync(cancellationToken).ConfigureAwait(false);
}
