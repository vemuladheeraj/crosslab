namespace CrossLab.Domain.Nodes;

/// <summary>Facts about the host machine reported by the node agent.</summary>
public sealed record NodeHostInfo(
    string OperatingSystem,
    string Architecture,
    string AgentVersion,
    int CpuCount,
    long MemoryMb,
    IReadOnlyCollection<string> Capabilities,
    string? GatewayUrl = null,
    IReadOnlyCollection<string>? GatewayPins = null);

/// <summary>Current load of the host. Values a node cannot measure are null.</summary>
public sealed record NodeUsage(double? CpuPercent, long? MemoryUsedMb, long? DiskFreeMb);

/// <summary>A single-use code that lets one agent join an organization.</summary>
public sealed class NodePairingCode
{
    private NodePairingCode() => CodeHash = string.Empty;

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; }

    public string CodeHash { get; private set; }

    public Guid? CreatedBy { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public DateTimeOffset? UsedAt { get; private set; }

    public Guid? UsedByNodeId { get; private set; }

    /// <summary>Optimistic concurrency token: two agents cannot both redeem one code.</summary>
    public int Version { get; private set; }

    public static NodePairingCode Create(Guid organizationId, string codeHash, Guid? createdBy, TimeSpan lifetime, DateTimeOffset now) =>
        new()
        {
            Id = Guid.NewGuid(),
            OrganizationId = organizationId,
            CodeHash = codeHash,
            CreatedBy = createdBy,
            CreatedAt = now,
            ExpiresAt = now + lifetime,
        };

    public bool IsUsable(DateTimeOffset now) => UsedAt is null && now < ExpiresAt;

    public void Use(Guid nodeId, DateTimeOffset now)
    {
        UsedAt = now;
        UsedByNodeId = nodeId;
        Version++;
    }
}
