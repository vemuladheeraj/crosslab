namespace CrossLab.Contracts.Nodes;

/// <summary>Sent by a node agent to join the control plane.</summary>
public sealed record RegisterNodeRequest(
    string Name,
    string OperatingSystem,
    string Architecture,
    string AgentVersion,
    int CpuCount,
    long MemoryMb,
    IReadOnlyList<string> Capabilities,
    string? GatewayUrl = null);

/// <summary>
/// Returned once on registration. <see cref="NodeSecret"/> is shown only here; the agent must store it
/// and send it as a bearer token on every heartbeat.
/// </summary>
public sealed record RegisterNodeResponse(
    Guid NodeId,
    string NodeSecret,
    int HeartbeatIntervalSeconds);

/// <summary>Periodic liveness report from a node agent.</summary>
public sealed record NodeHeartbeatRequest(
    string OperatingSystem,
    string Architecture,
    string AgentVersion,
    int CpuCount,
    long MemoryMb,
    IReadOnlyList<string> Capabilities,
    string? GatewayUrl = null);

public sealed record NodeHeartbeatResponse(
    string Status,
    int HeartbeatIntervalSeconds);

/// <summary>Read model of a node for the dashboard and API consumers.</summary>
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
    DateTimeOffset LastHeartbeatAt);
