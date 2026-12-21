using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using CrossLab.Contracts.Sessions;
using CrossLab.NodeAgent.Android;
using Microsoft.Extensions.Options;

namespace CrossLab.NodeAgent.Sessions;

/// <summary>A live Android session exposed to the authenticated node gateway.</summary>
public sealed record LiveAndroidSession(
    Guid SessionId,
    Guid InstanceId,
    string AdbSerial,
    string AvdName,
    string RuntimeSecret);

/// <summary>
/// The Android counterpart of <see cref="SessionSupervisor"/>. One background task per session reserves
/// resources, starts an emulator, waits for Android and then watches it. Reconciling never waits for an
/// emulator, so browser sessions on the same node are not held up.
/// </summary>
public sealed partial class AndroidSessionSupervisor(
    IEmulatorProcessService emulators,
    IEmulatorReadinessService readiness,
    IAvdProfileService avds,
    AndroidCapabilities capabilities,
    AndroidResourceReservations reservations,
    IOptions<AndroidOptions> options,
    TimeProvider clock,
    ILogger<AndroidSessionSupervisor> logger,
    IAppiumSessionService? appiumSessions = null,
    IAppiumServerService? appiumServer = null,
    IAndroidAppService? apps = null,
    IAndroidEvidenceService? evidence = null,
    IAndroidDeviceControl? devices = null)
{
    /// <summary>How often the state kept by the readiness service is read. This runs no command.</summary>
    internal static readonly TimeSpan WatchInterval = TimeSpan.FromSeconds(1);

    private const int MaxLogCharacters = 64 * 1024;

    [SuppressMessage(
        "Design", "CA1001:Types that own disposable fields should be disposable",
        Justification = "The token source and gate hold no timer or handle, and disposing them would race with a repeated stop.")]
    private sealed class Tracked
    {
        public CancellationTokenSource Cancellation { get; } = new();

        /// <summary>Makes cleanup by the session task and by a removal take turns.</summary>
        public SemaphoreSlim CleanupGate { get; } = new(1, 1);

        public Task Work { get; set; } = Task.CompletedTask;

        public Task Removal { get; set; } = Task.CompletedTask;

        /// <summary>The only emulator this session may stop.</summary>
        public Guid? InstanceId { get; set; }

        public string? AdbSerial { get; set; }

        public string? AvdName { get; set; }

        public string? RuntimeSecret { get; set; }

        public volatile bool AcceptingCommands;

        public string? Log { get; set; }

        public bool CleanedUp { get; set; }
    }

    private readonly AndroidOptions _options = options.Value;
    private readonly ConcurrentDictionary<Guid, Tracked> _sessions = new();
    private readonly ConcurrentQueue<SessionReport> _reports = new();
    private readonly Lock _lifecycle = new();
    private bool _shuttingDown;
    private volatile bool _recovered;

    /// <summary>Uploads captured Android evidence artifacts (Logcat, finalized recordings) to the control plane.</summary>
    public Func<Guid, string, byte[], string, CancellationToken, Task>? ArtifactUploader { get; set; }

    public bool HasSessions => !_sessions.IsEmpty;

    public LiveAndroidSession? FindLiveSession(Guid sessionId) =>
        _sessions.TryGetValue(sessionId, out var tracked)
        && tracked.AcceptingCommands
        && !tracked.CleanedUp
        && tracked.InstanceId is { } instanceId
        && !string.IsNullOrEmpty(tracked.AdbSerial)
        && !string.IsNullOrEmpty(tracked.AvdName)
        && !string.IsNullOrEmpty(tracked.RuntimeSecret)
            ? new LiveAndroidSession(sessionId, instanceId, tracked.AdbSerial, tracked.AvdName, tracked.RuntimeSecret)
            : null;

    public AppiumManagedSession? FindLiveAppium(Guid sessionId) =>
        _sessions.TryGetValue(sessionId, out var tracked) && tracked.AcceptingCommands
            ? appiumSessions?.FindLive(sessionId)
            : null;

    public List<SessionReport> TakeReports(int max)
    {
        var batch = new List<SessionReport>();
        while (batch.Count < max && _reports.TryDequeue(out var report))
        {
            batch.Add(report);
        }

        return batch;
    }

    public void ReturnReports(IEnumerable<SessionReport> reports)
    {
        ArgumentNullException.ThrowIfNull(reports);
        foreach (var report in reports)
        {
            _reports.Enqueue(report);
        }
    }

    /// <summary>Stops emulators that an earlier run of the agent provably started. Their sessions cannot be resumed.</summary>
    public async Task RecoverAsync(CancellationToken cancellationToken)
    {
        if (_recovered)
        {
            return;
        }

        var results = await emulators.RecoverOrphansAsync(cancellationToken).ConfigureAwait(false);

        // Tried again on the next sync while one of ours refuses to stop.
        _recovered = results.All(r => r.Outcome != EmulatorRecoveryOutcome.StillRunning);
    }

    public async Task ReconcileAsync(IReadOnlyList<SessionAssignment> assignments, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(assignments);
        await RecoverAsync(cancellationToken).ConfigureAwait(false);

        foreach (var assignment in assignments)
        {
            if (assignment.Action == SessionActions.Run)
            {
                Begin(assignment);
            }
            else if (_sessions.ContainsKey(assignment.SessionId))
            {
                _ = BeginRemoval(assignment.SessionId, report: true);
            }
            else
            {
                // Nothing here belongs to it: never started, already removed, or recovered after a restart.
                _reports.Enqueue(new SessionReport(assignment.SessionId, SessionPhases.Removed));
            }
        }

        var wanted = assignments.Select(a => a.SessionId).ToHashSet();
        foreach (var unwanted in _sessions.Keys.Where(id => !wanted.Contains(id)).ToList())
        {
            LogUnwanted(unwanted);
            _ = BeginRemoval(unwanted, report: false);
        }
    }

    /// <summary>Used when the control plane has been unreachable for too long.</summary>
    public Task RemoveAllAsync(CancellationToken cancellationToken) =>
        Task.WhenAll(_sessions.Keys.ToList().Select(id => BeginRemoval(id, report: false))).WaitAsync(cancellationToken);

    /// <summary>Stops every emulator of a session and refuses new sessions.</summary>
    public Task ShutdownAsync(CancellationToken cancellationToken)
    {
        lock (_lifecycle)
        {
            _shuttingDown = true;
        }

        return RemoveAllAsync(cancellationToken);
    }

    /// <summary>Waits until every removal that has begun is over; used by tests.</summary>
    internal Task WaitForRemovalsAsync() => Task.WhenAll(_sessions.Values.Select(t => t.Removal));

    private void Begin(SessionAssignment assignment)
    {
        var id = assignment.SessionId;
        lock (_lifecycle)
        {
            if (_shuttingDown || _sessions.ContainsKey(id))
            {
                return;
            }

            var tracked = new Tracked();
            _sessions[id] = tracked;
            if (assignment.Provisioned)
            {
                // It was ready before, but the process handle that proves ownership is gone.
                tracked.CleanedUp = true;
                _reports.Enqueue(new SessionReport(
                    id, SessionPhases.Failed,
                    "The emulator of this session was lost because the node agent restarted or was out of contact."));
                return;
            }

            tracked.Work = Task.Run(() => RunAsync(assignment, tracked, tracked.Cancellation.Token), CancellationToken.None);
        }
    }

    /// <returns>The removal in progress, which is never started twice at the same time.</returns>
    private Task BeginRemoval(Guid id, bool report)
    {
        lock (_lifecycle)
        {
            if (!_sessions.TryGetValue(id, out var tracked))
            {
                return Task.CompletedTask;
            }

            if (tracked.Removal.IsCompleted)
            {
                tracked.Removal = Task.Run(() => RemoveAsync(id, tracked, report), CancellationToken.None);
            }

            return tracked.Removal;
        }
    }

    private async Task RunAsync(SessionAssignment assignment, Tracked tracked, CancellationToken cancellationToken)
    {
        var id = assignment.SessionId;
        try
        {
            var problem = await ProvisionAndWatchAsync(assignment, tracked, cancellationToken).ConfigureAwait(false);
            await FailAsync(id, tracked, problem).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The session is being removed, which also cleans up.
        }
        catch (Exception ex)
        {
            LogSessionError(ex, id);

            // Exception text can contain host paths, so it stays in the agent's own log.
            await FailAsync(id, tracked, "The node agent hit an unexpected error while running the emulator.").ConfigureAwait(false);
        }
    }

    /// <summary>Runs until the session is cancelled or fails.</summary>
    /// <returns>Why the session failed.</returns>
    private async Task<string> ProvisionAndWatchAsync(
        SessionAssignment assignment, Tracked tracked, CancellationToken cancellationToken)
    {
        var id = assignment.SessionId;
        if (capabilities.CurrentReport is null)
        {
            await capabilities.RefreshAsync(cancellationToken).ConfigureAwait(false);
        }

        if (capabilities.CurrentReport is not { IsReadyForAndroidSessions: true })
        {
            return "This node is not ready for Android sessions.";
        }

        if (FindProfile(assignment.AvdName, cancellationToken) is not { } profile)
        {
            return "The requested AVD was not found on this node.";
        }

        if (profile.Ownership != AvdOwnership.CrossLab && !_options.AllowUserAvdSessions)
        {
            return $"AVD '{profile.Name}' was not created by CrossLab and may not be used for sessions.";
        }

        if (profile.State != AvdProfileState.Ready)
        {
            return $"AVD '{profile.Name}' cannot be started ({profile.State}).";
        }

        var reservation = new AndroidReservation(id, profile.Name, (int)Math.Ceiling(assignment.Cpu), assignment.MemoryMb);
        if (reservations.TryReserve(reservation) is { } refusal)
        {
            return refusal;
        }

        _reports.Enqueue(new SessionReport(id, SessionPhases.Starting, $"Starting an emulator for AVD '{profile.Name}'."));
        var started = await emulators.StartAsync(
            new EmulatorLaunchOptions(
                profile.Name,
                CpuCores: reservation.CpuCores,
                MemoryMb: reservation.MemoryMb,
                // Read-only discards what a session writes, so sessions cannot see each other's data.
                AdditionalArgs: ["-read-only", "-no-boot-anim"]),
            // Bounded by its own timeout. Cancelling it would lose the id that a later stop needs.
            CancellationToken.None).ConfigureAwait(false);
        tracked.InstanceId = started.Instance?.InstanceId;
        tracked.AvdName = profile.Name;
        tracked.RuntimeSecret = assignment.RuntimeSecret;
        cancellationToken.ThrowIfCancellationRequested();
        if (!started.Succeeded)
        {
            var diagnostic = started.Diagnostics.Count > 0 ? started.Diagnostics[0] : null;
            return Describe("The emulator did not start.", diagnostic?.Message, diagnostic?.Detail);
        }

        var instanceId = started.Instance!.InstanceId;
        _reports.Enqueue(new SessionReport(
            id, SessionPhases.Starting, "Waiting for Android to boot.", Android: InfoOf(started.Instance)));

        var booted = await readiness.WaitForReadyAsync(instanceId, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (!booted.IsReady)
        {
            var diagnostic = booted.Diagnostics.Count > 0 ? booted.Diagnostics[^1] : null;
            return Describe("Android did not become ready.", diagnostic?.Message, diagnostic?.Detail);
        }

        var serial = booted.Health!.AdbSerial;
        tracked.AdbSerial = serial;
        if (devices is not null && !string.IsNullOrEmpty(serial))
        {
            await devices.PrepareAsync(serial, cancellationToken).ConfigureAwait(false);
        }

        string? appiumSessionId = null;
        string? appiumState = null;
        int? systemPort = null;
        if (_options.Appium.Enabled && appiumSessions is not null)
        {
            if (string.IsNullOrEmpty(serial))
            {
                return "The emulator's ADB serial is unknown, so a UiAutomator2 session cannot be created.";
            }

            if (string.IsNullOrWhiteSpace(assignment.RuntimeSecret))
            {
                return "This session is missing its runtime secret for Appium authorization.";
            }

            _reports.Enqueue(new SessionReport(
                id, SessionPhases.Starting, "Creating UiAutomator2 session.",
                Android: InfoOf(started.Instance, appiumState: "Creating")));

            var created = await appiumSessions
                .CreateAsync(id, instanceId, profile.Name, serial, profile.ApiLevel, assignment.RuntimeSecret, cancellationToken)
                .ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (!created.Succeeded)
            {
                var err = created.Error;
                return Describe("Appium did not create the UiAutomator2 session.", err?.Message, err?.Detail);
            }

            appiumSessionId = created.Session!.AppiumSessionId;
            systemPort = created.Session.SystemPort;
            appiumState = "Ready";
        }

        tracked.AcceptingCommands = true;
        _reports.Enqueue(new SessionReport(
            id, SessionPhases.Ready,
            Android: InfoOf(started.Instance, appiumSessionId, appiumState),
            SystemPort: systemPort));
        LogReady(id, serial);
        return await WatchAsync(instanceId, appiumSessionId is not null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Returns once the emulator or its Appium server is lost. A device that comes back in time keeps its session.</summary>
    private async Task<string> WatchAsync(Guid instanceId, bool requireAppiumServer, CancellationToken cancellationToken)
    {
        long? unhealthySince = null;
        while (true)
        {
            await Task.Delay(WatchInterval, clock, cancellationToken).ConfigureAwait(false);
            if (requireAppiumServer && appiumServer is { Current.State: AppiumServerState.Failed or AppiumServerState.Stopped or AppiumServerState.TimedOut })
            {
                return "The Appium server stopped unexpectedly.";
            }

            var health = readiness.Find(instanceId);
            var problem = health is { Diagnostics: [.., var last] } ? last.Message : null;
            switch (health?.State)
            {
                case EmulatorLifecycleState.Ready:
                    unhealthySince = null;
                    break;
                case EmulatorLifecycleState.Unhealthy:
                    unhealthySince ??= clock.GetTimestamp();
                    if (clock.GetElapsedTime(unhealthySince.Value).TotalSeconds >= _options.UnhealthySessionTimeoutSeconds)
                    {
                        return Describe("The emulator stayed unreachable.", problem, null);
                    }

                    break;
                default:
                    var mismatch = health is { Diagnostics: [.., { Code: EmulatorReadinessCode.DeviceMismatch }] };
                    return Describe(
                        mismatch ? "The emulator failed identity verification." : "The emulator stopped unexpectedly.",
                        problem,
                        null);
            }
        }
    }

    private AvdProfile? FindProfile(string? name, CancellationToken cancellationToken)
    {
        // Capability tags are lower case in the control plane; prefer the exact name where several differ only in case.
        var matches = avds.GetInventory(cancellationToken).Profiles
            .Where(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
            .ToList();
        return matches.FirstOrDefault(p => p.Name == name) ?? (matches.Count == 1 ? matches[0] : null);
    }

    private static AndroidSessionInfo InfoOf(EmulatorInstance instance, string? appiumSessionId = null, string? appiumState = null) => new(
        instance.AvdName,
        instance.InstanceId,
        instance.ConsolePort is { } port ? $"emulator-{port.ToString(CultureInfo.InvariantCulture)}" : null,
        appiumSessionId,
        appiumState);

    private static string Describe(string summary, string? message, string? detail) =>
        AndroidLogRedactor.Redact(string.Join(' ', new[] { summary, message, detail }.Where(s => !string.IsNullOrWhiteSpace(s))));

    private async Task FailAsync(Guid id, Tracked tracked, string reason)
    {
        LogFailed(id, reason);

        // Release what is held before telling anyone. A stop that fails is repeated when the session is removed.
        await CleanUpAsync(id, tracked).ConfigureAwait(false);
        _reports.Enqueue(new SessionReport(id, SessionPhases.Failed, reason));
    }

    private async Task RemoveAsync(Guid id, Tracked tracked, bool report)
    {
        try
        {
            await tracked.Cancellation.CancelAsync().ConfigureAwait(false);
            await tracked.Work.ConfigureAwait(false);

            // Otherwise the entry and the reservation stay, and the next sync tries again.
            if (await CleanUpAsync(id, tracked).ConfigureAwait(false))
            {
                _sessions.TryRemove(id, out _);
                if (report)
                {
                    _reports.Enqueue(new SessionReport(id, SessionPhases.Removed, ContainerLog: tracked.Log));
                }
            }
        }
        catch (Exception ex)
        {
            LogSessionError(ex, id);
        }
    }

    /// <summary>Stops exactly the emulator instance this session started. Safe to repeat and to call concurrently.</summary>
    private async Task<bool> CleanUpAsync(Guid id, Tracked tracked)
    {
        await tracked.CleanupGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            if (tracked.CleanedUp)
            {
                return true;
            }

            // Cleanup order:
            // 1. Stop accepting new commands immediately.
            tracked.AcceptingCommands = false;

            // 2. Stop and finalize active recording & capture final Logcat while emulator is still reachable.
            await CaptureFinalEvidenceAsync(id, tracked).ConfigureAwait(false);

            // 3. Delete Appium session & 4. Release UiAutomator2 system port.
            if (appiumSessions is not null)
            {
                await appiumSessions.DeleteAsync(id, CancellationToken.None).ConfigureAwait(false);
            }

            // 5. Stop the emulator instance this session started.
            if (tracked.InstanceId is { } instanceId)
            {
                // Not cancellable: a half-finished stop would leak the process.
                var result = await emulators.StopAsync(instanceId, CancellationToken.None).ConfigureAwait(false);
                if (!result.Stopped && !result.Diagnostics.Any(d => d.Code == EmulatorErrorCode.NotFound))
                {
                    LogStopFailed(id, instanceId);
                    return false;
                }

                tracked.Log = DiagnosticLog(result.Instance, readiness.Find(instanceId));
            }

            // 6. Release CPU/RAM/AVD reservation.
            reservations.Release(id);

            // 7. Clean temporary APK and evidence files.
            apps?.CleanupSessionTempFiles(id);
            if (evidence is not null)
            {
                await evidence.CleanupSessionAsync(id, CancellationToken.None).ConfigureAwait(false);
            }

            // 8. Mark cleanup complete.
            tracked.CleanedUp = true;
            LogCleanedUp(id, tracked.InstanceId);
            return true;
        }
        finally
        {
            tracked.CleanupGate.Release();
        }
    }

    private async Task CaptureFinalEvidenceAsync(Guid id, Tracked tracked)
    {
        if (evidence is null)
        {
            return;
        }

        try
        {
            if (evidence.GetRecordingStatus(id).Recording)
            {
                var (mp4, _) = await evidence.StopRecordingAsync(id, CancellationToken.None).ConfigureAwait(false);
                if (mp4 is { Length: > 0 } && ArtifactUploader is { } upload)
                {
                    await upload(id, "Video", mp4, "android-recording.mp4", CancellationToken.None).ConfigureAwait(false);
                }
            }
        }
        catch (Exception ex)
        {
            LogEvidenceWarning(ex, id, "recording");
        }

        if (string.IsNullOrEmpty(tracked.AdbSerial) || ArtifactUploader is not { } uploader)
        {
            return;
        }

        try
        {
            var logcat = await evidence.CaptureLogcatAsync(tracked.AdbSerial, null, CancellationToken.None).ConfigureAwait(false);
            if (logcat is { Length: > 0 })
            {
                await uploader(id, "Logcat", logcat, "logcat.txt", CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            LogEvidenceWarning(ex, id, "logcat");
        }
    }

    private static string? DiagnosticLog(EmulatorInstance? instance, EmulatorHealth? health)
    {
        if (instance is null)
        {
            return null;
        }

        var lines = instance.Diagnostics.Select(d => $"{d.Code}: {d.Message} {d.Detail}".TrimEnd())
            .Concat((health?.Diagnostics ?? []).Select(d => $"{d.At:O} {d.State} {d.Code}: {d.Message} {d.Detail}".TrimEnd()))
            .Concat(instance.RecentStdout)
            .Concat(instance.RecentStderr);
        var text = AndroidLogRedactor.Redact(string.Join('\n', lines));
        return text.Length <= MaxLogCharacters ? text : text[^MaxLogCharacters..];
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Android session {SessionId} is ready on {AdbSerial}")]
    private partial void LogReady(Guid sessionId, string? adbSerial);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Android session {SessionId} failed: {Reason}")]
    private partial void LogFailed(Guid sessionId, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Android session {SessionId} hit an unexpected error")]
    private partial void LogSessionError(Exception exception, Guid sessionId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Removing emulator of unwanted session {SessionId}")]
    private partial void LogUnwanted(Guid sessionId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not stop emulator {InstanceId} of session {SessionId}; will retry")]
    private partial void LogStopFailed(Guid sessionId, Guid instanceId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Cleaned up Android session {SessionId} (instance={InstanceId}) and released reservation")]
    private partial void LogCleanedUp(Guid sessionId, Guid? instanceId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Best-effort Android {Kind} capture failed during cleanup of session {SessionId}")]
    private partial void LogEvidenceWarning(Exception exception, Guid sessionId, string kind);
}
