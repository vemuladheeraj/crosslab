using Microsoft.Extensions.Options;

namespace CrossLab.NodeAgent.Android;

/// <summary>Holds the latest discovered Android host capabilities independently of browser runtimes.</summary>
public sealed partial class AndroidCapabilities(
    IAndroidHostDiscovery discovery,
    IOptions<AndroidOptions> options,
    ILogger<AndroidCapabilities> logger,
    IAvdProfileService? avds = null,
    IAppiumDiscoveryService? appium = null)
{
    private readonly Lock _sync = new();
    private readonly TaskCompletionSource _firstRefresh = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile AndroidHostReport? _current;
    private volatile AppiumDiscoveryReport? _appiumReport;
    private bool _appiumServerRunning;
    private volatile IReadOnlyList<string> _tags = [];

    public AndroidHostReport? CurrentReport => _current;

    public AppiumDiscoveryReport? CurrentAppiumReport => _appiumReport;

    public IReadOnlyList<string> CurrentTags => _tags;

    /// <summary>Completes once the initial discovery attempt finishes (or when Android is disabled).</summary>
    public Task InitialRefreshCompleted => options.Value.Enabled ? _firstRefresh.Task : Task.CompletedTask;

    public void SetAppiumServerRunning(bool running)
    {
        lock (_sync)
        {
            _appiumServerRunning = running;
            RebuildTagsLocked();
        }
    }

    public async Task RefreshAsync(CancellationToken cancellationToken)
    {
        if (!options.Value.Enabled)
        {
            lock (_sync)
            {
                _current = null;
                _appiumReport = null;
                _appiumServerRunning = false;
                _tags = [];
            }

            _firstRefresh.TrySetResult();
            return;
        }

        try
        {
            var report = await discovery.DiscoverAsync(cancellationToken).ConfigureAwait(false);
            AppiumDiscoveryReport? appiumReport = null;
            if (appium is not null && options.Value.Appium.Enabled)
            {
                appiumReport = await appium.DiscoverAsync(cancellationToken).ConfigureAwait(false);
            }

            var avdTags = AvdTags(report, cancellationToken).ToList();
            lock (_sync)
            {
                _current = report;
                _appiumReport = appiumReport;
                _lastAvdTags = avdTags;
                RebuildTagsLocked();
            }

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

            if (appiumReport is not null)
            {
                LogAppiumDiscovered(
                    appiumReport.NodeJs.State,
                    appiumReport.Npm.State,
                    appiumReport.Appium.State,
                    appiumReport.UiAutomator2.Check.State,
                    _appiumServerRunning);
            }
        }
        finally
        {
            _firstRefresh.TrySetResult();
        }
    }

    private IReadOnlyList<string> _lastAvdTags = [];

    private void RebuildTagsLocked()
    {
        if (_current is null)
        {
            _tags = [];
            return;
        }

        var appiumTags = _appiumReport?.ToCapabilityTags(_appiumServerRunning) ?? [];
        _tags = [.. _current.ToCapabilityTags(), .. _lastAvdTags, .. appiumTags];
    }

    /// <summary>The control plane accepts at most 64 capabilities per node, so the other tags need room too.</summary>
    private const int MaxAvdTags = 32;

    /// <summary>Names the AVDs that sessions may use, so the control plane can place them.</summary>
    private IEnumerable<string> AvdTags(AndroidHostReport report, CancellationToken cancellationToken) =>
        avds is null || !report.IsReadyForAndroidSessions
            ? []
            : avds.GetInventory(cancellationToken).Profiles
                .Where(p => p.State == AvdProfileState.Ready
                    && (p.Ownership == AvdOwnership.CrossLab || options.Value.AllowUserAvdSessions))
                .Take(MaxAvdTags)
                .Select(p => $"android:avd:{p.Name}");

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

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Appium discovery: node={Node} npm={Npm} appium={Appium} uiautomator2={Driver} running={Running}")]
    private partial void LogAppiumDiscovered(
        AndroidCapabilityState node,
        AndroidCapabilityState npm,
        AndroidCapabilityState appium,
        AndroidCapabilityState driver,
        bool running);
}
