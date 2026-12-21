using System.Reflection;
using System.Runtime.InteropServices;
using CrossLab.Contracts.Nodes;
using CrossLab.NodeAgent.Android;
using CrossLab.NodeAgent.Gateway;
using CrossLab.NodeAgent.Runtime;
using Microsoft.Extensions.Options;

namespace CrossLab.NodeAgent.Host;

/// <summary>Collects facts about the machine the agent runs on.</summary>
public sealed class HostInfoProvider(
    IOptions<AgentOptions> options,
    IOptions<GatewayOptions> gateway,
    RuntimeCapabilities runtime,
    HostUsage usage,
    AndroidCapabilities? android = null,
    GatewayCertificate? certificate = null)
{
    public static readonly string AgentVersion =
        typeof(HostInfoProvider).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0]
        ?? "0.0.0";

    public string NodeName =>
        string.IsNullOrWhiteSpace(options.Value.NodeName) ? Environment.MachineName : options.Value.NodeName.Trim();

    public RegisterNodeRequest BuildRegistration() => new(
        NodeName,
        RuntimeInformation.OSDescription,
        RuntimeInformation.OSArchitecture.ToString(),
        AgentVersion,
        Environment.ProcessorCount,
        TotalMemoryMb(),
        Capabilities(),
        GatewayUrl(),
        certificate?.Fingerprints);

    public NodeHeartbeatRequest BuildHeartbeat() => new(
        RuntimeInformation.OSDescription,
        RuntimeInformation.OSArchitecture.ToString(),
        AgentVersion,
        Environment.ProcessorCount,
        TotalMemoryMb(),
        Capabilities(),
        GatewayUrl(),
        usage.CpuPercent(),
        HostUsage.MemoryUsedMb(),
        usage.DiskFreeMb(),
        certificate?.Fingerprints);

    private static long TotalMemoryMb() => GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (1024 * 1024);

    /// <summary>Only advertised when this node can actually host browser or Android sessions.</summary>
    private string? GatewayUrl() =>
        runtime.Current.Count > 0
        || android?.CurrentReport is { IsRuntimeAvailable: true }
        || android?.CurrentAppiumReport is { Enabled: true }
            ? gateway.Value.EffectiveUrl
            : null;

    private List<string> Capabilities()
    {
        var os = OperatingSystem.IsWindows() ? "os:windows"
            : OperatingSystem.IsLinux() ? "os:linux"
            : OperatingSystem.IsMacOS() ? "os:macos"
            : "os:other";
        return [os, .. runtime.Current, .. android?.CurrentTags ?? [], .. options.Value.Capabilities];
    }
}
