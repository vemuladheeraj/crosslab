using System.Globalization;
using System.Security.Cryptography;
using CrossLab.Application.Abstractions;
using CrossLab.Application.Identity;
using CrossLab.Contracts.Nodes;
using CrossLab.Domain.Nodes;
using Microsoft.Extensions.Options;

namespace CrossLab.Application.Nodes;

/// <summary>What operators do with the nodes of their organization.</summary>
public sealed class NodeAdminService(
    INodeRepository nodes,
    ISessionRepository sessions,
    AuditTrail audit,
    AccessContext access,
    IOptions<NodeOptions> options,
    TimeProvider clock)
{
    // No characters that are easily confused when typed from another screen.
    private const string CodeAlphabet = "ABCDEFGHJKMNPQRSTVWXYZ23456789";

    private static readonly Error NotFound = Error.NotFound("The node");

    public async Task<IReadOnlyList<NodeDto>> ListAsync(CancellationToken cancellationToken)
    {
        var all = await nodes.ListAsync(cancellationToken).ConfigureAwait(false);
        var load = await LoadAsync(all, cancellationToken).ConfigureAwait(false);
        return all.Select(n => ToDto(n, load.GetValueOrDefault(n.Id))).ToList();
    }

    public async Task<NodeDto?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await nodes.FindByIdAsync(id, cancellationToken).ConfigureAwait(false) is { } node
            ? await ToDtoAsync(node, cancellationToken).ConfigureAwait(false)
            : null;

    /// <summary>The code is shown once and lets one agent join this organization.</summary>
    public async Task<PairingCodeDto> CreatePairingCodeAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();

        // 30^20 combinations, about 98 bits: safe to store as a plain hash, and short-lived besides.
        var code = string.Join('-', RandomNumberGenerator.GetString(CodeAlphabet, 20).Chunk(5).Select(c => new string(c)));
        var pairing = NodePairingCode.Create(
            access.RequiredOrganizationId, NodeSecrets.Hash(code), access.UserId,
            TimeSpan.FromMinutes(options.Value.PairingCodeMinutes), now);
        nodes.Add(pairing);
        audit.Record("node.pairing-code", "pairing-code", pairing.Id);
        await nodes.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new PairingCodeDto(code, pairing.ExpiresAt);
    }

    /// <summary>Takes no new sessions; running ones finish.</summary>
    public Task<Result<NodeDto>> DrainAsync(Guid id, CancellationToken cancellationToken) =>
        ChangeAsync(id, "node.drain", n => n.Drain(), cancellationToken);

    public Task<Result<NodeDto>> UndrainAsync(Guid id, CancellationToken cancellationToken) =>
        ChangeAsync(id, "node.resume", n => n.Undrain(), cancellationToken);

    /// <summary>Takes no new sessions and stops the running ones.</summary>
    public Task<Result<NodeDto>> StartMaintenanceAsync(Guid id, CancellationToken cancellationToken) =>
        ChangeAsync(id, "node.maintenance", n => n.StartMaintenance(), cancellationToken);

    public Task<Result<NodeDto>> RotateAsync(Guid id, CancellationToken cancellationToken) =>
        ChangeAsync(id, "node.rotate", n => n.RequestRotation(), cancellationToken);

    /// <summary>Ends the node's identity at once. Its sessions fail and it needs a new pairing code to return.</summary>
    public Task<Result<NodeDto>> RevokeAsync(Guid id, CancellationToken cancellationToken) =>
        ChangeAsync(id, "node.revoke", n => n.Revoke(clock.GetUtcNow()), cancellationToken);

    public async Task<Result<NodeDto>> UpdateAsync(Guid id, UpdateNodeRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.MaxSessions is < 1 or > 500)
        {
            return Error.Invalid("maxSessions", "Enter a limit between 1 and 500, or leave it empty.");
        }

        var node = await nodes.FindByIdAsync(id, cancellationToken).ConfigureAwait(false);
        if (node is null)
        {
            return NotFound;
        }

        var shared = request.IsShared ?? node.IsShared;
        if (shared != node.IsShared && !access.IsPlatformAdmin)
        {
            return Error.Forbidden("Only an administrator of this installation can share a node with other organizations.");
        }

        node.Configure(request.MaxSessions, shared);
        audit.Record("node.update", "node", id, $"{node.Name}: max {request.MaxSessions?.ToString(CultureInfo.InvariantCulture) ?? "unlimited"}, shared {shared}");
        await nodes.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return await ToDtoAsync(node, cancellationToken).ConfigureAwait(false);
    }

    private async Task<Result<NodeDto>> ChangeAsync(Guid id, string action, Action<ExecutionNode> change, CancellationToken cancellationToken)
    {
        var node = await nodes.FindByIdAsync(id, cancellationToken).ConfigureAwait(false);
        if (node is null)
        {
            return NotFound;
        }

        if (node.RevokedAt is not null)
        {
            return Error.Conflict("This node was revoked. Pair it again with a new code.");
        }

        change(node);
        audit.Record(action, "node", id, node.Name);
        await nodes.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return await ToDtoAsync(node, cancellationToken).ConfigureAwait(false);
    }

    private async Task<NodeDto> ToDtoAsync(ExecutionNode node, CancellationToken cancellationToken) =>
        ToDto(node, (await LoadAsync([node], cancellationToken).ConfigureAwait(false)).GetValueOrDefault(node.Id));

    private async Task<Dictionary<Guid, NodeLoad>> LoadAsync(IReadOnlyCollection<ExecutionNode> all, CancellationToken cancellationToken) =>
        (await sessions.ListNodeLoadAsync(all.Select(n => n.Id).ToList(), cancellationToken).ConfigureAwait(false))
            .ToDictionary(l => l.NodeId);

    private static NodeDto ToDto(ExecutionNode n, NodeLoad? load) => new(
        n.Id, n.Name, n.Status.ToString(), n.OperatingSystem, n.Architecture, n.AgentVersion, n.CpuCount, n.MemoryMb,
        n.Capabilities, n.RegisteredAt, n.LastHeartbeatAt, n.CpuPercent, n.MemoryUsedMb, n.DiskFreeMb,
        load?.Sessions ?? 0, load?.Cpu ?? 0, load?.MemoryMb ?? 0, n.MaxSessions, n.IsShared, n.SecretRotatedAt,
        n.RotationRequested || n.PendingSecretHash is not null,
        n.GatewayUrl is null ? null
            : n.GatewayPins.Count > 0 ? "PinnedTls"
            : n.GatewayUrl.StartsWith("https:", StringComparison.Ordinal) ? "Tls" : "Http");
}
