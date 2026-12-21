using CrossLab.Application.Abstractions;
using CrossLab.Application.Identity;
using CrossLab.Contracts.Nodes;
using CrossLab.Domain.Identity;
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

/// <summary>
/// What agents do: join, prove who they are, report. Runs in the system scope; a node is authorized by its own
/// secret. Operators use <see cref="NodeAdminService"/>.
/// </summary>
public sealed class NodeService(INodeRepository nodes, AuditTrail audit, IOptions<NodeOptions> options, TimeProvider clock)
{
    private static readonly Error BadToken =
        new(ErrorKind.Unauthorized, "The pairing code or registration token is not valid. Create a new pairing code.");

    /// <summary>Shown on a node that gets no work because its gateway has no TLS.</summary>
    public const string TlsRequiredTag = "problem:tls-required";

    private static readonly string[] SessionTags = ["browser:", "playwright:", "android:"];

    private readonly NodeOptions _options = options.Value;

    /// <summary>The shared token is off when it is not configured; pairing codes always work.</summary>
    public bool IsValidRegistrationToken(string? presented) =>
        !string.IsNullOrEmpty(presented)
        && !string.IsNullOrEmpty(_options.RegistrationToken)
        && NodeSecrets.FixedTimeEquals(presented, _options.RegistrationToken);

    /// <summary>
    /// Registers a node. If the organization already has a node with this name, its secret is replaced and the
    /// same id is returned, so an agent that lost its local state can rejoin without leaving a ghost entry.
    /// </summary>
    public async Task<Result<RegisterNodeResponse>> RegisterAsync(
        RegisterNodeRequest request, string? token, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var now = clock.GetUtcNow();
        NodePairingCode? code = null;
        if (!IsValidRegistrationToken(token))
        {
            code = string.IsNullOrWhiteSpace(token)
                ? null
                : await nodes.FindPairingCodeAsync(NodeSecrets.Hash(token.Trim()), cancellationToken).ConfigureAwait(false);
            if (code is null || !code.IsUsable(now))
            {
                return BadToken;
            }
        }

        var organizationId = code?.OrganizationId ?? Organization.DefaultId;
        var secret = NodeSecrets.Generate();
        var secretHash = NodeSecrets.Hash(secret);
        var host = ToHostInfo(
            request.OperatingSystem, request.Architecture, request.AgentVersion, request.CpuCount, request.MemoryMb,
            request.Capabilities, request.GatewayUrl, request.GatewayCertificates);
        var name = request.Name.Trim();

        var node = await nodes.FindByNameAsync(organizationId, name, cancellationToken).ConfigureAwait(false);
        if (node is null)
        {
            node = ExecutionNode.Register(name, host, secretHash, now, organizationId);
            nodes.Add(node);
        }
        else if (node.RevokedAt is not null && code is null)
        {
            // Otherwise a revoked agent would simply let itself back in with the token it was installed with.
            return Error.Forbidden("This node was revoked. It needs a new pairing code.");
        }
        else
        {
            node.ReRegister(host, secretHash, now);
        }

        code?.Use(node.Id, now);
        audit.RecordFor(organizationId, "node.register", "node", node.Id, code is null ? $"{name}, shared token" : $"{name}, pairing code");
        await nodes.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new RegisterNodeResponse(node.Id, secret, _options.HeartbeatIntervalSeconds);
    }

    public async Task<HeartbeatResult> HeartbeatAsync(Guid nodeId, string? secret, NodeHeartbeatRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var now = clock.GetUtcNow();
        var node = await nodes.FindByIdAsync(nodeId, cancellationToken).ConfigureAwait(false);
        if (node is null)
        {
            return new HeartbeatResult(HeartbeatOutcome.UnknownNode, null);
        }

        if (!NodeSecrets.Authenticate(node, secret, now))
        {
            return new HeartbeatResult(HeartbeatOutcome.InvalidSecret, null);
        }

        node.RecordHeartbeat(
            ToHostInfo(
                request.OperatingSystem, request.Architecture, request.AgentVersion, request.CpuCount, request.MemoryMb,
                request.Capabilities, request.GatewayUrl, request.GatewayCertificates),
            now,
            new NodeUsage(request.CpuPercent, request.MemoryUsedMb, request.DiskFreeMb));
        await nodes.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var age = now - (node.SecretRotatedAt ?? node.RegisteredAt);
        return new HeartbeatResult(
            HeartbeatOutcome.Accepted,
            new NodeHeartbeatResponse(
                node.Status.ToString(),
                _options.HeartbeatIntervalSeconds,
                RotateSecret: node.RotationRequested || age.TotalDays >= _options.SecretRotationDays));
    }

    /// <summary>
    /// Issues a replacement secret to a node that proved its current one. The old secret keeps working until the
    /// node uses the new one, so a lost response does no harm.
    /// </summary>
    public async Task<(HeartbeatOutcome Outcome, RotateNodeSecretResponse? Response)> RotateSecretAsync(
        Guid nodeId, string? secret, CancellationToken cancellationToken)
    {
        var node = await nodes.FindByIdAsync(nodeId, cancellationToken).ConfigureAwait(false);
        if (node is null)
        {
            return (HeartbeatOutcome.UnknownNode, null);
        }

        if (!NodeSecrets.Authenticate(node, secret, clock.GetUtcNow()))
        {
            return (HeartbeatOutcome.InvalidSecret, null);
        }

        var next = NodeSecrets.Generate();
        node.IssueSecret(NodeSecrets.Hash(next));
        audit.RecordFor(node.OrganizationId, "node.secret-issued", "node", node.Id, node.Name);
        await nodes.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return (HeartbeatOutcome.Accepted, new RotateNodeSecretResponse(next));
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

    private NodeHostInfo ToHostInfo(
        string? os, string? architecture, string? version, int cpuCount, long memoryMb,
        IReadOnlyList<string>? capabilities, string? gatewayUrl, IReadOnlyList<string>? certificates)
    {
        var url = NormalizeGatewayUrl(gatewayUrl);
        var tags = (capabilities ?? []).Where(c => c is { Length: <= 128 }).Take(64);
        if (_options.RequireTls && url?.StartsWith("http:", StringComparison.Ordinal) == true)
        {
            // Without these tags nothing is ever scheduled here, whatever kind of session it is.
            url = null;
            tags = tags.Where(c => !SessionTags.Any(p => c.StartsWith(p, StringComparison.OrdinalIgnoreCase))).Append(TlsRequiredTag);
        }

        return new(
            Clip(os, 256),
            Clip(architecture, 32),
            Clip(version, 64),
            cpuCount,
            memoryMb,
            tags.ToList(),
            url,
            url?.StartsWith("https:", StringComparison.Ordinal) == true
                ? (certificates ?? []).Where(c => c is { Length: 64 } && c.All(char.IsAsciiHexDigit)).Select(c => c.ToUpperInvariant()).Take(2).ToList()
                : []);
    }

    private static string Clip(string? value, int max) =>
        string.IsNullOrWhiteSpace(value) ? "unknown" : value.Length <= max ? value : value[..max];

    private static string? NormalizeGatewayUrl(string? value) =>
        value is { Length: <= 512 } && Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"
            && string.IsNullOrEmpty(uri.UserInfo) && string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment)
            ? uri.AbsoluteUri
            : null;
}
