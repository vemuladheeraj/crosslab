using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace CrossLab.NodeAgent.Android;

/// <summary>Probes Appium's loopback <c>GET /status</c> endpoint without following redirects.</summary>
public sealed class AppiumStatusProbe(HttpClient http) : IAppiumStatusProbe
{
    public async Task<AppiumStatusResult> CheckAsync(string host, int port, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var uriHost = host.Contains(':', StringComparison.Ordinal) && !host.StartsWith('[') ? $"[{host}]" : host;
        var uri = new Uri($"http://{uriHost}:{port.ToString(CultureInfo.InvariantCulture)}/status");
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        linked.CancelAfter(timeout);
        try
        {
            using var response = await http.GetAsync(uri, linked.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return new AppiumStatusResult(true, false, Error: $"HTTP {(int)response.StatusCode}");
            }

            var json = await response.Content.ReadAsStringAsync(linked.Token).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("value", out var value) || value.ValueKind != JsonValueKind.Object)
            {
                return new AppiumStatusResult(true, false, Error: "Unexpected /status payload.");
            }

            var ready = value.TryGetProperty("ready", out var r) && r.ValueKind == JsonValueKind.True;
            string? version = null;
            if (value.TryGetProperty("build", out var build)
                && build.ValueKind == JsonValueKind.Object
                && build.TryGetProperty("version", out var v)
                && v.ValueKind == JsonValueKind.String)
            {
                version = v.GetString();
            }

            return new AppiumStatusResult(true, ready, version);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or IOException)
        {
            return new AppiumStatusResult(false, false, Error: AndroidLogRedactor.Redact(ex.Message));
        }
    }
}

/// <summary>
/// Manages one loopback-bound Appium server process per node, reusing the existing process launcher,
/// host process table, and ownership rules established for Android emulators.
/// </summary>
public sealed partial class AppiumServerService : IAppiumServerService, IAsyncDisposable
{
    private static readonly TimeSpan StartTimeTolerance = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan ReadinessPollInterval = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(5);

    private readonly IAndroidHostEnvironment _environment;
    private readonly IEmulatorProcessLauncher _launcher;
    private readonly IAppiumStatusProbe _statusProbe;
    private readonly IAppiumProcessStore _store;
    private readonly IHostProcessTable _processes;
    private readonly AndroidOptions _android;
    private readonly AppiumOptions _options;
    private readonly TimeProvider _clock;
    private readonly ILogger<AppiumServerService> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private readonly Lock _sync = new();
    private Guid? _instanceId;
    private IEmulatorProcess? _process;
    private int? _processId;
    private DateTimeOffset? _processStartTimeUtc;
    private bool _isOwned;
    private AppiumServerState _state = AppiumServerState.Stopped;
    private DateTimeOffset _startedAt;
    private DateTimeOffset? _readyAt;
    private DateTimeOffset? _stoppedAt;
    private int? _exitCode;
    private readonly List<AppiumDiagnostic> _diagnostics = [];
    private AppiumProcessRecord? _orphan;
    private CancellationTokenSource? _monitorCts;
    private Task _monitorTask = Task.CompletedTask;
    private bool _disposed;

    public AppiumServerService(
        IAndroidHostEnvironment environment,
        IEmulatorProcessLauncher launcher,
        IAppiumStatusProbe statusProbe,
        IAppiumProcessStore store,
        IOptions<AndroidOptions> androidOptions,
        TimeProvider clock,
        ILogger<AppiumServerService> logger,
        IHostProcessTable? processes = null)
    {
        ArgumentNullException.ThrowIfNull(androidOptions);
        _environment = environment;
        _launcher = launcher;
        _statusProbe = statusProbe;
        _store = store;
        _processes = processes ?? new HostProcessTable();
        _android = androidOptions.Value;
        _options = androidOptions.Value.Appium;
        _clock = clock;
        _logger = logger;

        LoadPersistedRecord();
    }

    public event EventHandler<AppiumServerState>? StateChanged;

    public AppiumServerInstance? Current
    {
        get
        {
            lock (_sync)
            {
                return _instanceId is null ? null : SnapshotLocked();
            }
        }
    }

    public bool IsRunning
    {
        get
        {
            lock (_sync)
            {
                return _state == AppiumServerState.Ready;
            }
        }
    }

    public async Task<AppiumStartResult> StartAsync(AppiumDiscoveryReport? discovery, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();

        if (!_android.Enabled || !_options.Enabled)
        {
            return Fail(AppiumErrorCode.Disabled, "Appium management is disabled (Agent:Android:Appium:Enabled).");
        }

        if (!AppiumOptions.IsLoopbackHost(_options.AppiumHost) || _options.AppiumPort is < 1024 or > 65535)
        {
            return Fail(AppiumErrorCode.InvalidConfiguration, "AppiumHost must be a loopback address and AppiumPort must be 1024..65535.");
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // Idempotent: duplicate start while already starting or ready returns current state.
            lock (_sync)
            {
                if (_state is AppiumServerState.Starting or AppiumServerState.Ready)
                {
                    return new AppiumStartResult(SnapshotLocked(), []);
                }
            }

            if (_orphan is not null)
            {
                return Fail(AppiumErrorCode.PortInUse, "A previously launched Appium process is still awaiting recovery.");
            }

            if (discovery is null)
            {
                return Fail(AppiumErrorCode.AppiumNotFound, "Appium discovery has not completed.");
            }

            if (discovery.NodeJs.State != AndroidCapabilityState.Available)
            {
                return Fail(AppiumErrorCode.NodeNotFound, discovery.NodeJs.Summary);
            }

            if (!discovery.IsServerAvailable || discovery.LaunchTarget is null)
            {
                return Fail(AppiumErrorCode.AppiumNotFound, discovery.Appium.Summary);
            }

            if (discovery.UiAutomator2.Check.State == AndroidCapabilityState.Unsupported)
            {
                return Fail(AppiumErrorCode.DriverIncompatible, discovery.UiAutomator2.Check.Summary);
            }

            if (!discovery.IsDriverReady)
            {
                return Fail(AppiumErrorCode.DriverMissing, discovery.UiAutomator2.Check.Summary);
            }

            // Never attach to or stop an external Appium server already listening on the configured port.
            var probeHost = string.Equals(_options.AppiumHost, "localhost", StringComparison.OrdinalIgnoreCase)
                ? "127.0.0.1"
                : _options.AppiumHost;
            var occupied = await _environment.ProbeTcpAsync(probeHost, _options.AppiumPort, TimeSpan.FromMilliseconds(500), cancellationToken)
                .ConfigureAwait(false);
            if (occupied)
            {
                return Fail(
                    AppiumErrorCode.PortInUse,
                    $"Port {_options.AppiumPort} on {_options.AppiumHost} is already in use; refusing to touch an external process.");
            }

            return await StartCoreAsync(discovery.LaunchTarget, probeHost, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<AppiumStopResult> StopAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            await StopMonitorAsync().ConfigureAwait(false);

            IEmulatorProcess? proc;
            Guid? id;
            bool owned;
            AppiumServerState state;
            lock (_sync)
            {
                id = _instanceId;
                proc = _process;
                owned = _isOwned;
                state = _state;
            }

            if (id is null)
            {
                return new AppiumStopResult(true, null, []);
            }

            if (!owned || proc is null)
            {
                return new AppiumStopResult(
                    false,
                    Current,
                    [new AppiumDiagnostic(AppiumErrorCode.ExternalProcessNotOwned, "CrossLab will not stop an Appium process it did not launch.")]);
            }

            if (!VerifyIdentity(proc))
            {
                return new AppiumStopResult(
                    false,
                    Current,
                    [new AppiumDiagnostic(AppiumErrorCode.OwnershipMismatch, "Process identity no longer matches the CrossLab-launched Appium record.")]);
            }

            if (state is AppiumServerState.Stopped or AppiumServerState.Failed or AppiumServerState.TimedOut)
            {
                return new AppiumStopResult(true, Current, []);
            }

            SetState(AppiumServerState.Stopping);
            var grace = TimeSpan.FromSeconds(Math.Clamp(_options.StopGraceSeconds, 1, 60));
            try
            {
                await proc.TerminateAsync(grace).ConfigureAwait(false);
                if (!proc.HasExited)
                {
                    var stuck = new AppiumDiagnostic(AppiumErrorCode.StopFailed, "The Appium server process did not exit in time.");
                    AddDiagnostic(stuck);
                    return new AppiumStopResult(false, Current, [stuck]);
                }

                lock (_sync)
                {
                    _exitCode = proc.ExitCode;
                    _stoppedAt = _clock.GetUtcNow();
                    _state = AppiumServerState.Stopped;
                }

                _store.Save(null);
                RaiseStateChanged(AppiumServerState.Stopped);
                LogStopped(id.Value, _processId, _options.AppiumPort);
                return new AppiumStopResult(true, Current, []);
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or IOException)
            {
                var diag = new AppiumDiagnostic(AppiumErrorCode.StopFailed, "Failed to stop the Appium server process.", AndroidLogRedactor.Redact(ex.Message));
                AddDiagnostic(diag);
                return new AppiumStopResult(false, Current, [diag]);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<AppiumRecoveryResult?> RecoverOrphanAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_orphan is not { } record)
            {
                return null;
            }

            var outcome = await RecoverCoreAsync(record).ConfigureAwait(false);
            if (outcome != AppiumRecoveryOutcome.StillRunning)
            {
                _orphan = null;
                _store.Save(null);
            }

            LogRecovered(record.InstanceId, record.ProcessId, record.Port, outcome);
            return new AppiumRecoveryResult(record.InstanceId, record.Port, outcome);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await StopMonitorAsync().ConfigureAwait(false);
        lock (_sync)
        {
            _process?.Dispose();
            _process = null;
        }

        _gate.Dispose();
    }

    private async Task<AppiumStartResult> StartCoreAsync(
        AppiumLaunchTarget target, string probeHost, CancellationToken cancellationToken)
    {
        List<string> args =
        [
            .. target.PrefixArguments,
            "--address", _options.AppiumHost,
            "--port", _options.AppiumPort.ToString(CultureInfo.InvariantCulture),
            "--base-path", "/",
            "--log-no-colors",
            "--log-level", "info",
        ];

        var instanceId = Guid.NewGuid();
        var now = _clock.GetUtcNow();
        var grace = TimeSpan.FromSeconds(Math.Clamp(_options.StopGraceSeconds, 1, 60));
        var startupTimeout = TimeSpan.FromSeconds(Math.Clamp(_options.StartupTimeoutSeconds, 5, 300));
        IEmulatorProcess? launched = null;

        lock (_sync)
        {
            _process?.Dispose();
            _instanceId = instanceId;
            _process = null;
            _processId = null;
            _processStartTimeUtc = null;
            _isOwned = true;
            _state = AppiumServerState.Starting;
            _startedAt = now;
            _readyAt = null;
            _stoppedAt = null;
            _exitCode = null;
            _diagnostics.Clear();
        }

        RaiseStateChanged(AppiumServerState.Starting);

        try
        {
            var processEnv = new Dictionary<string, string>(StringComparer.Ordinal);
            if (!string.IsNullOrWhiteSpace(_android.SdkRoot) && _environment.DirectoryExists(_android.SdkRoot))
            {
                processEnv["ANDROID_SDK_ROOT"] = _android.SdkRoot;
                processEnv["ANDROID_HOME"] = _android.SdkRoot;
            }

            launched = _launcher.Start(
                target.FileName,
                args,
                processEnv,
                _options.LogMaxLines);

            lock (_sync)
            {
                _process = launched;
                _processId = launched.ProcessId;
                _processStartTimeUtc = launched.StartTimeUtc;
            }

            launched.Exited += (_, _) => OnProcessExited(instanceId);
            _store.Save(new AppiumProcessRecord(
                instanceId, launched.ProcessId, launched.StartTimeUtc, _options.AppiumHost, _options.AppiumPort, now));

            using var deadline = new CancellationTokenSource(startupTimeout, _clock);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);

            while (true)
            {
                if (launched.HasExited)
                {
                    var detail = RedactOutput(launched);
                    var diag = new AppiumDiagnostic(
                        AppiumErrorCode.ProcessExitedEarly,
                        $"Appium server exited during startup with code {launched.ExitCode?.ToString(CultureInfo.InvariantCulture) ?? "unknown"}.",
                        detail);
                    MarkTerminal(AppiumServerState.Failed, launched.ExitCode, diag);
                    LogStartFailed(instanceId, diag.Code);
                    return new AppiumStartResult(Current, [diag]);
                }

                var status = await _statusProbe.CheckAsync(probeHost, _options.AppiumPort, ProbeTimeout, linked.Token)
                    .ConfigureAwait(false);
                if (status.Ready)
                {
                    lock (_sync)
                    {
                        if (_instanceId == instanceId && _state == AppiumServerState.Starting)
                        {
                            _state = AppiumServerState.Ready;
                            _readyAt = _clock.GetUtcNow();
                        }
                    }

                    RaiseStateChanged(AppiumServerState.Ready);
                    LogStarted(instanceId, launched.ProcessId, _options.AppiumHost, _options.AppiumPort);
                    StartMonitor(instanceId, probeHost);
                    return new AppiumStartResult(Current, []);
                }

                await Task.Delay(ReadinessPollInterval, _clock, linked.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            if (launched is not null)
            {
                await launched.TerminateAsync(grace).ConfigureAwait(false);
                MarkTerminal(AppiumServerState.Stopped, launched.ExitCode, null);
            }

            throw;
        }
        catch (OperationCanceledException)
        {
            var diag = new AppiumDiagnostic(
                AppiumErrorCode.StartupTimedOut,
                $"Appium server did not become ready within {_options.StartupTimeoutSeconds} seconds.",
                launched is not null ? RedactOutput(launched) : null);
            if (launched is not null)
            {
                await launched.TerminateAsync(grace).ConfigureAwait(false);
            }

            MarkTerminal(AppiumServerState.TimedOut, launched?.ExitCode, diag);
            LogStartFailed(instanceId, diag.Code);
            return new AppiumStartResult(Current, [diag]);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            var diag = new AppiumDiagnostic(
                AppiumErrorCode.ProcessStartFailed,
                "Failed to start Appium server process.",
                AndroidLogRedactor.Redact(ex.Message));
            if (launched is not null)
            {
                await launched.TerminateAsync(grace).ConfigureAwait(false);
            }

            MarkTerminal(AppiumServerState.Failed, launched?.ExitCode, diag);
            LogStartFailed(instanceId, diag.Code);
            return new AppiumStartResult(Current, [diag]);
        }
    }

    private void StartMonitor(Guid instanceId, string probeHost)
    {
        var interval = TimeSpan.FromSeconds(Math.Clamp(_options.HealthCheckIntervalSeconds, 5, 300));
        _monitorCts = new CancellationTokenSource();
        var token = _monitorCts.Token;
        _monitorTask = Task.Run(() => MonitorAsync(instanceId, probeHost, interval, token), CancellationToken.None);
    }

    private async Task MonitorAsync(Guid instanceId, string probeHost, TimeSpan interval, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(interval, _clock, cancellationToken).ConfigureAwait(false);
                lock (_sync)
                {
                    if (_instanceId != instanceId || _state is not (AppiumServerState.Ready or AppiumServerState.Unhealthy))
                    {
                        return;
                    }
                }

                var status = await _statusProbe.CheckAsync(probeHost, _options.AppiumPort, ProbeTimeout, cancellationToken)
                    .ConfigureAwait(false);
                if (status.Ready)
                {
                    bool recovered;
                    lock (_sync)
                    {
                        recovered = _instanceId == instanceId && _state == AppiumServerState.Unhealthy;
                        if (recovered)
                        {
                            _state = AppiumServerState.Ready;
                        }
                    }

                    if (recovered)
                    {
                        RaiseStateChanged(AppiumServerState.Ready);
                        LogRecoveredHealth(instanceId, _options.AppiumPort);
                    }
                }
                else
                {
                    bool becameUnhealthy;
                    lock (_sync)
                    {
                        becameUnhealthy = _instanceId == instanceId && _state == AppiumServerState.Ready;
                        if (becameUnhealthy)
                        {
                            _state = AppiumServerState.Unhealthy;
                            _diagnostics.Add(new AppiumDiagnostic(
                                AppiumErrorCode.StatusUnreachable,
                                "Appium /status endpoint reported not ready or unreachable.",
                                status.Error));
                        }
                    }

                    if (becameUnhealthy)
                    {
                        RaiseStateChanged(AppiumServerState.Unhealthy);
                        LogUnhealthy(instanceId, _options.AppiumPort, status.Error ?? "not ready");
                    }
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                LogHealthCheckError(ex, instanceId);
            }
        }
    }

    private async Task StopMonitorAsync()
    {
        var cts = _monitorCts;
        var task = _monitorTask;
        _monitorCts = null;
        _monitorTask = Task.CompletedTask;
        if (cts is not null)
        {
            await cts.CancelAsync().ConfigureAwait(false);
            await task.ConfigureAwait(false);
            cts.Dispose();
        }
    }

    private void OnProcessExited(Guid instanceId)
    {
        bool failed = false;
        int? exitCode = null;
        lock (_sync)
        {
            if (_instanceId != instanceId || _state is not (AppiumServerState.Ready or AppiumServerState.Unhealthy))
            {
                return;
            }

            exitCode = _process?.ExitCode;
            _exitCode = exitCode;
            _stoppedAt = _clock.GetUtcNow();
            _state = AppiumServerState.Failed;
            _diagnostics.Add(new AppiumDiagnostic(
                AppiumErrorCode.ProcessExitedEarly,
                $"Appium server process exited unexpectedly with code {exitCode?.ToString(CultureInfo.InvariantCulture) ?? "unknown"}.",
                _process is { } proc ? RedactOutput(proc) : null));
            failed = true;
        }

        if (failed)
        {
            _store.Save(null);
            if (_monitorCts is { } cts)
            {
                _ = cts.CancelAsync();
            }

            RaiseStateChanged(AppiumServerState.Failed);
            LogUnexpectedExit(instanceId, exitCode);
        }
    }

    private void MarkTerminal(AppiumServerState state, int? exitCode, AppiumDiagnostic? diag)
    {
        lock (_sync)
        {
            _state = state;
            _exitCode = exitCode;
            _stoppedAt = _clock.GetUtcNow();
            if (diag is not null)
            {
                _diagnostics.Add(diag);
            }
        }

        _store.Save(null);
        RaiseStateChanged(state);
    }

    private async Task<AppiumRecoveryOutcome> RecoverCoreAsync(AppiumProcessRecord record)
    {
        using var process = _processes.Find(record.ProcessId);
        if (process is null)
        {
            return AppiumRecoveryOutcome.AlreadyExited;
        }

        if (record.ProcessStartTimeUtc is not { } expected
            || process.StartTimeUtc is not { } actual
            || (actual - expected).Duration() > StartTimeTolerance
            || !IsAppiumProcessName(process.Name))
        {
            return AppiumRecoveryOutcome.OwnershipUnverified;
        }

        var grace = TimeSpan.FromSeconds(Math.Clamp(_options.StopGraceSeconds, 1, 60));
        return await process.KillTreeAsync(grace).ConfigureAwait(false)
            ? AppiumRecoveryOutcome.Terminated
            : AppiumRecoveryOutcome.StillRunning;
    }

    private static bool IsAppiumProcessName(string name) =>
        name.StartsWith("node", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("appium", StringComparison.OrdinalIgnoreCase);

    private void LoadPersistedRecord()
    {
        var record = _store.Load();
        if (record is null)
        {
            return;
        }

        _orphan = record;
        lock (_sync)
        {
            _instanceId = record.InstanceId;
            _processId = record.ProcessId;
            _processStartTimeUtc = record.ProcessStartTimeUtc;
            _isOwned = false;
            _startedAt = record.LaunchedAt;
            _state = AppiumServerState.Stopped;
        }
    }

    private bool VerifyIdentity(IEmulatorProcess process)
    {
        lock (_sync)
        {
            if (_processId != process.ProcessId)
            {
                return false;
            }

            if (_processStartTimeUtc is { } expected && process.StartTimeUtc is { } actual)
            {
                return (actual - expected).Duration() <= StartTimeTolerance;
            }

            return _processStartTimeUtc is null && process.StartTimeUtc is null;
        }
    }

    private void SetState(AppiumServerState next)
    {
        lock (_sync)
        {
            _state = next;
        }

        RaiseStateChanged(next);
    }

    private void AddDiagnostic(AppiumDiagnostic diag)
    {
        lock (_sync)
        {
            _diagnostics.Add(diag);
        }
    }

    private void RaiseStateChanged(AppiumServerState state) => StateChanged?.Invoke(this, state);

    private AppiumServerInstance SnapshotLocked() => new(
        _instanceId!.Value,
        _processId,
        _processStartTimeUtc,
        _options.AppiumHost,
        _options.AppiumPort,
        _state,
        _isOwned,
        _startedAt,
        _readyAt,
        _stoppedAt,
        _exitCode,
        [.. _diagnostics],
        _process?.ReadStdout() ?? [],
        _process?.ReadStderr() ?? []);

    private static AppiumStartResult Fail(AppiumErrorCode code, string message) =>
        new(null, [new AppiumDiagnostic(code, message)]);

    private static string? RedactOutput(IEmulatorProcess process)
    {
        var stderr = process.ReadStderr();
        var lines = stderr.Count > 0 ? stderr.TakeLast(3) : process.ReadStdout().TakeLast(3);
        var joined = string.Join(" | ", lines);
        return string.IsNullOrWhiteSpace(joined) ? null : AndroidLogRedactor.Redact(joined);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Started Appium server {InstanceId} (pid={Pid}) on {Host}:{Port}")]
    private partial void LogStarted(Guid instanceId, int pid, string host, int port);

    [LoggerMessage(Level = LogLevel.Information, Message = "Stopped Appium server {InstanceId} (pid={Pid}, port={Port})")]
    private partial void LogStopped(Guid instanceId, int? pid, int port);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Appium server {InstanceId} failed to start ({Code})")]
    private partial void LogStartFailed(Guid instanceId, AppiumErrorCode code);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Appium server {InstanceId} exited unexpectedly (exitCode={ExitCode})")]
    private partial void LogUnexpectedExit(Guid instanceId, int? exitCode);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Appium server {InstanceId} on port {Port} is unhealthy: {Reason}")]
    private partial void LogUnhealthy(Guid instanceId, int port, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "Appium server {InstanceId} on port {Port} recovered")]
    private partial void LogRecoveredHealth(Guid instanceId, int port);

    [LoggerMessage(Level = LogLevel.Information, Message = "Recovery of Appium server {InstanceId} (pid={Pid}, port={Port}): {Outcome}")]
    private partial void LogRecovered(Guid instanceId, int pid, int port, AppiumRecoveryOutcome outcome);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Appium health check for {InstanceId} threw an unexpected error")]
    private partial void LogHealthCheckError(Exception exception, Guid instanceId);
}
