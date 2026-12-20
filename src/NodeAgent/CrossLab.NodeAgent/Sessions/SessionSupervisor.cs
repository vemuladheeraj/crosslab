using System.Collections.Concurrent;
using CrossLab.Contracts.Sessions;
using CrossLab.NodeAgent.Runtime;

namespace CrossLab.NodeAgent.Sessions;

/// <summary>What the gateway needs to route traffic to one session.</summary>
public sealed record LiveSession(string RuntimeSecret, RuntimeEndpoints Endpoints);

/// <summary>
/// Makes the containers on this machine match what the control plane asks for, and queues reports
/// about what happened. It keeps no state that it cannot rebuild from Docker and the next sync.
/// </summary>
public sealed partial class SessionSupervisor(IBrowserRuntime runtime, IBrowserProbe probe, ILogger<SessionSupervisor> logger) : IDisposable
{
    public Func<Guid, string, byte[], string, CancellationToken, Task>? ArtifactUploader { get; set; }
    private sealed class Tracked : IDisposable
    {
        public CancellationTokenSource Cancellation { get; } = new();

        public Task? Provisioning { get; set; }

        /// <summary>Ready or failed was reported; do not provision again.</summary>
        public bool Settled { get; set; }

        public string? RuntimeSecret { get; set; }

        public void Dispose() => Cancellation.Dispose();
    }

    private readonly ConcurrentDictionary<Guid, Tracked> _sessions = new();
    private readonly ConcurrentDictionary<Guid, LiveSession> _live = new();
    private readonly ConcurrentQueue<SessionReport> _reports = new();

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

    public async Task<LiveSession?> FindLiveAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        if (_live.TryGetValue(sessionId, out var live))
        {
            return live;
        }

        if (!_sessions.TryGetValue(sessionId, out var tracked) || tracked.RuntimeSecret is not { } secret
            || await runtime.GetEndpointsAsync(sessionId, cancellationToken).ConfigureAwait(false) is not { } endpoints)
        {
            return null;
        }

        return _live[sessionId] = new LiveSession(secret, endpoints);
    }

    public async Task ReconcileAsync(IReadOnlyList<SessionAssignment> assignments, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(assignments);
        var instances = (await runtime.ListAsync(cancellationToken).ConfigureAwait(false))
            .ToDictionary(i => i.SessionId);

        foreach (var assignment in assignments)
        {
            var id = assignment.SessionId;
            if (assignment.Action != SessionActions.Run)
            {
                await RemoveAsync(id, report: true, cancellationToken).ConfigureAwait(false);
                continue;
            }

            var tracked = _sessions.GetOrAdd(id, _ => new Tracked());
            tracked.RuntimeSecret = assignment.RuntimeSecret;
            if (tracked.Provisioning is { IsCompleted: false })
            {
                continue;
            }

            var exists = instances.TryGetValue(id, out var instance);
            if (exists && !instance!.Running)
            {
                ReportFailureOnce(id, tracked, "The browser container exited.");
            }
            else if (!exists && (assignment.Provisioned || tracked.Settled))
            {
                ReportFailureOnce(id, tracked, "The browser container disappeared.");
            }
            else if (!assignment.Provisioned && !tracked.Settled)
            {
                var token = tracked.Cancellation.Token;
                tracked.Provisioning = Task.Run(() => ProvisionAsync(assignment, tracked, exists, token), CancellationToken.None);
            }
        }

        var wanted = assignments.Select(a => a.SessionId).ToHashSet();
        foreach (var orphan in instances.Keys.Concat(_sessions.Keys).Distinct().Where(id => !wanted.Contains(id)).ToList())
        {
            LogOrphan(orphan);
            await RemoveAsync(orphan, report: false, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Used when the control plane has been unreachable for too long.</summary>
    public async Task RemoveAllAsync(CancellationToken cancellationToken)
    {
        var ids = (await runtime.ListAsync(cancellationToken).ConfigureAwait(false))
            .Select(i => i.SessionId)
            .Concat(_sessions.Keys)
            .Distinct()
            .ToList();
        foreach (var id in ids)
        {
            await RemoveAsync(id, report: false, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Waits for background provisioning; used by tests.</summary>
    internal Task WaitForProvisioningAsync() =>
        Task.WhenAll(_sessions.Values.Select(t => t.Provisioning ?? Task.CompletedTask));

    public void Dispose()
    {
        foreach (var tracked in _sessions.Values)
        {
            tracked.Dispose();
        }
    }

    private async Task ProvisionAsync(SessionAssignment assignment, Tracked tracked, bool alreadyStarted, CancellationToken cancellationToken)
    {
        var id = assignment.SessionId;
        try
        {
            var secret = assignment.RuntimeSecret ?? throw new InvalidOperationException("The session has no runtime secret.");
            if (!alreadyStarted)
            {
                _reports.Enqueue(new SessionReport(id, SessionPhases.Starting, "Creating the browser container."));
                await runtime.StartAsync(assignment, cancellationToken).ConfigureAwait(false);
            }

            var endpoints = await runtime.GetEndpointsAsync(id, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException("The browser container stopped during startup.");
            var isPlaywright = string.Equals(assignment.Engine, "Playwright", StringComparison.OrdinalIgnoreCase);
            string? driverSessionId = null;
            if (isPlaywright)
            {
                await probe.WaitUntilPlaywrightReadyAsync(endpoints, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await probe.WaitUntilReadyAsync(endpoints, secret, cancellationToken).ConfigureAwait(false);
                driverSessionId = assignment.Mode == "Manual"
                    ? await probe.OpenBrowserAsync(endpoints, secret, assignment.Browser, cancellationToken).ConfigureAwait(false)
                    : null;
            }

            _live[id] = new LiveSession(secret, endpoints);
            tracked.Settled = true;
            _reports.Enqueue(new SessionReport(id, SessionPhases.Ready, WebDriverSessionId: driverSessionId));
            LogReady(id);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The session is being removed.
        }
        catch (Exception ex)
        {
            LogStartFailed(ex, id);
            ReportFailureOnce(id, tracked, ex.Message);
        }
    }

    private void ReportFailureOnce(Guid id, Tracked tracked, string message)
    {
        tracked.Settled = true;
        _live.TryRemove(id, out _);
        _reports.Enqueue(new SessionReport(id, SessionPhases.Failed, message));
    }

    private async Task RemoveAsync(Guid id, bool report, CancellationToken cancellationToken)
    {
        if (_sessions.TryRemove(id, out var tracked))
        {
            await tracked.Cancellation.CancelAsync().ConfigureAwait(false);
            if (tracked.Provisioning is { } provisioning)
            {
                await provisioning.ConfigureAwait(false);
            }

            tracked.Dispose();
        }

        // After provisioning has ended, so that it cannot add the entry back.
        _live.TryRemove(id, out _);

        try
        {
            if (report && ArtifactUploader is { } uploader)
            {
                try
                {
                    if (await runtime.GetVideoAsync(id, cancellationToken).ConfigureAwait(false) is { Length: > 0 } video)
                    {
                        await uploader(id, "Video", video, "session.mp4", cancellationToken).ConfigureAwait(false);
                    }
                }
                catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
                {
                    LogVideoUploadFailed(ex, id);
                }
            }

            var log = report ? await runtime.GetLogAsync(id, cancellationToken).ConfigureAwait(false) : null;
            await runtime.RemoveAsync(id, cancellationToken).ConfigureAwait(false);
            if (report)
            {
                _reports.Enqueue(new SessionReport(id, SessionPhases.Removed, ContainerLog: log));
            }
        }
        catch (InvalidOperationException ex)
        {
            // Not reported as removed, so it is attempted again on the next sync.
            LogRemoveFailed(ex, id);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Session {SessionId} is ready")]
    private partial void LogReady(Guid sessionId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Session {SessionId} failed to start")]
    private partial void LogStartFailed(Exception exception, Guid sessionId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Removing container of unwanted session {SessionId}")]
    private partial void LogOrphan(Guid sessionId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not remove session {SessionId}; will retry")]
    private partial void LogRemoveFailed(Exception exception, Guid sessionId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not upload video for session {SessionId}")]
    private partial void LogVideoUploadFailed(Exception exception, Guid sessionId);
}
