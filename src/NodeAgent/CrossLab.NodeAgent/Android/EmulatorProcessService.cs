using System.Collections.Concurrent;
using System.ComponentModel;
using Microsoft.Extensions.Options;

namespace CrossLab.NodeAgent.Android;

/// <summary>
/// Launches, tracks, and safely stops CrossLab-launched Android emulator processes.
/// Process ownership is tracked independently of AVD ownership (persisted with InstanceId, PID, and start time).
/// Boot readiness and health are the job of <see cref="EmulatorReadinessService"/>.
/// </summary>
public sealed partial class EmulatorProcessService : IEmulatorProcessService, IDisposable
{
    private static readonly TimeSpan StartTimeTolerance = TimeSpan.FromSeconds(2);

    private readonly IAndroidHostEnvironment _environment;
    private readonly IProcessRunner _runner;
    private readonly IAvdProfileService _avds;
    private readonly IEmulatorProcessLauncher _launcher;
    private readonly IEmulatorProcessStore _store;
    private readonly AndroidOptions _options;
    private readonly AndroidSdkLocator _locator;
    private readonly AndroidPathRedactor _redactor;
    private readonly TimeProvider _clock;
    private readonly ILogger<EmulatorProcessService> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ConcurrentDictionary<Guid, TrackedInstance> _instances = new();
    private readonly StringComparer _nameComparer;
    private readonly IHostProcessTable _processes;

    /// <summary>Records left by an earlier run of the agent whose processes are not yet accounted for.</summary>
    private readonly ConcurrentDictionary<Guid, EmulatorProcessRecord> _orphans = new();

    public EmulatorProcessService(
        IAndroidHostEnvironment environment,
        IProcessRunner runner,
        IAvdProfileService avds,
        IEmulatorProcessLauncher launcher,
        IEmulatorProcessStore store,
        IOptions<AndroidOptions> options,
        TimeProvider clock,
        ILogger<EmulatorProcessService> logger,
        IHostProcessTable? processes = null)
    {
        _processes = processes ?? new HostProcessTable();
        _environment = environment;
        _runner = runner;
        _avds = avds;
        _launcher = launcher;
        _store = store;
        _options = options.Value;
        _locator = new AndroidSdkLocator(environment, runner, _options);
        _redactor = new AndroidPathRedactor(_locator, environment);
        _clock = clock;
        _logger = logger;
        _nameComparer = environment.IsWindows ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

        LoadPersistedRecords();
    }

    public event EventHandler<EmulatorStateChangedEventArgs>? StateChanged;

    public async Task<EmulatorStartResult> StartAsync(EmulatorLaunchOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!_options.Enabled)
        {
            return new EmulatorStartResult(null, [new EmulatorDiagnostic(EmulatorErrorCode.Disabled, "Android support is disabled (Agent:Android:Enabled).")]);
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await StartCoreAsync(options, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<EmulatorStopResult> StopAsync(Guid instanceId, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!_instances.TryGetValue(instanceId, out var tracked))
            {
                return new EmulatorStopResult(false, null, [new EmulatorDiagnostic(EmulatorErrorCode.NotFound, "Unknown emulator instance.")]);
            }

            if (tracked.ProcessOwnership != EmulatorProcessOwnership.CrossLabLaunched || tracked.Process is null)
            {
                return new EmulatorStopResult(
                    false,
                    tracked.ToSnapshot(),
                    [new EmulatorDiagnostic(EmulatorErrorCode.ExternalProcessNotOwned, "CrossLab will not stop an emulator process it did not launch.")]);
            }

            if (!VerifyProcessIdentity(tracked))
            {
                return new EmulatorStopResult(
                    false,
                    tracked.ToSnapshot(),
                    [new EmulatorDiagnostic(EmulatorErrorCode.OwnershipMismatch, "Process identity (PID/start time) no longer matches the CrossLab-launched record.")]);
            }

            if (tracked.State is EmulatorProcessState.Stopped or EmulatorProcessState.Failed or EmulatorProcessState.Crashed or EmulatorProcessState.TimedOut)
            {
                return new EmulatorStopResult(true, tracked.ToSnapshot(), []);
            }

            tracked.MarkStopping();
            RaiseStateChanged(tracked);
            var grace = TimeSpan.FromSeconds(Math.Clamp(_options.EmulatorStopGraceSeconds, 1, 60));
            try
            {
                await tracked.Process.TerminateAsync(grace).ConfigureAwait(false);
                if (!tracked.Process.HasExited)
                {
                    var stuck = new EmulatorDiagnostic(EmulatorErrorCode.StopFailed, "The emulator process did not exit in time.");
                    tracked.AddDiagnostic(stuck);
                    return new EmulatorStopResult(false, tracked.ToSnapshot(), [stuck]);
                }

                tracked.MarkExited(EmulatorProcessState.Stopped, tracked.Process.ExitCode, _clock.GetUtcNow());
                RaiseStateChanged(tracked);
                PersistActiveRecords();
                LogStopped(tracked.InstanceId, tracked.AvdName, tracked.ProcessId);
                return new EmulatorStopResult(true, tracked.ToSnapshot(), []);
            }
            catch (Exception ex)
            {
                var diagnostic = new EmulatorDiagnostic(EmulatorErrorCode.StopFailed, "Failed to stop the emulator process.", Redact(ex.Message));
                tracked.AddDiagnostic(diagnostic);
                return new EmulatorStopResult(false, tracked.ToSnapshot(), [diagnostic]);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public EmulatorInstance? Find(Guid instanceId) =>
        _instances.TryGetValue(instanceId, out var tracked) ? tracked.ToSnapshot() : null;

    public IReadOnlyList<EmulatorInstance> List() =>
        [.. _instances.Values.Select(t => t.ToSnapshot()).OrderByDescending(i => i.StartedAt)];

    public void Dispose()
    {
        foreach (var tracked in _instances.Values)
        {
            tracked.Dispose();
        }

        _gate.Dispose();
    }

    private async Task<EmulatorStartResult> StartCoreAsync(EmulatorLaunchOptions options, CancellationToken cancellationToken)
    {
        var (args, errors) = EmulatorArgumentBuilder.ValidateAndBuild(options, _environment);
        if (errors.Count > 0)
        {
            return new EmulatorStartResult(null, errors);
        }

        if (_locator.ResolveSdkRoot() is not { } sdkRoot)
        {
            return Fail(EmulatorErrorCode.SdkNotFound, "Android SDK root was not found. Set Agent:Android:SdkRoot, ANDROID_SDK_ROOT, or ANDROID_HOME.");
        }

        if (_locator.ResolveAvdHome() is not { } avdHome)
        {
            return Fail(EmulatorErrorCode.AvdHomeNotFound, "The AVD home could not be determined. Set ANDROID_AVD_HOME.");
        }

        var probeTimeout = TimeSpan.FromSeconds(Math.Clamp(_options.ProbeTimeoutSeconds, 1, 60));
        if (await _locator.ResolveExecutableAsync(sdkRoot, "emulator", "emulator", probeTimeout, cancellationToken).ConfigureAwait(false) is not { } emulatorPath)
        {
            return Fail(EmulatorErrorCode.EmulatorNotFound, "Android Emulator executable was not found.");
        }

        var inventory = _avds.GetInventory(cancellationToken);
        var avd = inventory.Profiles.FirstOrDefault(p => _nameComparer.Equals(p.Name, options.AvdName));
        if (avd is null)
        {
            return Fail(EmulatorErrorCode.AvdNotFound, $"AVD '{options.AvdName}' was not found.");
        }

        if (avd.State != AvdProfileState.Ready)
        {
            return Fail(EmulatorErrorCode.AvdNotReady, $"AVD '{avd.Name}' is {avd.State}: {avd.Problem ?? "cannot launch."}");
        }

        if (_instances.Values.Any(t => _nameComparer.Equals(t.AvdName, avd.Name) && t.IsActive)
            || _orphans.Values.Any(r => _nameComparer.Equals(r.AvdName, avd.Name)))
        {
            return Fail(EmulatorErrorCode.AlreadyRunning, $"AVD '{avd.Name}' is already running.");
        }

        if (await FindFreePortAsync(options.ConsolePort, cancellationToken).ConfigureAwait(false) is not { } consolePort)
        {
            return Fail(
                EmulatorErrorCode.PortInUse,
                options.ConsolePort is { } requested ? $"Console port {requested} is already in use." : "No emulator console port is free.");
        }

        // Always explicit: the port decides the ADB serial, which must be known to be ours.
        (args, _) = EmulatorArgumentBuilder.ValidateAndBuild(options with { ConsolePort = consolePort }, _environment);

        var env = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["ANDROID_SDK_ROOT"] = sdkRoot,
            ["ANDROID_AVD_HOME"] = avdHome,
        };

        var instanceId = Guid.NewGuid();
        var now = _clock.GetUtcNow();
        var tracked = new TrackedInstance(
            instanceId, avd.Name, avd.Ownership, EmulatorProcessOwnership.CrossLabLaunched,
            consolePort, options.DisplayMode, now);

        IEmulatorProcess? launched = null;
        var startupTimeout = TimeSpan.FromSeconds(Math.Clamp(_options.EmulatorStartupTimeoutSeconds, 5, 600));
        var grace = TimeSpan.FromSeconds(Math.Clamp(_options.EmulatorStopGraceSeconds, 1, 60));
        using var startupCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        startupCts.CancelAfter(startupTimeout);

        try
        {
            launched = _launcher.Start(emulatorPath, args, env, _options.EmulatorLogMaxLines);
            tracked.Attach(launched);
            _instances[instanceId] = tracked;
            launched.Exited += (_, _) => OnProcessExited(tracked);
            PersistActiveRecords();
            RaiseStateChanged(tracked);

            // Brief stability window to catch immediate startup failures (bad flags, missing libs, locked AVD).
            // This does NOT wait for Android OS boot readiness.
            var stability = TimeSpan.FromMilliseconds(Math.Clamp(_options.EmulatorStartupStabilityMs, 0, 10_000));
            if (stability > TimeSpan.Zero)
            {
                await Task.Delay(stability, startupCts.Token).ConfigureAwait(false);
            }

            if (launched.HasExited)
            {
                var detail = Redact(BuildFailureDetail(launched));
                var diag = new EmulatorDiagnostic(
                    EmulatorErrorCode.ProcessExitedEarly,
                    $"Emulator exited during startup with code {launched.ExitCode?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "unknown"}.",
                    detail);
                tracked.AddDiagnostic(diag);
                tracked.MarkExited(EmulatorProcessState.Failed, launched.ExitCode, _clock.GetUtcNow());
                RaiseStateChanged(tracked);
                PersistActiveRecords();
                LogStartFailed(instanceId, avd.Name, diag.Code);
                return new EmulatorStartResult(tracked.ToSnapshot(), [diag]);
            }

            tracked.MarkRunning();
            PersistActiveRecords();
            LogStarted(instanceId, avd.Name, tracked.ProcessId, avd.Ownership);
            RaiseStateChanged(tracked);

            // An exit just before MarkRunning raised its event too early to be noticed.
            if (launched.HasExited)
            {
                OnProcessExited(tracked);
            }

            var snapshot = tracked.ToSnapshot();
            return new EmulatorStartResult(snapshot, snapshot.Diagnostics);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Terminate ONLY the exact process created by this launch operation.
            if (launched is not null)
            {
                await launched.TerminateAsync(grace).ConfigureAwait(false);
                MarkGivenUp(tracked, launched, EmulatorProcessState.Stopped);
                RaiseStateChanged(tracked);
                PersistActiveRecords();
            }

            throw;
        }
        catch (OperationCanceledException)
        {
            var diag = new EmulatorDiagnostic(EmulatorErrorCode.TimedOut, "Emulator startup exceeded the configured timeout.");
            if (launched is not null)
            {
                await launched.TerminateAsync(grace).ConfigureAwait(false);
                MarkGivenUp(tracked, launched, EmulatorProcessState.TimedOut);
                RaiseStateChanged(tracked);
                tracked.AddDiagnostic(diag);
                PersistActiveRecords();
            }

            LogStartFailed(instanceId, avd.Name, diag.Code);
            return new EmulatorStartResult(tracked.Process is not null ? tracked.ToSnapshot() : null, [diag]);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            var diag = new EmulatorDiagnostic(EmulatorErrorCode.ProcessStartFailed, "Failed to start emulator process.", Redact(ex.Message));
            if (launched is not null)
            {
                await launched.TerminateAsync(grace).ConfigureAwait(false);
                MarkGivenUp(tracked, launched, EmulatorProcessState.Failed);
                RaiseStateChanged(tracked);
                tracked.AddDiagnostic(diag);
                PersistActiveRecords();
            }

            LogStartFailed(instanceId, avd.Name, diag.Code);
            return new EmulatorStartResult(tracked.Process is not null ? tracked.ToSnapshot() : null, [diag]);
        }
    }

    /// <summary>A process that survived termination stays active, so its AVD is not launched a second time.</summary>
    private void MarkGivenUp(TrackedInstance tracked, IEmulatorProcess process, EmulatorProcessState state)
    {
        if (process.HasExited)
        {
            tracked.MarkExited(state, process.ExitCode, _clock.GetUtcNow());
        }
        else
        {
            tracked.MarkStopping();
        }
    }

    private void OnProcessExited(TrackedInstance tracked)
    {
        if (tracked.OnUnexpectedExit(_clock.GetUtcNow(), out var finalState, out var exitCode))
        {
            var diag = new EmulatorDiagnostic(
                EmulatorErrorCode.ProcessExitedEarly,
                $"Emulator process terminated unexpectedly with exit code {exitCode?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "unknown"}.",
                tracked.Process is { } proc ? Redact(BuildFailureDetail(proc)) : null);
            tracked.AddDiagnostic(diag);
            RaiseStateChanged(tracked, unexpected: true);
            PersistActiveRecords();
            LogUnexpectedExit(tracked.InstanceId, tracked.AvdName, exitCode, finalState);
        }
    }

    private void RaiseStateChanged(TrackedInstance tracked, bool unexpected = false) =>
        StateChanged?.Invoke(this, new EmulatorStateChangedEventArgs(tracked.ToSnapshot(), unexpected));

    /// <summary>Skips ports that anything already listens on, such as an emulator the user started.</summary>
    private async Task<int?> FindFreePortAsync(int? requested, CancellationToken cancellationToken)
    {
        var candidates = requested is { } port
            ? [port]
            : Enumerable.Range(0, EmulatorArgumentBuilder.AutomaticPortCount).Select(i => EmulatorArgumentBuilder.MinConsolePort + (2 * i));
        foreach (var candidate in candidates)
        {
            if (!_instances.Values.Any(t => t.IsActive && t.ConsolePort == candidate)
                && !await IsListeningAsync(candidate, cancellationToken).ConfigureAwait(false)
                && !await IsListeningAsync(candidate + 1, cancellationToken).ConfigureAwait(false))
            {
                return candidate;
            }
        }

        return null;
    }

    private Task<bool> IsListeningAsync(int port, CancellationToken cancellationToken) =>
        _environment.ProbeTcpAsync("127.0.0.1", port, TimeSpan.FromMilliseconds(500), cancellationToken);

    public async Task<IReadOnlyList<EmulatorRecoveryResult>> RecoverOrphansAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var results = new List<EmulatorRecoveryResult>();
            foreach (var record in _orphans.Values.ToList())
            {
                var outcome = await RecoverAsync(record).ConfigureAwait(false);
                if (outcome != EmulatorRecoveryOutcome.StillRunning)
                {
                    _orphans.TryRemove(record.InstanceId, out _);
                }

                results.Add(new EmulatorRecoveryResult(record.InstanceId, record.AvdName, record.ConsolePort, outcome));
                LogRecovered(record.InstanceId, record.AvdName, record.ProcessId, outcome);
            }

            if (results.Count > 0)
            {
                PersistActiveRecords();
            }

            return results;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Terminates a recorded process only when its id, its start time and its executable name all match.
    /// A process id alone, or a name alone, never proves ownership.
    /// </summary>
    private async Task<EmulatorRecoveryOutcome> RecoverAsync(EmulatorProcessRecord record)
    {
        using var process = _processes.Find(record.ProcessId);
        if (process is null)
        {
            return EmulatorRecoveryOutcome.AlreadyExited;
        }

        if (record.ProcessOwnership != EmulatorProcessOwnership.CrossLabLaunched
            || record.ProcessStartTimeUtc is not { } expected
            || process.StartTimeUtc is not { } actual
            || (actual - expected).Duration() > StartTimeTolerance
            || !IsEmulatorProcessName(process.Name))
        {
            return EmulatorRecoveryOutcome.OwnershipUnverified;
        }

        var grace = TimeSpan.FromSeconds(Math.Clamp(_options.EmulatorStopGraceSeconds, 1, 60));
        return await process.KillTreeAsync(grace).ConfigureAwait(false)
            ? EmulatorRecoveryOutcome.Terminated
            : EmulatorRecoveryOutcome.StillRunning;
    }

    private static bool IsEmulatorProcessName(string name) =>
        name.StartsWith("emulator", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("qemu-system", StringComparison.OrdinalIgnoreCase);

    private void LoadPersistedRecords()
    {
        foreach (var record in _store.Load())
        {
            var tracked = TrackedInstance.FromPersisted(record);
            _instances[record.InstanceId] = tracked;
            _orphans[record.InstanceId] = record;
        }
    }

    private void PersistActiveRecords()
    {
        var active = _instances.Values
            .Where(t => t.ProcessOwnership == EmulatorProcessOwnership.CrossLabLaunched && t.IsActive && t.ProcessId is not null)
            .Select(t => new EmulatorProcessRecord(
                t.InstanceId, t.AvdName, t.AvdOwnership, t.ProcessOwnership,
                t.ProcessId!.Value, t.ProcessStartTimeUtc, t.ConsolePort, t.StartedAt))
            .Concat(_orphans.Values)
            .ToList();
        _store.Save(active);
    }

    private static bool VerifyProcessIdentity(TrackedInstance tracked)
    {
        if (tracked.Process is not { } process || tracked.ProcessId != process.ProcessId)
        {
            return false;
        }

        if (tracked.ProcessStartTimeUtc is { } expected && process.StartTimeUtc is { } actual)
        {
            return (actual - expected).Duration() <= StartTimeTolerance;
        }

        return tracked.ProcessStartTimeUtc is null && process.StartTimeUtc is null;
    }

    private static string? BuildFailureDetail(IEmulatorProcess process)
    {
        var stderr = process.ReadStderr();
        if (stderr.Count > 0)
        {
            return string.Join(" | ", stderr.TakeLast(3));
        }

        var stdout = process.ReadStdout();
        return stdout.Count > 0 ? string.Join(" | ", stdout.TakeLast(3)) : null;
    }

    private static EmulatorStartResult Fail(EmulatorErrorCode code, string message) =>
        new(null, [new EmulatorDiagnostic(code, message)]);

    private string? Redact(string? text) => _redactor.Redact(text);

    private sealed class TrackedInstance(
        Guid instanceId,
        string avdName,
        AvdOwnership avdOwnership,
        EmulatorProcessOwnership processOwnership,
        int? consolePort,
        EmulatorDisplayMode displayMode,
        DateTimeOffset startedAt) : IDisposable
    {
        private readonly Lock _sync = new();
        private readonly List<EmulatorDiagnostic> _diagnostics = [];
        private EmulatorProcessState _state = EmulatorProcessState.Starting;
        private DateTimeOffset? _stoppedAt;
        private int? _exitCode;

        public Guid InstanceId { get; } = instanceId;
        public string AvdName { get; } = avdName;
        public AvdOwnership AvdOwnership { get; } = avdOwnership;
        public EmulatorProcessOwnership ProcessOwnership { get; } = processOwnership;
        public int? ConsolePort { get; } = consolePort;
        public EmulatorDisplayMode DisplayMode { get; } = displayMode;
        public DateTimeOffset StartedAt { get; } = startedAt;
        public int? ProcessId { get; private set; }
        public DateTimeOffset? ProcessStartTimeUtc { get; private set; }
        public IEmulatorProcess? Process { get; private set; }

        public EmulatorProcessState State
        {
            get
            {
                lock (_sync)
                {
                    return _state;
                }
            }
        }

        public bool IsActive => State is EmulatorProcessState.Starting or EmulatorProcessState.Running or EmulatorProcessState.Stopping;

        public static TrackedInstance FromPersisted(EmulatorProcessRecord record)
        {
            var instance = new TrackedInstance(
                record.InstanceId, record.AvdName, record.AvdOwnership, EmulatorProcessOwnership.External,
                record.ConsolePort, EmulatorDisplayMode.Headless, record.LaunchedAt)
            {
                ProcessId = record.ProcessId,
                ProcessStartTimeUtc = record.ProcessStartTimeUtc,
            };
            // After an agent restart we have no live process handle; keep metadata without blindly killing any PID.
            lock (instance._sync)
            {
                instance._state = EmulatorProcessState.Stopped;
            }

            return instance;
        }

        public void Attach(IEmulatorProcess process)
        {
            lock (_sync)
            {
                Process = process;
                ProcessId = process.ProcessId;
                ProcessStartTimeUtc = process.StartTimeUtc;
            }
        }

        public void MarkRunning()
        {
            lock (_sync)
            {
                if (_state == EmulatorProcessState.Starting)
                {
                    _state = EmulatorProcessState.Running;
                }
            }
        }

        public void MarkStopping()
        {
            lock (_sync)
            {
                _state = EmulatorProcessState.Stopping;
            }
        }

        public void MarkExited(EmulatorProcessState state, int? exitCode, DateTimeOffset at)
        {
            lock (_sync)
            {
                _state = state;
                _exitCode = exitCode;
                _stoppedAt = at;
            }
        }

        public bool OnUnexpectedExit(DateTimeOffset at, out EmulatorProcessState finalState, out int? exitCode)
        {
            lock (_sync)
            {
                exitCode = Process?.ExitCode;
                if (_state != EmulatorProcessState.Running)
                {
                    finalState = _state;
                    return false;
                }

                finalState = exitCode == 0 ? EmulatorProcessState.Stopped : EmulatorProcessState.Crashed;
                _state = finalState;
                _exitCode = exitCode;
                _stoppedAt = at;
                return true;
            }
        }

        public void AddDiagnostic(EmulatorDiagnostic diagnostic)
        {
            lock (_sync)
            {
                _diagnostics.Add(diagnostic);
            }
        }

        public EmulatorInstance ToSnapshot()
        {
            lock (_sync)
            {
                return new EmulatorInstance(
                    InstanceId,
                    AvdName,
                    AvdOwnership,
                    ProcessOwnership,
                    ProcessId,
                    ProcessStartTimeUtc,
                    ConsolePort,
                    DisplayMode,
                    _state,
                    StartedAt,
                    _stoppedAt,
                    _exitCode,
                    [.. _diagnostics],
                    Process?.ReadStdout() ?? [],
                    Process?.ReadStderr() ?? []);
            }
        }

        public void Dispose() => Process?.Dispose();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Recovery of emulator {InstanceId} for AVD {AvdName} (pid={Pid}): {Outcome}")]
    private partial void LogRecovered(Guid instanceId, string avdName, int pid, EmulatorRecoveryOutcome outcome);

    [LoggerMessage(Level = LogLevel.Information, Message = "Started emulator {InstanceId} for AVD {AvdName} (pid={Pid}, avdOwnership={AvdOwnership})")]
    private partial void LogStarted(Guid instanceId, string avdName, int? pid, AvdOwnership avdOwnership);

    [LoggerMessage(Level = LogLevel.Information, Message = "Stopped emulator {InstanceId} for AVD {AvdName} (pid={Pid})")]
    private partial void LogStopped(Guid instanceId, string avdName, int? pid);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Emulator {InstanceId} for AVD {AvdName} failed to start ({Code})")]
    private partial void LogStartFailed(Guid instanceId, string avdName, EmulatorErrorCode code);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Emulator {InstanceId} for AVD {AvdName} exited unexpectedly (exitCode={ExitCode}, state={State})")]
    private partial void LogUnexpectedExit(Guid instanceId, string avdName, int? exitCode, EmulatorProcessState state);
}
