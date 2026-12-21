namespace CrossLab.Contracts.Nodes;

/// <summary>Sent by a node agent to join the control plane.</summary>
/// <param name="GatewayCertificates">SHA-256 fingerprints (hex) of the certificates the node's HTTPS gateway may present.</param>
public sealed record RegisterNodeRequest(
    string Name,
    string OperatingSystem,
    string Architecture,
    string AgentVersion,
    int CpuCount,
    long MemoryMb,
    IReadOnlyList<string> Capabilities,
    string? GatewayUrl = null,
    IReadOnlyList<string>? GatewayCertificates = null);

/// <summary>
/// Returned once on registration. <see cref="NodeSecret"/> is shown only here; the agent must store it
/// and send it as a bearer token on every heartbeat.
/// </summary>
public sealed record RegisterNodeResponse(
    Guid NodeId,
    string NodeSecret,
    int HeartbeatIntervalSeconds);

/// <summary>Periodic liveness report from a node agent.</summary>
/// <param name="GatewayCertificates">SHA-256 fingerprints (hex) of the certificates the node's HTTPS gateway may present.</param>
public sealed record NodeHeartbeatRequest(
    string OperatingSystem,
    string Architecture,
    string AgentVersion,
    int CpuCount,
    long MemoryMb,
    IReadOnlyList<string> Capabilities,
    string? GatewayUrl = null,
    double? CpuPercent = null,
    long? MemoryUsedMb = null,
    long? DiskFreeMb = null,
    IReadOnlyList<string>? GatewayCertificates = null);

/// <param name="RotateSecret">The agent should fetch a new secret from <see cref="ApiRoutes.NodeSecret"/> and replace its gateway certificate.</param>
public sealed record NodeHeartbeatResponse(
    string Status,
    int HeartbeatIntervalSeconds,
    bool RotateSecret = false);

/// <summary>A replacement secret. The old one works until the node first uses this one.</summary>
public sealed record RotateNodeSecretResponse(string NodeSecret);

/// <summary>Shown once. The code works for one agent.</summary>
public sealed record PairingCodeDto(string Code, DateTimeOffset ExpiresAt);

/// <param name="MaxSessions">Null leaves CPU and memory as the only limits.</param>
/// <param name="IsShared">Lets other organizations run sessions here. Only an administrator of the installation may change it.</param>
public sealed record UpdateNodeRequest(int? MaxSessions = null, bool? IsShared = null);

/// <summary>Read model of a node for the dashboard and API consumers.</summary>
/// <param name="Transport">How the control plane reaches the node: PinnedTls, Tls or Http. Null without a session gateway.</param>
public sealed record NodeDto(
    Guid Id,
    string Name,
    string Status,
    string OperatingSystem,
    string Architecture,
    string AgentVersion,
    int CpuCount,
    long MemoryMb,
    IReadOnlyList<string> Capabilities,
    DateTimeOffset RegisteredAt,
    DateTimeOffset LastHeartbeatAt,
    double? CpuPercent = null,
    long? MemoryUsedMb = null,
    long? DiskFreeMb = null,
    int ActiveSessions = 0,
    double ReservedCpu = 0,
    long ReservedMemoryMb = 0,
    int? MaxSessions = null,
    bool IsShared = false,
    DateTimeOffset? SecretRotatedAt = null,
    bool RotationPending = false,
    string? Transport = null);
