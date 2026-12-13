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

    public NodeStatus Status { get; private set; }

    /// <summary>Hash of the per-node secret used to authenticate heartbeats. The plain secret is never stored.</summary>
    public string SecretHash { get; private set; }

    public DateTimeOffset RegisteredAt { get; private set; }

    public DateTimeOffset LastHeartbeatAt { get; private set; }

    public static ExecutionNode Register(
        string name,
        NodeHostInfo host,
        string secretHash,
        DateTimeOffset now)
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
        ApplyHostInfo(host);
        MarkSeen(now);
    }

    public void RecordHeartbeat(NodeHostInfo host, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(host);
        ApplyHostInfo(host);
        MarkSeen(now);
    }

    /// <summary>Marks the node offline if it has not been seen since <paramref name="cutoff"/>.</summary>
    /// <returns><c>true</c> if the status changed.</returns>
    public bool MarkOfflineIfStale(DateTimeOffset cutoff)
    {
        if (Status == NodeStatus.Offline || LastHeartbeatAt >= cutoff)
        {
            return false;
        }

        Status = NodeStatus.Offline;
        return true;
    }

    public void Drain() => Status = NodeStatus.Draining;

    public void Undrain()
    {
        if (Status == NodeStatus.Draining)
        {
            Status = NodeStatus.Online;
        }
    }

    private void MarkSeen(DateTimeOffset now)
    {
        LastHeartbeatAt = now;
        if (Status != NodeStatus.Draining)
        {
            Status = NodeStatus.Online;
        }
    }

    private void ApplyHostInfo(NodeHostInfo host)
    {
        OperatingSystem = host.OperatingSystem;
        Architecture = host.Architecture;
        AgentVersion = host.AgentVersion;
        GatewayUrl = host.GatewayUrl;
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
