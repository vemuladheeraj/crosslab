using CrossLab.Contracts.Sessions;
using CrossLab.Domain.Nodes;
using CrossLab.Domain.Reservations;
using CrossLab.Domain.Sessions;

namespace CrossLab.Application.Sessions;

/// <summary>Where a session can run now, or why it has to wait.</summary>
public sealed record Placement(ExecutionNode? Node, string Reason);

/// <summary>Chooses a node for a session from reported capabilities, reservations and unreserved resources.</summary>
public static class SessionScheduler
{
    /// <summary>A node this short of disk space cannot pull images or record evidence reliably.</summary>
    public const long MinDiskFreeMb = 1024;

    private const double BusyCpuPercent = 90;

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
        return IsHealthy(node)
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

    /// <summary>The node starts Appium with its first Android session, so it need not be running yet.</summary>
    public static bool OffersAppium(ExecutionNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        return node.Capabilities.Contains("android:appium:enabled")
            && (node.Capabilities.Contains("android:appium:server:available") || node.Capabilities.Contains("android:appium:server:running"));
    }

    /// <summary>The node could run this AVD if it were idle. Android sessions need no gateway.</summary>
    public static bool IsAndroidCompatible(ExecutionNode node, string avdName, double cpu, int memoryMb)
    {
        ArgumentNullException.ThrowIfNull(node);
        return IsHealthy(node)
            && node.Capabilities.Contains("android:ready")
            && node.Capabilities.Contains(AvdCapability(avdName))
            && node.CpuCount >= cpu
            && node.MemoryMb >= memoryMb;
    }

    public static bool IsHealthy(ExecutionNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        return node.Status == NodeStatus.Online && node.DiskFreeMb is null or >= MinDiskFreeMb;
    }

    /// <summary>Picks the compatible node with the most free memory, or null if all are full.</summary>
    public static ExecutionNode? SelectNode(
        BrowserSession session,
        IEnumerable<ExecutionNode> nodes,
        IReadOnlyCollection<BrowserSession> openSessions) =>
        Place(session, nodes, openSessions, [], DateTimeOffset.MinValue).Node;

    /// <param name="reservations">Open reservations. A session may not run into one of another project.</param>
    public static Placement Place(
        BrowserSession session,
        IEnumerable<ExecutionNode> nodes,
        IReadOnlyCollection<BrowserSession> openSessions,
        IReadOnlyCollection<Reservation> reservations,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(nodes);
        ArgumentNullException.ThrowIfNull(openSessions);
        ArgumentNullException.ThrowIfNull(reservations);

        var compatible = nodes
            .Where(n => n.OrganizationId == session.OrganizationId || n.IsShared)
            .Where(n => session.Engine == SessionEngine.Android
                ? IsAndroidCompatible(n, session.AvdName!, session.CpuLimit, session.MemoryMb)
                : IsCompatible(n, session.Browser, session.Engine, session.CpuLimit, session.MemoryMb))
            // An older agent would start the browser without the settings and say nothing.
            .Where(n => session.Settings is null || n.Capabilities.Contains(SessionSettingsRules.Capability))
            .ToList();
        if (compatible.Count == 0)
        {
            return new Placement(null, "No compatible node is online.");
        }

        var allowed = compatible
            .Where(n => !reservations.Any(r => r.Blocks(n.Id, session.AvdName, session.ProjectId ?? Guid.Empty, now, session.ExpiresAt)))
            .ToList();
        if (allowed.Count == 0)
        {
            return new Placement(null, "Every compatible node is reserved for another project.");
        }

        var selected = allowed
            .Select(n =>
            {
                var held = openSessions.Where(s => s.NodeId == n.Id && s.HoldsNodeResources).ToList();
                return (
                    Node: n,
                    Held: held,
                    FreeCpu: n.CpuCount - held.Sum(s => s.CpuLimit),
                    FreeMemory: n.MemoryMb - held.Sum(s => (long)s.MemoryMb));
            })
            .Where(c => c.FreeCpu >= session.CpuLimit && c.FreeMemory >= session.MemoryMb)
            .Where(c => c.Node.MaxSessions is not { } max || c.Held.Count < max)
            // One emulator per AVD on a node, held until the node confirms removal.
            .Where(c => session.Engine != SessionEngine.Android
                || !c.Held.Any(s => string.Equals(s.AvdName, session.AvdName, StringComparison.OrdinalIgnoreCase)))
            // Measured load only breaks ties: it lags behind, while reserved resources are exact.
            .OrderBy(c => c.Node.CpuPercent >= BusyCpuPercent)
            .ThenByDescending(c => c.FreeMemory)
            .ThenBy(c => c.Node.Name, StringComparer.Ordinal)
            .Select(c => c.Node)
            .FirstOrDefault();
        return new Placement(selected, selected is null ? "No compatible node had free capacity in time." : string.Empty);
    }

    /// <summary>
    /// Whose turn it is: the organization, then the project, then the person with the fewest running sessions goes
    /// first, so a large batch from one of them cannot starve the others. After that the oldest request wins.
    /// </summary>
    public static BrowserSession NextInLine(IReadOnlyCollection<BrowserSession> waiting, IReadOnlyCollection<BrowserSession> open)
    {
        ArgumentNullException.ThrowIfNull(waiting);
        return waiting
            .OrderBy(w => open.Count(s => Runs(s) && s.OrganizationId == w.OrganizationId))
            .ThenBy(w => open.Count(s => Runs(s) && s.ProjectId == w.ProjectId))
            .ThenBy(w => open.Count(s => Runs(s) && s.OwnerUserId == w.OwnerUserId))
            .ThenBy(w => w.CreatedAt)
            .First();
    }

    /// <summary>Counts toward concurrency limits. Warm sessions do not: they are stopped when somebody needs their place.</summary>
    public static bool Runs(BrowserSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return session is { NodeId: not null, IsTerminal: false, IsWarm: false };
    }
}
