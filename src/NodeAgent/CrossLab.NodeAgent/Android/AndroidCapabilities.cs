using Microsoft.Extensions.Options;

namespace CrossLab.NodeAgent.Android;

/// <summary>Holds the latest discovered Android host capabilities independently of browser runtimes.</summary>
public sealed partial class AndroidCapabilities(
    IAndroidHostDiscovery discovery,
    IOptions<AndroidOptions> options,
    ILogger<AndroidCapabilities> logger)
{
    private volatile AndroidHostReport? _current;
    private volatile IReadOnlyList<string> _tags = [];

    public AndroidHostReport? CurrentReport => _current;

    public IReadOnlyList<string> CurrentTags => _tags;

    public async Task RefreshAsync(CancellationToken cancellationToken)
    {
        if (!options.Value.Enabled)
        {
            _current = null;
            _tags = [];
            return;
        }

        var report = await discovery.DiscoverAsync(cancellationToken).ConfigureAwait(false);
        _current = report;
        _tags = report.ToCapabilityTags();

        LogDiscovered(
            report.Sdk.State,
            report.Adb.State,
            report.AdbServer.State,
            report.Emulator.State,
            report.PlatformIds.Count,
            report.SystemImageIds.Count,
            report.AvdNames.Count,
            report.Virtualization.State,
            report.VirtualizationStatus,
            report.IsReadyForAndroidSessions);
    }

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Android discovery: sdk={Sdk} adb={Adb} adbServer={AdbServer} emulator={Emulator} platforms={Platforms} systemImages={SystemImages} avds={Avds} virtualization={Virtualization} ({VirtualizationStatus}) ready={Ready}")]
    private partial void LogDiscovered(
        AndroidCapabilityState sdk,
        AndroidCapabilityState adb,
        AndroidCapabilityState adbServer,
        AndroidCapabilityState emulator,
        int platforms,
        int systemImages,
        int avds,
        AndroidCapabilityState virtualization,
        VirtualizationStatus virtualizationStatus,
        bool ready);
}
