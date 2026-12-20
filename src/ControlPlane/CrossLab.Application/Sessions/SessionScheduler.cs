using CrossLab.Domain.Nodes;
using CrossLab.Domain.Sessions;

namespace CrossLab.Application.Sessions;

/// <summary>Chooses a node for a session from reported capabilities and unreserved resources.</summary>
public static class SessionScheduler
{
    public static string CapabilityFor(string browser) => $"browser:{browser}";

    public static string CapabilityFor(string browser, SessionEngine engine) =>
        engine == SessionEngine.Playwright ? $"playwright:{browser}" : CapabilityFor(browser);

    /// <summary>The node could run this browser if it were idle.</summary>
    public static bool IsCompatible(ExecutionNode node, string browser, double cpu, int memoryMb) =>
        IsCompatible(node, browser, SessionEngine.Selenium, cpu, memoryMb);

    /// <summary>The node could run this browser and engine if it were idle.</summary>
    public static bool IsCompatible(ExecutionNode node, string browser, SessionEngine engine, double cpu, int memoryMb)
    {
        ArgumentNullException.ThrowIfNull(node);
        return node.Status == NodeStatus.Online
            && node.GatewayUrl is not null
            && node.Capabilities.Contains(CapabilityFor(browser, engine))
            && node.CpuCount >= cpu
            && node.MemoryMb >= memoryMb;
    }

    public static string AvdCapability(string avdName)
    {
        ArgumentNullException.ThrowIfNull(avdName);
        // Nodes' capability tags are stored in lower case.
#pragma warning disable CA1308
        return $"android:avd:{avdName.ToLowerInvariant()}";
#pragma warning restore CA1308
    }

    /// <summary>The node could run this AVD if it were idle. Android sessions need no gateway.</summary>
    public static bool IsAndroidCompatible(ExecutionNode node, string avdName, double cpu, int memoryMb)
    {
        ArgumentNullException.ThrowIfNull(node);
        return node.Status == NodeStatus.Online
            && node.Capabilities.Contains("android:ready")
            && node.Capabilities.Contains(AvdCapability(avdName))
            && node.CpuCount >= cpu
            && node.MemoryMb >= memoryMb;
    }

    /// <summary>Picks the compatible node with the most free memory, or null if all are full.</summary>
    public static ExecutionNode? SelectNode(
        BrowserSession session,
        IEnumerable<ExecutionNode> nodes,
        IReadOnlyCollection<BrowserSession> openSessions)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(nodes);
        ArgumentNullException.ThrowIfNull(openSessions);

        return nodes
            .Where(n => session.Engine == SessionEngine.Android
                ? IsAndroidCompatible(n, session.AvdName!, session.CpuLimit, session.MemoryMb)
                    // One emulator per AVD on a node, held until the node confirms removal.
                    && !openSessions.Any(s => s.NodeId == n.Id && s.HoldsNodeResources
                        && string.Equals(s.AvdName, session.AvdName, StringComparison.OrdinalIgnoreCase))
                : IsCompatible(n, session.Browser, session.Engine, session.CpuLimit, session.MemoryMb))
            .Select(n =>
            {
                var held = openSessions.Where(s => s.NodeId == n.Id && s.HoldsNodeResources).ToList();
                return (Node: n, FreeCpu: n.CpuCount - held.Sum(s => s.CpuLimit), FreeMemory: n.MemoryMb - held.Sum(s => (long)s.MemoryMb));
            })
            .Where(c => c.FreeCpu >= session.CpuLimit && c.FreeMemory >= session.MemoryMb)
            .OrderByDescending(c => c.FreeMemory)
            .ThenBy(c => c.Node.Name, StringComparer.Ordinal)
            .Select(c => c.Node)
            .FirstOrDefault();
    }
}
