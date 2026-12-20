using CrossLab.Contracts.Sessions;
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
    IOptions<RuntimeOptions> options,
    TimeProvider clock,
    ILogger<SessionSyncWorker> logger) : BackgroundService
{
    private const int MaxReportsPerSync = 20;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            return;
        }

        supervisor.ArtifactUploader = (sessionId, kind, content, fileName, ct) =>
            identity.Current is { } current
                ? controlPlane.UploadArtifactAsync(current.NodeId, current.NodeSecret, sessionId, kind, content, fileName, ct)
                : Task.CompletedTask;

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
                    await capabilities.RefreshAsync(stoppingToken).ConfigureAwait(false);
                    nextDiscovery = clock.GetUtcNow().AddSeconds(30);
                }

                if (capabilities.Current.Count > 0 && identity.Current is { } state)
                {
                    var reports = supervisor.TakeReports(MaxReportsPerSync);
                    NodeSyncResponse response;
                    try
                    {
                        response = await controlPlane
                            .SyncSessionsAsync(state.NodeId, state.NodeSecret, new NodeSyncRequest(reports), stoppingToken)
                            .ConfigureAwait(false);
                    }
                    catch
                    {
                        supervisor.ReturnReports(reports);
                        throw;
                    }

                    lastContact = clock.GetUtcNow();
                    leaseExpired = false;
                    interval = TimeSpan.FromSeconds(Math.Clamp(response.SyncIntervalSeconds, 1, 60));
                    await supervisor.ReconcileAsync(response.Sessions, stoppingToken).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                LogSyncFailed(ex);
            }

            if (!leaseExpired && (clock.GetUtcNow() - lastContact).TotalSeconds >= options.Value.ControlPlaneLeaseSeconds
                && capabilities.Current.Count > 0)
            {
                leaseExpired = await TryRemoveAllAsync(stoppingToken).ConfigureAwait(false);
            }

            await Task.Delay(interval, stoppingToken).ConfigureAwait(false);
        }
    }

    private async Task<bool> TryRemoveAllAsync(CancellationToken cancellationToken)
    {
        try
        {
            LogLeaseExpired(options.Value.ControlPlaneLeaseSeconds);
            await supervisor.RemoveAllAsync(cancellationToken).ConfigureAwait(false);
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

    [LoggerMessage(Level = LogLevel.Warning, Message = "No contact with the control plane for {Seconds}s; removing all session containers")]
    private partial void LogLeaseExpired(int seconds);
}
