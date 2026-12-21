using System.Globalization;
using CrossLab.Application.Abstractions;
using CrossLab.Application.Identity;
using CrossLab.Application.Nodes;
using CrossLab.Application.Sessions;
using CrossLab.Contracts.Nodes;
using CrossLab.Contracts.Operations;
using CrossLab.Contracts.Sessions;

namespace CrossLab.Application.Operations;

/// <summary>
/// Turns what nodes report and what the control plane sees into checks with advice. Texts name settings and
/// commands but never contain secrets, addresses or file paths of the host.
/// </summary>
public sealed class DiagnosticsService(
    NodeAdminService nodes, SessionService sessions, IInstallationProbe installation, ExtensionCatalogue extensions,
    AccessContext access, TimeProvider clock)
{
    /// <summary>Everybody who may see nodes gets their checks; the installation's own are for its administrator.</summary>
    public async Task<DiagnosticsDto> CheckAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        List<DiagnosticCheckDto> checks = [];
        if (access.IsPlatformAdmin)
        {
            checks.AddRange(await installation.CheckAsync(cancellationToken).ConfigureAwait(false));
            checks.AddRange(extensions.List().Select(e => e.Status == "Active"
                ? new DiagnosticCheckDto("extension", "Extensions", e.Id, DiagnosticStatus.Ok, "Loaded.")
                : new DiagnosticCheckDto(
                    "extension", "Extensions", e.Id, DiagnosticStatus.Warning,
                    $"Not loaded: {string.Join(" ", e.Problems)}", "Correct the manifest and restart the API.")));
        }

        var active = (await nodes.ListAsync(cancellationToken).ConfigureAwait(false)).Where(n => n.Status != "Revoked").ToList();
        checks.AddRange(active.SelectMany(n => CheckNode(n, now)));

        // Includes nodes that other organizations share, which are not listed above.
        var environments = await sessions.ListEnvironmentsAsync(cancellationToken).ConfigureAwait(false);
        var missing = environments.Where(e => !e.Available).Select(e => e.Id).ToList();
        if (active.Count == 0 && missing.Count == environments.Count)
        {
            checks.Add(new DiagnosticCheckDto(
                "nodes.none", "Nodes", null, DiagnosticStatus.Error, "No node is connected, so no session can start.",
                "Create a pairing code on the Fleet page or with 'crosslab nodes pair', then start an agent with it."));
        }
        else if (missing.Count == 0)
        {
            checks.Add(new DiagnosticCheckDto(
                "environments", "Environments", null, DiagnosticStatus.Ok, $"All {environments.Count} browser environments can run now."));
        }
        else
        {
            checks.Add(new DiagnosticCheckDto(
                "environments", "Environments", null, missing.Count == environments.Count ? DiagnosticStatus.Error : DiagnosticStatus.Warning,
                $"No online node can run: {string.Join(", ", missing)}.",
                "Check that Docker runs on a node and that the node has enough CPU and memory for the environment."));
        }

        return new DiagnosticsDto(Worst(checks), ProductVersion.Text, now, checks);
    }

    public static string Worst(IReadOnlyCollection<DiagnosticCheckDto> checks) =>
        checks.Any(c => c.Status == DiagnosticStatus.Error) ? DiagnosticStatus.Error
        : checks.Any(c => c.Status == DiagnosticStatus.Warning) ? DiagnosticStatus.Warning
        : DiagnosticStatus.Ok;

    public static IReadOnlyList<DiagnosticCheckDto> CheckNode(NodeDto node, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(node);
        var report = new NodeReport(node);
        if (node.Status == "Offline")
        {
            // Everything else it reported is out of date.
            report.Error("node.heartbeat", "Nodes", $"Offline. Last heard from {Ago(now - node.LastHeartbeatAt)} ago.",
                "Check that the agent runs and can reach the control plane's address; its log says why a connection fails.");
            return report.Checks;
        }

        CheckAgent(node, report);
        CheckResources(node, report);
        CheckGateway(node, report);
        CheckBrowsers(node, report);
        CheckAndroid(report);
        return report.Checks;
    }

    private static void CheckAgent(NodeDto node, NodeReport report)
    {
        if (node.Status == "Online")
        {
            report.Ok("node.heartbeat", "Nodes", "Online.");
        }
        else
        {
            report.Warn("node.heartbeat", "Nodes", $"{node.Status}: it takes no new sessions.", "Resume it on the Fleet page when the work on it is done.");
        }

        if (ProductVersion.Parse(node.AgentVersion) is { } agent
            && (agent.Major, agent.Minor) != (ProductVersion.Current.Major, ProductVersion.Current.Minor))
        {
            report.Warn("node.version", "Nodes", $"Runs agent {node.AgentVersion} with control plane {ProductVersion.Text}.",
                "Update the agent to the control plane's version.");
        }

        if (node.RotationPending)
        {
            report.Warn("node.rotation", "Nodes", "Has not picked up its new secret yet.",
                "It does so with its next heartbeat. If this stays, restart the agent.");
        }
    }

    private static void CheckResources(NodeDto node, NodeReport report)
    {
        switch (node.DiskFreeMb)
        {
            case null:
                report.Warn("node.disk", "Resources", "Free disk space is unknown.");
                break;
            case < SessionScheduler.MinDiskFreeMb:
                report.Error("node.disk", "Resources", $"Only {Gb(node.DiskFreeMb.Value)} of disk is free; it gets no sessions.",
                    "Free disk space, for example unused images with 'docker image prune'.");
                break;
            case < 5 * 1024:
                report.Warn("node.disk", "Resources", $"Only {Gb(node.DiskFreeMb.Value)} of disk is free.",
                    "Free disk space before images can no longer be pulled.");
                break;
            default:
                report.Ok("node.disk", "Resources", $"{Gb(node.DiskFreeMb.Value)} of disk is free.");
                break;
        }

        if (node.MemoryUsedMb is { } used && node.MemoryMb > 0 && used > node.MemoryMb * 0.9)
        {
            report.Warn("node.memory", "Resources", $"Uses {Gb(used)} of {Gb(node.MemoryMb)} memory.",
                "Limit its sessions on the Fleet page, or stop other programs on it.");
        }
        else
        {
            report.Ok("node.memory", "Resources", $"{Gb(node.MemoryMb)} of memory.");
        }
    }

    private static void CheckGateway(NodeDto node, NodeReport report)
    {
        if (report.Has("problem:tls-required"))
        {
            report.Error("node.gateway", "Gateway", "Its session gateway has no TLS, which this installation requires.",
                "Set Agent:Gateway:ListenUrl and Agent:Gateway:AdvertisedUrl to https on the node.");
        }
        else if (node.Transport is null)
        {
            report.Warn("node.gateway", "Gateway", "It offers no session gateway, so tests cannot reach browsers on it.",
                "Set Agent:Gateway:AdvertisedUrl to an address that the control plane can reach.");
        }
        else if (node.Transport == "Http")
        {
            report.Warn("node.gateway", "Gateway", "Session traffic to this node is not encrypted.",
                "Use https in Agent:Gateway:ListenUrl and Agent:Gateway:AdvertisedUrl.");
        }
        else
        {
            report.Ok("node.gateway", "Gateway", node.Transport == "PinnedTls" ? "Encrypted, certificate pinned." : "Encrypted.");
        }
    }

    private static void CheckBrowsers(NodeDto node, NodeReport report)
    {
        var browsers = node.Capabilities.Count(c =>
            c.StartsWith("browser:", StringComparison.Ordinal) || c.StartsWith("playwright:", StringComparison.Ordinal));
        if (browsers > 0)
        {
            report.Ok("node.browsers", "Browsers", $"Docker works; {browsers} browser runtimes.");
            if (!report.Has(SessionSettingsRules.Capability))
            {
                report.Warn("node.settings", "Browsers", "Its agent does not support screen, locale and time zone settings.", "Update the agent.");
            }
        }
        else if (report.Has("android:ready"))
        {
            report.Off("node.browsers", "Browsers", "This node runs no browsers.");
        }
        else
        {
            report.Error("node.browsers", "Browsers", "It offers no browsers.",
                "Start Docker with Linux containers on the node (Engine 28 or newer with the egress proxy) and check that the agent may use it.");
        }
    }

    private static readonly (string Tag, string What, string Action)[] AndroidParts =
    [
        ("android:adb:available", "adb", "Install platform-tools with sdkmanager."),
        ("android:emulator:available", "the emulator", "Install the emulator package with sdkmanager."),
        ("android:system-images:available", "a system image", "Install a system image with sdkmanager."),
        ("android:avds:available", "a virtual device", "Create one with avdmanager; see the Android guide."),
        ("android:virtualization:available", "hardware virtualization",
            "Turn it on in the BIOS; on Linux also give the agent's user access to /dev/kvm."),
    ];

    private static void CheckAndroid(NodeReport report)
    {
        // An agent without Android reports no tag at all.
        if (!report.Has("android:sdk:available") && !report.Has("android:ready"))
        {
            report.Off("node.android", "Android", "Android is not set up on this node.");
            return;
        }

        var missing = AndroidParts.Where(p => !report.Has(p.Tag)).ToList();
        if (report.Has("android:ready"))
        {
            report.Ok("node.android", "Android", "The SDK, emulator and virtual devices are ready.");
        }
        else if (missing.Count > 0)
        {
            report.Error("node.android", "Android", $"Missing: {string.Join(", ", missing.Select(m => m.What))}.",
                string.Join(" ", missing.Select(m => m.Action)));
        }
        else
        {
            report.Error("node.android", "Android", "The SDK is there, but emulators cannot start.", "See the agent's log for the reason.");
        }

        if (!report.Has("android:appium:enabled"))
        {
            report.Off("node.appium", "Appium", "Appium is turned off on this node.");
        }
        else if (!report.Has("android:appium:server:available") && !report.Has("android:appium:server:running"))
        {
            report.Error("node.appium", "Appium", "Appium was not found or has an unsupported version.",
                "Install Node.js and Appium as described in the Appium guide.");
        }
        else if (!report.Has("android:appium:driver:uiautomator2:available"))
        {
            report.Error("node.appium", "Appium", "The UiAutomator2 driver is missing or has an unsupported version.",
                "Run 'appium driver install uiautomator2' as the agent's user.");
        }
        else
        {
            report.Ok("node.appium", "Appium", "Appium and its UiAutomator2 driver are installed.");
        }
    }

    private sealed class NodeReport(NodeDto node)
    {
        public List<DiagnosticCheckDto> Checks { get; } = [];

        public bool Has(string capability) => node.Capabilities.Contains(capability, StringComparer.OrdinalIgnoreCase);

        public void Ok(string id, string area, string summary) => Add(id, area, DiagnosticStatus.Ok, summary, null);

        public void Off(string id, string area, string summary) => Add(id, area, DiagnosticStatus.Off, summary, null);

        public void Warn(string id, string area, string summary, string? action = null) => Add(id, area, DiagnosticStatus.Warning, summary, action);

        public void Error(string id, string area, string summary, string action) => Add(id, area, DiagnosticStatus.Error, summary, action);

        private void Add(string id, string area, string status, string summary, string? action) =>
            Checks.Add(new DiagnosticCheckDto(id, area, node.Name, status, summary, action));
    }

    private static string Gb(long mb) => (mb / 1024.0).ToString("0.#", CultureInfo.InvariantCulture) + " GB";

    private static string Ago(TimeSpan span) =>
        span.TotalMinutes < 1 ? "less than a minute"
        : span.TotalHours < 1 ? $"{(int)span.TotalMinutes} min"
        : span.TotalDays < 2 ? $"{(int)span.TotalHours} h"
        : $"{(int)span.TotalDays} days";
}
