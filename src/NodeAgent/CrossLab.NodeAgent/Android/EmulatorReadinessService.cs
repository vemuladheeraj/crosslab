using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Microsoft.Extensions.Options;

namespace CrossLab.NodeAgent.Android;

/// <summary>
/// Follows each managed emulator from process start to a booted Android, then checks it periodically until it
/// stops. Only reads: it never starts, restarts or stops an emulator.
/// </summary>
public sealed partial class EmulatorReadinessService : IEmulatorReadinessService, IAsyncDisposable
{
    /// <summary>Consecutive failures of ADB itself before an emulator counts as unhealthy.</summary>
    internal const int AdbFailureThreshold = 3;

    internal static readonly TimeSpan BootPollInterval = TimeSpan.FromSeconds(2);

    private readonly IEmulatorProcessService _processes;
    private readonly IAndroidDeviceService _devices;
    private readonly TimeProvider _clock;
    private readonly ILogger<EmulatorReadinessService> _logger;
    private readonly TimeSpan _bootTimeout;
    private readonly TimeSpan _healthInterval;
    private readonly ConcurrentDictionary<Guid, Tracker> _trackers = new();
    private volatile bool _disposed;

    public EmulatorReadinessService(
        IEmulatorProcessService processes,
        IAndroidDeviceService devices,
        IOptions<AndroidOptions> options,
        TimeProvider clock,
        ILogger<EmulatorReadinessService> logger)
    {
        ArgumentNullException.ThrowIfNull(processes);
        ArgumentNullException.ThrowIfNull(options);
        _processes = processes;
        _devices = devices;
        _clock = clock;
        _logger = logger;
        _bootTimeout = TimeSpan.FromSeconds(Math.Clamp(options.Value.EmulatorBootTimeoutSeconds, 30, 900));
        _healthInterval = TimeSpan.FromSeconds(Math.Clamp(options.Value.HealthCheckIntervalSeconds, 5, 300));
        _processes.StateChanged += OnProcessStateChanged;
    }

    public EmulatorHealth? Find(Guid instanceId) =>
        _trackers.TryGetValue(instanceId, out var tracker) ? tracker.ToHealth() : null;

    public async Task<EmulatorReadinessResult> WaitForReadyAsync(Guid instanceId, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        if (_processes.Find(instanceId) is not { } instance)
        {
            return Refused(EmulatorReadinessCode.InstanceNotFound, "Unknown emulator instance.");
        }

        if (instance.ProcessOwnership != EmulatorProcessOwnership.CrossLabLaunched)
        {
            return Refused(EmulatorReadinessCode.NotOwned, "CrossLab does not own this emulator process.");
        }

        var tracker = Track(instance);
        tracker.TryMove(EmulatorLifecycleState.Starting);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, tracker.Ended);
        try
        {
            // Several callers may wait for the same emulator; the first one does the work.
            await tracker.Gate.WaitAsync(linked.Token).ConfigureAwait(false);
            try
            {
                await BootAsync(tracker, linked.Token).ConfigureAwait(false);
            }
            finally
            {
                tracker.Gate.Release();
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException) when (tracker.Ended.IsCancellationRequested)
        {
            // The emulator ended or this service is shutting down. An ending that was a failure is already recorded.
            if (tracker.State is not (EmulatorLifecycleState.Failed or EmulatorLifecycleState.TimedOut))
            {
                tracker.Record(EmulatorReadinessCode.Stopped, "Waiting ended because the emulator is being stopped.");
            }
        }

        var health = tracker.ToHealth();
        return new EmulatorReadinessResult(health, health.State == EmulatorLifecycleState.Ready ? [] : health.Diagnostics);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _processes.StateChanged -= OnProcessStateChanged;
        foreach (var tracker in _trackers.Values)
        {
            tracker.End();
        }

        foreach (var tracker in _trackers.Values)
        {
            // Holding the gate means no wait is running that could still start a monitor.
            await tracker.Gate.WaitAsync().ConfigureAwait(false);
            tracker.Gate.Release();
            await tracker.Monitor.ConfigureAwait(false);
        }
    }

    /// <summary>The health-monitoring task of an instance; used by tests.</summary>
    internal Task MonitorOf(Guid instanceId) => _trackers[instanceId].Monitor;

    private async Task BootAsync(Tracker tracker, CancellationToken cancellationToken)
    {
        if (tracker.State is not (EmulatorLifecycleState.Starting or EmulatorLifecycleState.WaitingForDevice or EmulatorLifecycleState.Booting))
        {
            return;
        }

        if (tracker.Serial is not { } serial)
        {
            tracker.Fail(EmulatorReadinessCode.SerialUnknown, "The emulator's console port is unknown, so it cannot be identified in ADB.");
            return;
        }

        tracker.TryMove(EmulatorLifecycleState.WaitingForDevice);
        using var deadline = new CancellationTokenSource(_bootTimeout, _clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
        try
        {
            while (IsProcessAlive(tracker))
            {
                var check = await _devices.CheckReadyAsync(serial, tracker.AvdName, linked.Token).ConfigureAwait(false);
                tracker.Observe(check.DeviceState);
                tracker.TryMove(check.DeviceState == AndroidDeviceState.Online
                    ? EmulatorLifecycleState.Booting
                    : EmulatorLifecycleState.WaitingForDevice);

                if (check.Passed)
                {
                    // The serial answered; make sure our process is still the one behind it.
                    if (IsProcessAlive(tracker) && tracker.TryMove(EmulatorLifecycleState.Ready))
                    {
                        LogReady(tracker.InstanceId, serial);
                        tracker.Monitor = Task.Run(() => MonitorAsync(tracker, serial, tracker.Ended), CancellationToken.None);
                    }

                    return;
                }

                if (!check.IsTransient)
                {
                    tracker.Fail(check.Problem!.Value, check.Message, check.Detail);
                    LogFailed(tracker.InstanceId, check.Problem.Value);
                    return;
                }

                tracker.RecordProblem(check);
                await Task.Delay(BootPollInterval, _clock, linked.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            var seconds = _bootTimeout.TotalSeconds.ToString("0", CultureInfo.InvariantCulture);
            var last = tracker.LastMessage is { } message ? $" Last problem: {message}" : string.Empty;
            tracker.Fail(
                EmulatorReadinessCode.BootTimedOut,
                $"Android was not ready within {seconds} seconds.{last}",
                state: EmulatorLifecycleState.TimedOut);
            LogFailed(tracker.InstanceId, EmulatorReadinessCode.BootTimedOut);
        }
    }

    private async Task MonitorAsync(Tracker tracker, string serial, CancellationToken cancellationToken)
    {
        var adbFailures = 0;
        while (true)
        {
            try
            {
                await Task.Delay(_healthInterval, _clock, cancellationToken).ConfigureAwait(false);
                if (!IsProcessAlive(tracker))
                {
                    return;
                }

                // One cheap query while healthy. Recovery needs the full set: Android may have rebooted.
                var recovering = tracker.State == EmulatorLifecycleState.Unhealthy;
                var check = recovering
                    ? await _devices.CheckReadyAsync(serial, tracker.AvdName, cancellationToken).ConfigureAwait(false)
                    : await _devices.CheckOnlineAsync(serial, cancellationToken).ConfigureAwait(false);
                tracker.Observe(check.DeviceState);

                if (check.Passed)
                {
                    adbFailures = 0;
                    if (recovering && tracker.TryMove(EmulatorLifecycleState.Ready))
                    {
                        LogRecovered(tracker.InstanceId, serial);
                    }
                }
                else if (check.Problem == EmulatorReadinessCode.DeviceMismatch)
                {
                    tracker.Fail(check.Problem.Value, check.Message, check.Detail);
                    LogFailed(tracker.InstanceId, check.Problem.Value);
                    return;
                }
                else if (check.DeviceState != AndroidDeviceState.CommandFailed || ++adbFailures >= AdbFailureThreshold)
                {
                    if (tracker.TryMove(EmulatorLifecycleState.Unhealthy))
                    {
                        LogUnhealthy(tracker.InstanceId, serial, check.Problem!.Value);
                    }

                    tracker.RecordProblem(check);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // A fault in one check must not silently end monitoring.
                LogCheckFailed(ex, tracker.InstanceId);
            }
        }
    }

    /// <summary>Records the failure if the process is gone. Normally the exit event has done so already.</summary>
    private bool IsProcessAlive(Tracker tracker)
    {
        if (_processes.Find(tracker.InstanceId) is { State: EmulatorProcessState.Starting or EmulatorProcessState.Running })
        {
            return true;
        }

        if (tracker.State != EmulatorLifecycleState.Stopping)
        {
            tracker.Fail(EmulatorReadinessCode.ProcessExited, "The emulator process is no longer running.");
        }

        return false;
    }

    private void OnProcessStateChanged(object? sender, EmulatorStateChangedEventArgs e)
    {
        var tracker = Track(e.Instance);
        switch (e.Instance.State)
        {
            case EmulatorProcessState.Starting:
                tracker.TryMove(EmulatorLifecycleState.Starting);
                return;
            case EmulatorProcessState.Running:
                return;
            case EmulatorProcessState.Stopping:
                tracker.TryMove(EmulatorLifecycleState.Stopping);
                break;
            case EmulatorProcessState.Stopped when !e.Unexpected:
                tracker.TryMove(EmulatorLifecycleState.Stopped);
                break;
            case EmulatorProcessState.TimedOut:
                tracker.Fail(
                    EmulatorReadinessCode.ProcessStartFailed, "The emulator process did not start in time.",
                    state: EmulatorLifecycleState.TimedOut);
                break;
            case EmulatorProcessState.Failed:
                tracker.Fail(EmulatorReadinessCode.ProcessStartFailed, "The emulator process failed to start.");
                break;
            default:
                var code = e.Instance.ExitCode?.ToString(CultureInfo.InvariantCulture) ?? "unknown";
                tracker.Fail(EmulatorReadinessCode.ProcessExited, $"The emulator process exited unexpectedly with code {code}.");
                LogFailed(tracker.InstanceId, EmulatorReadinessCode.ProcessExited);
                break;
        }

        tracker.End();
    }

    private Tracker Track(EmulatorInstance instance)
    {
        var tracker = _trackers.GetOrAdd(instance.InstanceId, _ => new Tracker(instance, _clock));
        if (_disposed)
        {
            // Added too late for DisposeAsync to see.
            tracker.End();
        }

        return tracker;
    }

    private EmulatorReadinessResult Refused(EmulatorReadinessCode code, string message) =>
        new(null, [new EmulatorReadinessDiagnostic(code, message, EmulatorLifecycleState.Failed, null, _clock.GetUtcNow(), false)]);

    [SuppressMessage(
        "Design", "CA1001:Types that own disposable fields should be disposable",
        Justification = "The token source and gate hold no timer or handle, and disposing them would race with callers still leaving.")]
    private sealed class Tracker(EmulatorInstance instance, TimeProvider clock)
    {
        private const int MaxDiagnostics = 50;

        private readonly Lock _sync = new();
        private readonly Queue<EmulatorReadinessDiagnostic> _diagnostics = new();
        private readonly CancellationTokenSource _ended = new();
        private EmulatorLifecycleState _state = EmulatorLifecycleState.Created;
        private AndroidDeviceState _deviceState = AndroidDeviceState.Unknown;
        private EmulatorReadinessDiagnostic? _last;
        private bool _seenOnline;
        private DateTimeOffset? _readyAt;
        private DateTimeOffset? _checkedAt;

        public Guid InstanceId { get; } = instance.InstanceId;

        public string AvdName { get; } = instance.AvdName;

        /// <summary>ADB derives an emulator's serial from its console port, which the process service chose.</summary>
        public string? Serial { get; } = instance.ConsolePort is { } port
            ? $"emulator-{port.ToString(CultureInfo.InvariantCulture)}"
            : null;

        public SemaphoreSlim Gate { get; } = new(1, 1);

        public Task Monitor { get; set; } = Task.CompletedTask;

        /// <summary>Cancelled once the emulator stops, so nothing keeps polling it.</summary>
        public CancellationToken Ended => _ended.Token;

        public EmulatorLifecycleState State
        {
            get
            {
                lock (_sync)
                {
                    return _state;
                }
            }
        }

        public string? LastMessage
        {
            get
            {
                lock (_sync)
                {
                    return _last?.Message;
                }
            }
        }

        /// <summary>Callbacks run on other threads: the caller may hold the process service's lock.</summary>
        public void End() => _ = _ended.CancelAsync();

        /// <returns>False, changing nothing, if the move is not allowed.</returns>
        public bool TryMove(EmulatorLifecycleState next)
        {
            lock (_sync)
            {
                return MoveCore(next);
            }
        }

        public void Fail(
            EmulatorReadinessCode code,
            string message,
            string? detail = null,
            EmulatorLifecycleState state = EmulatorLifecycleState.Failed)
        {
            lock (_sync)
            {
                if (MoveCore(state))
                {
                    RecordCore(code, message, detail, isTransient: false);
                }
            }
        }

        public void Observe(AndroidDeviceState state)
        {
            lock (_sync)
            {
                _seenOnline |= state == AndroidDeviceState.Online;
                _deviceState = state == AndroidDeviceState.NotRegistered && _seenOnline ? AndroidDeviceState.Disconnected : state;
                _checkedAt = clock.GetUtcNow();
            }
        }

        public void RecordProblem(AndroidDeviceCheck check)
        {
            lock (_sync)
            {
                if (check.Problem == EmulatorReadinessCode.DeviceNotRegistered && _seenOnline)
                {
                    RecordCore(EmulatorReadinessCode.DeviceDisconnected, "ADB no longer lists the emulator.", check.Detail, isTransient: true);
                }
                else if (check.Problem is { } code)
                {
                    RecordCore(code, check.Message, check.Detail, check.IsTransient);
                }
            }
        }

        public void Record(EmulatorReadinessCode code, string message)
        {
            lock (_sync)
            {
                RecordCore(code, message, null, isTransient: false);
            }
        }

        public EmulatorHealth ToHealth()
        {
            lock (_sync)
            {
                return new EmulatorHealth(InstanceId, AvdName, Serial, _state, _deviceState, _readyAt, _checkedAt, [.. _diagnostics]);
            }
        }

        private bool MoveCore(EmulatorLifecycleState next)
        {
            if (!EmulatorLifecycle.CanMove(_state, next))
            {
                return false;
            }

            _state = next;
            if (next == EmulatorLifecycleState.Ready)
            {
                _readyAt ??= clock.GetUtcNow();
                _last = null;
            }

            return true;
        }

        private void RecordCore(EmulatorReadinessCode code, string message, string? detail, bool isTransient)
        {
            // Polling repeats the same problem many times; keep only changes.
            if (_last is { } last && last.Code == code && last.Message == message && last.State == _state)
            {
                return;
            }

            _last = new EmulatorReadinessDiagnostic(code, message, _state, Serial, clock.GetUtcNow(), isTransient, detail);
            _diagnostics.Enqueue(_last);
            if (_diagnostics.Count > MaxDiagnostics)
            {
                _diagnostics.Dequeue();
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Emulator {InstanceId} is ready as {AdbSerial}")]
    private partial void LogReady(Guid instanceId, string adbSerial);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Emulator {InstanceId} ({AdbSerial}) is unhealthy: {Code}")]
    private partial void LogUnhealthy(Guid instanceId, string adbSerial, EmulatorReadinessCode code);

    [LoggerMessage(Level = LogLevel.Information, Message = "Emulator {InstanceId} ({AdbSerial}) recovered")]
    private partial void LogRecovered(Guid instanceId, string adbSerial);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Emulator {InstanceId} failed: {Code}")]
    private partial void LogFailed(Guid instanceId, EmulatorReadinessCode code);

    [LoggerMessage(Level = LogLevel.Warning, Message = "A health check of emulator {InstanceId} failed unexpectedly")]
    private partial void LogCheckFailed(Exception exception, Guid instanceId);
}
