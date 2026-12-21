namespace CrossLab.Domain.Nodes;

/// <summary>
/// A machine (local, remote Linux, Windows, later macOS) running the CrossLab node agent.
/// Nodes host browser and device runtimes; the control plane schedules sessions onto them.
/// </summary>
public sealed class ExecutionNode
{
    public const int MaxNameLength = 128;

    private ExecutionNode()
    {
        // Required by EF Core.
        Name = string.Empty;
        OperatingSystem = string.Empty;
        Architecture = string.Empty;
        AgentVersion = string.Empty;
        SecretHash = string.Empty;
    }

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; } = Identity.Organization.DefaultId;

    /// <summary>Other organizations may run sessions here too. They never see the node itself.</summary>
    public bool IsShared { get; private set; }

    public string Name { get; private set; }

    /// <summary>Human readable OS description reported by the agent, e.g. "Microsoft Windows 10.0.26200".</summary>
    public string OperatingSystem { get; private set; }

    /// <summary>Process architecture reported by the agent, e.g. "X64" or "Arm64".</summary>
    public string Architecture { get; private set; }

    public string AgentVersion { get; private set; }

    public int CpuCount { get; private set; }

    public long MemoryMb { get; private set; }

    /// <summary>Free-form capability tags advertised by the node, e.g. "docker", "android-emulator".</summary>
    public List<string> Capabilities { get; private set; } = [];

    /// <summary>Base URL of the node's session gateway, or null if it cannot host sessions.</summary>
    public string? GatewayUrl { get; private set; }

    /// <summary>
    /// SHA-256 fingerprints of the certificates the gateway may present: one, or two while it is being replaced.
    /// Empty when the gateway has an ordinary certificate or no TLS.
    /// </summary>
    public List<string> GatewayPins { get; private set; } = [];

    public NodeStatus Status { get; private set; }

    public NodeHold Hold { get; private set; }

    /// <summary>Operator limit on concurrent sessions; null leaves CPU and memory as the only limits.</summary>
    public int? MaxSessions { get; private set; }

    public double? CpuPercent { get; private set; }

    public long? MemoryUsedMb { get; private set; }

    public long? DiskFreeMb { get; private set; }

    /// <summary>Hash of the per-node secret used to authenticate heartbeats. The plain secret is never stored.</summary>
    public string SecretHash { get; private set; }

    /// <summary>
    /// A newly issued secret that the agent has not used yet. Both secrets work until it does, so an
    /// interrupted rotation cannot lock a node out.
    /// </summary>
    public string? PendingSecretHash { get; private set; }

    public bool RotationRequested { get; private set; }

    public DateTimeOffset? SecretRotatedAt { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    public DateTimeOffset RegisteredAt { get; private set; }

    public DateTimeOffset LastHeartbeatAt { get; private set; }

    public static ExecutionNode Register(
        string name,
        NodeHostInfo host,
        string secretHash,
        DateTimeOffset now,
        Guid? organizationId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(secretHash);
        ArgumentNullException.ThrowIfNull(host);
        if (name.Length > MaxNameLength)
        {
            throw new ArgumentException($"Node name must be at most {MaxNameLength} characters.", nameof(name));
        }

        var node = new ExecutionNode
        {
            Id = Guid.CreateVersion7(now),
            Name = name.Trim(),
            OrganizationId = organizationId ?? Identity.Organization.DefaultId,
            SecretHash = secretHash,
            RegisteredAt = now,
        };
        node.ApplyHostInfo(host);
        node.MarkSeen(now);
        return node;
    }

    /// <summary>Called when an already-known node registers again (e.g. it lost its local state).</summary>
    public void ReRegister(NodeHostInfo host, string secretHash, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(secretHash);
        ArgumentNullException.ThrowIfNull(host);
        SecretHash = secretHash;
        PendingSecretHash = null;
        RotationRequested = false;
        SecretRotatedAt = now;
        RevokedAt = null;
        ApplyHostInfo(host);
        MarkSeen(now);
    }

    public void RecordHeartbeat(NodeHostInfo host, DateTimeOffset now, NodeUsage? usage = null)
    {
        ArgumentNullException.ThrowIfNull(host);
        CpuPercent = usage?.CpuPercent is { } cpu && double.IsFinite(cpu) ? Math.Clamp(cpu, 0, 100) : null;
        MemoryUsedMb = usage?.MemoryUsedMb is >= 0 ? usage.MemoryUsedMb : null;
        DiskFreeMb = usage?.DiskFreeMb is >= 0 ? usage.DiskFreeMb : null;
        ApplyHostInfo(host);
        MarkSeen(now);
    }

    /// <summary>Marks the node offline if it has not been seen since <paramref name="cutoff"/>.</summary>
    /// <returns><c>true</c> if the status changed.</returns>
    public bool MarkOfflineIfStale(DateTimeOffset cutoff)
    {
        if (Status is NodeStatus.Offline or NodeStatus.Revoked || LastHeartbeatAt >= cutoff)
        {
            return false;
        }

        Status = NodeStatus.Offline;
        return true;
    }

    public void Drain() => SetHold(NodeHold.Draining);

    public void Undrain() => SetHold(NodeHold.None);

    public void StartMaintenance() => SetHold(NodeHold.Maintenance);

    public void Configure(int? maxSessions, bool isShared)
    {
        MaxSessions = maxSessions;
        IsShared = isShared;
    }

    public void RequestRotation() => RotationRequested = true;

    public void IssueSecret(string secretHash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(secretHash);
        PendingSecretHash = secretHash;
    }

    /// <summary>The agent proved it stored the new secret; the old one stops working.</summary>
    public void PromotePendingSecret(DateTimeOffset now)
    {
        if (PendingSecretHash is { } pending)
        {
            SecretHash = pending;
            PendingSecretHash = null;
            RotationRequested = false;
            SecretRotatedAt = now;
        }
    }

    public void Revoke(DateTimeOffset now)
    {
        RevokedAt ??= now;
        PendingSecretHash = null;
        GatewayUrl = null;
        GatewayPins = [];
        Status = NodeStatus.Revoked;
    }

    private void SetHold(NodeHold hold)
    {
        Hold = hold;
        if (Status is not (NodeStatus.Offline or NodeStatus.Revoked))
        {
            Status = StatusFor(hold);
        }
    }

    private void MarkSeen(DateTimeOffset now)
    {
        LastHeartbeatAt = now;
        Status = StatusFor(Hold);
    }

    private static NodeStatus StatusFor(NodeHold hold) => hold switch
    {
        NodeHold.Draining => NodeStatus.Draining,
        NodeHold.Maintenance => NodeStatus.Maintenance,
        _ => NodeStatus.Online,
    };

    private void ApplyHostInfo(NodeHostInfo host)
    {
        OperatingSystem = host.OperatingSystem;
        Architecture = host.Architecture;
        AgentVersion = host.AgentVersion;
        GatewayUrl = host.GatewayUrl;
        GatewayPins = host.GatewayUrl is null ? [] : [.. host.GatewayPins ?? []];
        CpuCount = Math.Max(0, host.CpuCount);
        MemoryMb = Math.Max(0, host.MemoryMb);
        Capabilities = host.Capabilities
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => c.Trim().ToLowerInvariant())
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();
    }
}
