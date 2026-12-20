using CrossLab.Contracts.Sessions;
using CrossLab.NodeAgent.Android;
using CrossLab.NodeAgent.ControlPlane;
using CrossLab.NodeAgent.Runtime;
using CrossLab.NodeAgent.State;
using Microsoft.Extensions.Options;

namespace CrossLab.NodeAgent.Sessions;

/// <summary>Exchanges session reports and assignments with the control plane every few seconds.</summary>
internal sealed partial class SessionSyncWorker(
    ControlPlaneClient controlPlane,
    AgentIdentity identity,
    RuntimeCapabilities capabilities,
    SessionSupervisor supervisor,
    AndroidSessionSupervisor android,
    AndroidCapabilities androidCapabilities,
    IOptions<RuntimeOptions> options,
    TimeProvider clock,
    ILogger<SessionSyncWorker> logger) : BackgroundService
{
    private const int MaxReportsPerSync = 20;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        Func<Guid, string, byte[], string, CancellationToken, Task> uploader = (sessionId, kind, content, fileName, ct) =>
            identity.Current is { } current
                ? controlPlane.UploadArtifactAsync(current.NodeId, current.NodeSecret, sessionId, kind, content, fileName, ct)
                : Task.CompletedTask;
        supervisor.ArtifactUploader = uploader;
        android.ArtifactUploader = uploader;

        var interval = TimeSpan.FromSeconds(2);
        var lastContact = clock.GetUtcNow();
        var leaseExpired = false;
        var nextDiscovery = clock.GetUtcNow();

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (clock.GetUtcNow() >= nextDiscovery)
                {
                    if (options.Value.Enabled)
                    {
                        await capabilities.RefreshAsync(stoppingToken).ConfigureAwait(false);
                    }

                    nextDiscovery = clock.GetUtcNow().AddSeconds(30);
                }

                if (HostsSessions() && identity.Current is { } state)
                {
                    var reports = supervisor.TakeReports(MaxReportsPerSync);
                    var androidReports = android.TakeReports(MaxReportsPerSync);
                    NodeSyncResponse response;
                    try
                    {
                        response = await controlPlane
                            .SyncSessionsAsync(
                                state.NodeId, state.NodeSecret, new NodeSyncRequest([.. reports, .. androidReports]), stoppingToken)
                            .ConfigureAwait(false);
                    }
                    catch
                    {
                        supervisor.ReturnReports(reports);
                        android.ReturnReports(androidReports);
                        throw;
                    }

                    lastContact = clock.GetUtcNow();
                    leaseExpired = false;
                    interval = TimeSpan.FromSeconds(Math.Clamp(response.SyncIntervalSeconds, 1, 60));
                    await ReconcileAndroidAsync([.. response.Sessions.Where(IsAndroid)], stoppingToken).ConfigureAwait(false);
                    if (capabilities.Current.Count > 0)
                    {
                        await supervisor
                            .ReconcileAsync([.. response.Sessions.Where(s => !IsAndroid(s))], stoppingToken)
                            .ConfigureAwait(false);
                    }
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                LogSyncFailed(ex);
            }

            if (!leaseExpired && (clock.GetUtcNow() - lastContact).TotalSeconds >= options.Value.ControlPlaneLeaseSeconds
                && HostsSessions())
            {
                leaseExpired = await TryRemoveAllAsync(stoppingToken).ConfigureAwait(false);
            }

            await Task.Delay(interval, stoppingToken).ConfigureAwait(false);
        }
    }

    /// <summary>Neither runtime's faults may keep the other from being reconciled.</summary>
    private async Task ReconcileAndroidAsync(IReadOnlyList<SessionAssignment> assignments, CancellationToken cancellationToken)
    {
        try
        {
            await android.ReconcileAsync(assignments, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            LogSyncFailed(ex);
        }
    }

    private bool HostsSessions() =>
        capabilities.Current.Count > 0
        || androidCapabilities.CurrentReport is { IsRuntimeAvailable: true }
        || android.HasSessions;

    private static bool IsAndroid(SessionAssignment assignment) =>
        string.Equals(assignment.Engine, "Android", StringComparison.OrdinalIgnoreCase);

    private async Task<bool> TryRemoveAllAsync(CancellationToken cancellationToken)
    {
        try
        {
            LogLeaseExpired(options.Value.ControlPlaneLeaseSeconds);
            await android.RemoveAllAsync(cancellationToken).ConfigureAwait(false);
            if (capabilities.Current.Count > 0)
            {
                await supervisor.RemoveAllAsync(cancellationToken).ConfigureAwait(false);
            }

            return true;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            LogSyncFailed(ex);
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Session sync failed")]
    private partial void LogSyncFailed(Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No contact with the control plane for {Seconds}s; removing all sessions")]
    private partial void LogLeaseExpired(int seconds);
}
