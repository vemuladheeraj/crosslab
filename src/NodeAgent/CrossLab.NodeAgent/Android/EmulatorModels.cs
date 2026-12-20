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
    PortInUse,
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

/// <param name="unexpected">True if the process ended without CrossLab asking it to.</param>
public sealed class EmulatorStateChangedEventArgs(EmulatorInstance instance, bool unexpected) : EventArgs
{
    public EmulatorInstance Instance { get; } = instance;

    public bool Unexpected { get; } = unexpected;
}

public enum EmulatorRecoveryOutcome
{
    /// <summary>No process has the recorded id any more.</summary>
    AlreadyExited,

    /// <summary>The recorded process was proven to be ours and was stopped.</summary>
    Terminated,

    /// <summary>The process with the recorded id cannot be proven to be ours. It is left alone.</summary>
    OwnershipUnverified,

    /// <summary>The process is ours but did not stop. Recovery is tried again later.</summary>
    StillRunning,
}

public sealed record EmulatorRecoveryResult(Guid InstanceId, string AvdName, int? ConsolePort, EmulatorRecoveryOutcome Outcome);

/// <summary>Starts, tracks, and safely stops CrossLab-launched Android emulator processes.</summary>
public interface IEmulatorProcessService
{
    /// <summary>Raised after every process state change. Handlers must return quickly and must not start or stop emulators.</summary>
    event EventHandler<EmulatorStateChangedEventArgs>? StateChanged;

    Task<EmulatorStartResult> StartAsync(EmulatorLaunchOptions options, CancellationToken cancellationToken);

    /// <summary>
    /// Stops only an exact emulator process launched by CrossLab (verified by InstanceId, PID, and start time).
    /// External/unrelated processes and user-owned AVDs running outside CrossLab are never terminated.
    /// </summary>
    Task<EmulatorStopResult> StopAsync(Guid instanceId, CancellationToken cancellationToken);

    EmulatorInstance? Find(Guid instanceId);

    IReadOnlyList<EmulatorInstance> List();

    /// <summary>Deals with emulators recorded by an earlier run of the agent. Safe to repeat.</summary>
    Task<IReadOnlyList<EmulatorRecoveryResult>> RecoverOrphansAsync(CancellationToken cancellationToken);
}
