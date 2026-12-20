using CrossLab.Application.Abstractions;
using CrossLab.Contracts.Nodes;
using CrossLab.Domain.Nodes;
using Microsoft.Extensions.Options;

namespace CrossLab.Application.Nodes;

public enum HeartbeatOutcome
{
    Accepted,
    UnknownNode,
    InvalidSecret,
}

public sealed record HeartbeatResult(HeartbeatOutcome Outcome, NodeHeartbeatResponse? Response);

/// <summary>Use cases for node registration, liveness and listing.</summary>
public sealed class NodeService(INodeRepository nodes, IOptions<NodeOptions> options, TimeProvider clock)
{
    private readonly NodeOptions _options = options.Value;

    public bool IsValidRegistrationToken(string? presented) =>
        !string.IsNullOrEmpty(presented) && NodeSecrets.FixedTimeEquals(presented, _options.RegistrationToken);

    /// <summary>
    /// Registers a node. If a node with the same name already exists its secret is rotated and the
    /// same id is returned, so an agent that lost its local state can rejoin without leaving a ghost entry.
    /// </summary>
    public async Task<RegisterNodeResponse> RegisterAsync(RegisterNodeRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var now = clock.GetUtcNow();
        var secret = NodeSecrets.Generate();
        var secretHash = NodeSecrets.Hash(secret);
        var host = ToHostInfo(request.OperatingSystem, request.Architecture, request.AgentVersion, request.CpuCount, request.MemoryMb, request.Capabilities, request.GatewayUrl);
        var name = request.Name.Trim();

        var node = await nodes.FindByNameAsync(name, cancellationToken).ConfigureAwait(false);
        if (node is null)
        {
            node = ExecutionNode.Register(name, host, secretHash, now);
            nodes.Add(node);
        }
        else
        {
            node.ReRegister(host, secretHash, now);
        }

        await nodes.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new RegisterNodeResponse(node.Id, secret, _options.HeartbeatIntervalSeconds);
    }

    public async Task<HeartbeatResult> HeartbeatAsync(Guid nodeId, string? secret, NodeHeartbeatRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var node = await nodes.FindByIdAsync(nodeId, cancellationToken).ConfigureAwait(false);
        if (node is null)
        {
            return new HeartbeatResult(HeartbeatOutcome.UnknownNode, null);
        }

        if (!NodeSecrets.Verify(secret ?? string.Empty, node.SecretHash))
        {
            return new HeartbeatResult(HeartbeatOutcome.InvalidSecret, null);
        }

        node.RecordHeartbeat(
            ToHostInfo(request.OperatingSystem, request.Architecture, request.AgentVersion, request.CpuCount, request.MemoryMb, request.Capabilities, request.GatewayUrl),
            clock.GetUtcNow());
        await nodes.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return new HeartbeatResult(
            HeartbeatOutcome.Accepted,
            new NodeHeartbeatResponse(node.Status.ToString(), _options.HeartbeatIntervalSeconds));
    }

    public async Task<IReadOnlyList<NodeDto>> ListAsync(CancellationToken cancellationToken)
    {
        var all = await nodes.ListAsync(cancellationToken).ConfigureAwait(false);
        return all.Select(ToDto).ToList();
    }

    public async Task<NodeDto?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var node = await nodes.FindByIdAsync(id, cancellationToken).ConfigureAwait(false);
        return node is null ? null : ToDto(node);
    }

    public async Task<NodeDto?> DrainAsync(Guid id, CancellationToken cancellationToken)
    {
        var node = await nodes.FindByIdAsync(id, cancellationToken).ConfigureAwait(false);
        if (node is null)
        {
            return null;
        }

        node.Drain();
        await nodes.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return ToDto(node);
    }

    public async Task<NodeDto?> UndrainAsync(Guid id, CancellationToken cancellationToken)
    {
        var node = await nodes.FindByIdAsync(id, cancellationToken).ConfigureAwait(false);
        if (node is null)
        {
            return null;
        }

        node.Undrain();
        await nodes.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return ToDto(node);
    }

    /// <summary>Marks nodes offline when they miss the heartbeat window.</summary>
    /// <returns>Number of nodes that changed state.</returns>
    public async Task<int> MarkStaleNodesOfflineAsync(CancellationToken cancellationToken)
    {
        var cutoff = clock.GetUtcNow().AddSeconds(-_options.OfflineAfterSeconds);
        var stale = await nodes.ListStaleAsync(cutoff, cancellationToken).ConfigureAwait(false);
        var changed = stale.Count(n => n.MarkOfflineIfStale(cutoff));
        if (changed > 0)
        {
            await nodes.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        return changed;
    }

    internal static NodeDto ToDto(ExecutionNode n) => new(
        n.Id,
        n.Name,
        n.Status.ToString(),
        n.OperatingSystem,
        n.Architecture,
        n.AgentVersion,
        n.CpuCount,
        n.MemoryMb,
        n.Capabilities,
        n.RegisteredAt,
        n.LastHeartbeatAt);

    private static NodeHostInfo ToHostInfo(string os, string arch, string agentVersion, int cpu, long memoryMb, IReadOnlyList<string>? capabilities, string? gatewayUrl) =>
        new(Clip(os, 256), Clip(arch, 32), Clip(agentVersion, 64), cpu, memoryMb, capabilities ?? [], ValidGatewayUrl(gatewayUrl));

    private static string? ValidGatewayUrl(string? url) =>
        url is { Length: <= 512 } && Uri.TryCreate(url, UriKind.Absolute, out var parsed) && parsed.Scheme is "http" or "https"
            ? parsed.AbsoluteUri
            : null;

    private static string Clip(string? value, int max)
    {
        var v = (value ?? string.Empty).Trim();
        return v.Length <= max ? v : v[..max];
    }
}
