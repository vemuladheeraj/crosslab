namespace CrossLab.NodeAgent.Android;

public enum EmulatorDisplayMode
{
    Headless,
    Visible,
}

public enum EmulatorGraphicsMode
{
    Auto,
    Host,
    SwiftShaderIndirect,
    AngleIndirect,
    Guest,
    Off,
}

public enum EmulatorSnapshotMode
{
    Default,
    NoSnapshot,
    LoadOnly,
    SaveOnly,
}

public enum EmulatorProcessState
{
    Starting,
    Running,
    Stopping,
    Stopped,
    Failed,
    Crashed,
    TimedOut,
}

/// <summary>Ownership of a running emulator process — deliberately separate from <see cref="AvdOwnership"/>.</summary>
public enum EmulatorProcessOwnership
{
    CrossLabLaunched,
    External,
}

public enum EmulatorErrorCode
{
    Disabled,
    InvalidConfiguration,
    UnsupportedOption,
    SdkNotFound,
    AvdHomeNotFound,
    EmulatorNotFound,
    AvdNotFound,
    AvdNotReady,
    AlreadyRunning,
    ProcessStartFailed,
    ProcessExitedEarly,
    TimedOut,
    NotFound,
    ExternalProcessNotOwned,
    OwnershipMismatch,
    StopFailed,
}

public sealed record EmulatorDiagnostic(EmulatorErrorCode Code, string Message, string? Detail = null);

public sealed record EmulatorNetworkConfig(
    string? Delay = null,
    string? Speed = null,
    string? HttpProxy = null,
    string? DnsServer = null);

public sealed record EmulatorLaunchOptions(
    string AvdName,
    EmulatorDisplayMode DisplayMode = EmulatorDisplayMode.Headless,
    int? ConsolePort = null,
    int? CpuCores = null,
    int? MemoryMb = null,
    int? ScreenWidth = null,
    int? ScreenHeight = null,
    int? ScreenDensity = null,
    EmulatorGraphicsMode GraphicsMode = EmulatorGraphicsMode.Auto,
    EmulatorSnapshotMode SnapshotMode = EmulatorSnapshotMode.NoSnapshot,
    EmulatorNetworkConfig? Network = null,
    IReadOnlyList<string>? AdditionalArgs = null);

/// <summary>
/// Persisted metadata identifying an emulator process launched by CrossLab.
/// Combines InstanceId, PID, and start time so PID reuse can never cause killing an unrelated process.
/// </summary>
public sealed record EmulatorProcessRecord(
    Guid InstanceId,
    string AvdName,
    AvdOwnership AvdOwnership,
    EmulatorProcessOwnership ProcessOwnership,
    int ProcessId,
    DateTimeOffset? ProcessStartTimeUtc,
    int? ConsolePort,
    DateTimeOffset LaunchedAt);

public sealed record EmulatorInstance(
    Guid InstanceId,
    string AvdName,
    AvdOwnership AvdOwnership,
    EmulatorProcessOwnership ProcessOwnership,
    int? ProcessId,
    DateTimeOffset? ProcessStartTimeUtc,
    int? ConsolePort,
    EmulatorDisplayMode DisplayMode,
    EmulatorProcessState State,
    DateTimeOffset StartedAt,
    DateTimeOffset? StoppedAt,
    int? ExitCode,
    IReadOnlyList<EmulatorDiagnostic> Diagnostics,
    IReadOnlyList<string> RecentStdout,
    IReadOnlyList<string> RecentStderr);

public sealed record EmulatorStartResult(EmulatorInstance? Instance, IReadOnlyList<EmulatorDiagnostic> Diagnostics)
{
    public bool Succeeded => Instance is not null && Instance.State == EmulatorProcessState.Running;
}

public sealed record EmulatorStopResult(bool Stopped, EmulatorInstance? Instance, IReadOnlyList<EmulatorDiagnostic> Diagnostics);

/// <summary>Starts, tracks, and safely stops CrossLab-launched Android emulator processes.</summary>
public interface IEmulatorProcessService
{
    Task<EmulatorStartResult> StartAsync(EmulatorLaunchOptions options, CancellationToken cancellationToken);

    /// <summary>
    /// Stops only an exact emulator process launched by CrossLab (verified by InstanceId, PID, and start time).
    /// External/unrelated processes and user-owned AVDs running outside CrossLab are never terminated.
    /// </summary>
    Task<EmulatorStopResult> StopAsync(Guid instanceId, CancellationToken cancellationToken);

    EmulatorInstance? Find(Guid instanceId);

    IReadOnlyList<EmulatorInstance> List();
}
