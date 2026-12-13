using System.Reflection;
using System.Runtime.InteropServices;
using CrossLab.Contracts.Nodes;
using Microsoft.Extensions.Options;

namespace CrossLab.NodeAgent.Host;

/// <summary>Collects facts about the machine the agent runs on.</summary>
public sealed class HostInfoProvider(IOptions<AgentOptions> options)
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
        Capabilities());

    public NodeHeartbeatRequest BuildHeartbeat() => new(
        RuntimeInformation.OSDescription,
        RuntimeInformation.OSArchitecture.ToString(),
        AgentVersion,
        Environment.ProcessorCount,
        TotalMemoryMb(),
        Capabilities());

    private static long TotalMemoryMb() => GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (1024 * 1024);

    private List<string> Capabilities()
    {
        // Phase 1: only the OS family is detected automatically. Browser, Docker and Android
        // detection arrive with the runtime providers in later phases.
        var os = OperatingSystem.IsWindows() ? "os:windows"
            : OperatingSystem.IsLinux() ? "os:linux"
            : OperatingSystem.IsMacOS() ? "os:macos"
            : "os:other";
        return [os, .. options.Value.Capabilities];
    }
}
