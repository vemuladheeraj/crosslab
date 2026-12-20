namespace CrossLab.NodeAgent.Android;

/// <summary>What ADB says about one emulator.</summary>
public enum AndroidDeviceState
{
    Unknown,

    /// <summary>ADB has not listed the device yet.</summary>
    NotRegistered,
    Offline,
    Unauthorized,
    Online,

    /// <summary>The device was online before and is no longer listed.</summary>
    Disconnected,

    /// <summary>ADB itself failed, so nothing is known about the device.</summary>
    CommandFailed,
}

/// <summary>
/// How far a managed emulator has come. Separate from <see cref="EmulatorProcessState"/>: a process can be
/// running while Android is still booting. Allowed moves are defined in <see cref="EmulatorLifecycle"/>.
/// </summary>
public enum EmulatorLifecycleState
{
    Created,
    Starting,
    WaitingForDevice,
    Booting,
    Ready,
    Unhealthy,
    Stopping,
    Stopped,
    Failed,
    TimedOut,
}

public enum EmulatorReadinessCode
{
    InstanceNotFound,
    NotOwned,
    SerialUnknown,
    AdbNotFound,
    AdbCommandFailed,
    AdbCommandTimedOut,
    DeviceNotRegistered,
    DeviceOffline,
    DeviceUnauthorized,
    DeviceDisconnected,

    /// <summary>The serial answers, but for a different AVD than the one CrossLab launched.</summary>
    DeviceMismatch,
    BootIncomplete,
    PackageManagerUnavailable,
    SystemServiceUnavailable,
    BootTimedOut,
    ProcessStartFailed,
    ProcessExited,
    Stopped,
}

/// <param name="Detail">Optional tool output, shortened and with local paths replaced.</param>
/// <param name="IsTransient">True if the condition may pass by itself; false if the emulator is given up.</param>
public sealed record EmulatorReadinessDiagnostic(
    EmulatorReadinessCode Code,
    string Message,
    EmulatorLifecycleState State,
    string? AdbSerial,
    DateTimeOffset At,
    bool IsTransient,
    string? Detail = null);

public sealed record EmulatorHealth(
    Guid InstanceId,
    string AvdName,
    string? AdbSerial,
    EmulatorLifecycleState State,
    AndroidDeviceState DeviceState,
    DateTimeOffset? ReadyAt,
    DateTimeOffset? LastCheckedAt,
    IReadOnlyList<EmulatorReadinessDiagnostic> Diagnostics);

/// <param name="Health">Null if the instance is unknown or not owned by CrossLab.</param>
public sealed record EmulatorReadinessResult(EmulatorHealth? Health, IReadOnlyList<EmulatorReadinessDiagnostic> Diagnostics)
{
    public bool IsReady => Health?.State == EmulatorLifecycleState.Ready;
}

/// <summary>Waits for Android to boot in emulators launched by CrossLab, then watches their health.</summary>
public interface IEmulatorReadinessService
{
    /// <summary>
    /// Waits until Android accepts commands, the boot timeout passes, or the emulator stops. Never stops the
    /// emulator itself. Failures are returned; only cancellation throws, after which waiting may be resumed.
    /// </summary>
    Task<EmulatorReadinessResult> WaitForReadyAsync(Guid instanceId, CancellationToken cancellationToken);

    EmulatorHealth? Find(Guid instanceId);
}

internal static class EmulatorLifecycle
{
    private static readonly EmulatorLifecycleState[] Ending =
        [EmulatorLifecycleState.Stopping, EmulatorLifecycleState.Stopped, EmulatorLifecycleState.Failed, EmulatorLifecycleState.TimedOut];

    private static readonly Dictionary<EmulatorLifecycleState, EmulatorLifecycleState[]> Transitions = new()
    {
        [EmulatorLifecycleState.Created] = [EmulatorLifecycleState.Starting, .. Ending],
        [EmulatorLifecycleState.Starting] = [EmulatorLifecycleState.WaitingForDevice, .. Ending],
        [EmulatorLifecycleState.WaitingForDevice] = [EmulatorLifecycleState.Booting, .. Ending],

        // ADB can lose the device while Android boots.
        [EmulatorLifecycleState.Booting] = [EmulatorLifecycleState.WaitingForDevice, EmulatorLifecycleState.Ready, .. Ending],
        [EmulatorLifecycleState.Ready] =
            [EmulatorLifecycleState.Unhealthy, EmulatorLifecycleState.Stopping, EmulatorLifecycleState.Stopped, EmulatorLifecycleState.Failed],
        [EmulatorLifecycleState.Unhealthy] =
            [EmulatorLifecycleState.Ready, EmulatorLifecycleState.Stopping, EmulatorLifecycleState.Stopped, EmulatorLifecycleState.Failed],
        [EmulatorLifecycleState.Stopping] = [EmulatorLifecycleState.Stopped, EmulatorLifecycleState.Failed],

        // Given up, but the process may still be there to stop.
        [EmulatorLifecycleState.Failed] = [EmulatorLifecycleState.Stopping, EmulatorLifecycleState.Stopped],
        [EmulatorLifecycleState.TimedOut] = [EmulatorLifecycleState.Stopping, EmulatorLifecycleState.Stopped],
        [EmulatorLifecycleState.Stopped] = [],
    };

    public static bool CanMove(EmulatorLifecycleState from, EmulatorLifecycleState to) => Transitions[from].Contains(to);
}
