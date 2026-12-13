namespace CrossLab.Domain.Nodes;

/// <summary>Facts about the host machine reported by the node agent.</summary>
public sealed record NodeHostInfo(
    string OperatingSystem,
    string Architecture,
    string AgentVersion,
    int CpuCount,
    long MemoryMb,
    IReadOnlyCollection<string> Capabilities,
    string? GatewayUrl = null);
