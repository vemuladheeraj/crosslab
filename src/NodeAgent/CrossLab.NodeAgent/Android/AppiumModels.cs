namespace CrossLab.NodeAgent.Android;

public enum AppiumServerState
{
    Stopped,
    Starting,
    Ready,
    Unhealthy,
    Stopping,
    Failed,
    TimedOut,
}

public enum AppiumErrorCode
{
    Disabled,
    InvalidConfiguration,
    NodeNotFound,
    AppiumNotFound,
    DriverMissing,
    DriverIncompatible,
    PortInUse,
    ProcessStartFailed,
    ProcessExitedEarly,
    StartupTimedOut,
    StatusUnreachable,
    NotFound,
    ExternalProcessNotOwned,
    OwnershipMismatch,
    StopFailed,
}

public sealed record AppiumDiagnostic(
    AppiumErrorCode Code,
    string Message,
    string? Detail = null);

public sealed record AppiumDriverInfo(
    string Name,
    CapabilityCheckResult Check,
    string? Version = null,
    string? CompatibleAppiumRange = null,
    bool? IsCompatible = null);

public sealed record AppiumLaunchTarget(
    string FileName,
    IReadOnlyList<string> PrefixArguments,
    string SourceKind);

public sealed record AppiumDiscoveryReport(
    DateTimeOffset CheckedAt,
    bool Enabled,
    CapabilityCheckResult NodeJs,
    string? NodeVersion,
    CapabilityCheckResult Npm,
    CapabilityCheckResult Appium,
    string? AppiumVersion,
    AppiumDriverInfo UiAutomator2,
    AppiumLaunchTarget? LaunchTarget)
{
    public bool IsServerAvailable =>
        Enabled
        && NodeJs.State == AndroidCapabilityState.Available
        && Appium.State == AndroidCapabilityState.Available
        && LaunchTarget is not null;

    public bool IsDriverReady => UiAutomator2.Check.State == AndroidCapabilityState.Available;

    public bool CanStartServer => IsServerAvailable && IsDriverReady;

    /// <summary>
    /// Privacy-safe capability tags for the control plane. Never emits paths, usernames, or env vars.
    /// Returns empty when Appium is disabled.
    /// </summary>
    public IReadOnlyList<string> ToCapabilityTags(bool serverRunning)
    {
        if (!Enabled)
        {
            return [];
        }

        List<string> tags =
        [
            "android:appium:enabled",
            $"android:appium:server:{Appium.State.ToString().ToLowerInvariant()}",
            $"android:appium:driver:uiautomator2:{UiAutomator2.Check.State.ToString().ToLowerInvariant()}",
        ];

        if (serverRunning)
        {
            tags.Add("android:appium:server:running");
        }

        return tags;
    }
}

public sealed record AppiumProcessRecord(
    Guid InstanceId,
    int ProcessId,
    DateTimeOffset? ProcessStartTimeUtc,
    string Host,
    int Port,
    DateTimeOffset LaunchedAt);

public sealed record AppiumServerInstance(
    Guid InstanceId,
    int? ProcessId,
    DateTimeOffset? ProcessStartTimeUtc,
    string Host,
    int Port,
    AppiumServerState State,
    bool IsOwnedByCrossLab,
    DateTimeOffset StartedAt,
    DateTimeOffset? ReadyAt,
    DateTimeOffset? StoppedAt,
    int? ExitCode,
    IReadOnlyList<AppiumDiagnostic> Diagnostics,
    IReadOnlyList<string> RecentStdout,
    IReadOnlyList<string> RecentStderr);

public sealed record AppiumStartResult(
    AppiumServerInstance? Instance,
    IReadOnlyList<AppiumDiagnostic> Diagnostics)
{
    public bool Succeeded => Instance is { State: AppiumServerState.Ready } && Diagnostics.Count == 0;
}

public sealed record AppiumStopResult(
    bool Stopped,
    AppiumServerInstance? Instance,
    IReadOnlyList<AppiumDiagnostic> Diagnostics);

public sealed record AppiumStatusResult(
    bool Reachable,
    bool Ready,
    string? BuildVersion = null,
    string? Error = null);

public enum AppiumRecoveryOutcome
{
    AlreadyExited,
    Terminated,
    OwnershipUnverified,
    StillRunning,
}

public sealed record AppiumRecoveryResult(
    Guid InstanceId,
    int Port,
    AppiumRecoveryOutcome Outcome);

public interface IAppiumDiscoveryService
{
    Task<AppiumDiscoveryReport> DiscoverAsync(CancellationToken cancellationToken);
}

public interface IAppiumStatusProbe
{
    Task<AppiumStatusResult> CheckAsync(string host, int port, TimeSpan timeout, CancellationToken cancellationToken);
}

public interface IAppiumProcessStore
{
    AppiumProcessRecord? Load();

    void Save(AppiumProcessRecord? record);
}

public interface IAppiumServerService
{
    AppiumServerInstance? Current { get; }

    bool IsRunning { get; }

    event EventHandler<AppiumServerState>? StateChanged;

    Task<AppiumStartResult> StartAsync(AppiumDiscoveryReport? discovery, CancellationToken cancellationToken);

    Task<AppiumStopResult> StopAsync(CancellationToken cancellationToken);

    Task<AppiumRecoveryResult?> RecoverOrphanAsync(CancellationToken cancellationToken);
}
