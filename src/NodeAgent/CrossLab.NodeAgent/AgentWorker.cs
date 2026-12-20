using CrossLab.NodeAgent.Android;
using CrossLab.NodeAgent.ControlPlane;
using CrossLab.NodeAgent.Host;
using CrossLab.NodeAgent.State;
using Microsoft.Extensions.Options;

namespace CrossLab.NodeAgent;

/// <summary>Registers this machine with the control plane and keeps it alive with heartbeats.</summary>
internal sealed partial class AgentWorker(
    ControlPlaneClient controlPlane,
    AgentStateStore stateStore,
    HostInfoProvider host,
    AgentIdentity identity,
    IOptions<AgentOptions> options,
    ILogger<AgentWorker> logger,
    AndroidCapabilities? android = null) : BackgroundService
{
    private static readonly TimeSpan DefaultHeartbeat = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan InitialDiscoveryWait = TimeSpan.FromSeconds(10);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (android is not null)
        {
            // Avoid overwriting persisted Android capability tags with an empty heartbeat on agent startup/restart.
            await Task.WhenAny(android.InitialRefreshCompleted, Task.Delay(InitialDiscoveryWait, stoppingToken)).ConfigureAwait(false);
        }

        var retryDelay = TimeSpan.FromSeconds(1);
        var maxRetry = TimeSpan.FromSeconds(options.Value.MaxRetryDelaySeconds);
        AgentState? state = null;
        var interval = DefaultHeartbeat;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                state ??= await LoadOrRegisterAsync(stoppingToken).ConfigureAwait(false);
                identity.Current = state;

                var (status, response) = await controlPlane
                    .HeartbeatAsync(state.NodeId, state.NodeSecret, host.BuildHeartbeat(), stoppingToken)
                    .ConfigureAwait(false);

                if (status == HeartbeatStatus.Rejected)
                {
                    LogCredentialsRejected(state.NodeId);
                    stateStore.Clear();
                    state = null;
                    identity.Current = null;
                    continue;
                }

                if (response is not null)
                {
                    interval = TimeSpan.FromSeconds(response.HeartbeatIntervalSeconds);
                }

                retryDelay = TimeSpan.FromSeconds(1);
                await Task.Delay(interval, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TaskCanceledException)
            {
                LogControlPlaneUnavailable(ex, retryDelay.TotalSeconds);
                await Task.Delay(retryDelay, stoppingToken).ConfigureAwait(false);
                retryDelay = TimeSpan.FromSeconds(Math.Min(retryDelay.TotalSeconds * 2, maxRetry.TotalSeconds));
            }
        }
    }

    private async Task<AgentState> LoadOrRegisterAsync(CancellationToken ct)
    {
        var controlPlaneUrl = options.Value.ControlPlaneUrl!;
        var saved = await stateStore.LoadAsync(ct).ConfigureAwait(false);
        if (saved is not null && saved.ControlPlaneUrl == controlPlaneUrl)
        {
            LogResumed(saved.NodeId, stateStore.FilePath);
            return saved;
        }

        var registration = await controlPlane
            .RegisterAsync(host.BuildRegistration(), options.Value.RegistrationToken, ct)
            .ConfigureAwait(false);
        var state = new AgentState(registration.NodeId, registration.NodeSecret, controlPlaneUrl);
        await stateStore.SaveAsync(state, ct).ConfigureAwait(false);
        LogRegistered(host.NodeName, registration.NodeId, controlPlaneUrl);
        return state;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Registered node '{NodeName}' as {NodeId} with control plane {ControlPlane}")]
    private partial void LogRegistered(string nodeName, Guid nodeId, Uri controlPlane);

    [LoggerMessage(Level = LogLevel.Information, Message = "Resuming as node {NodeId} (state file {StateFile})")]
    private partial void LogResumed(Guid nodeId, string stateFile);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Control plane rejected credentials for node {NodeId}; re-registering")]
    private partial void LogCredentialsRejected(Guid nodeId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Control plane unavailable; retrying in {DelaySeconds}s")]
    private partial void LogControlPlaneUnavailable(Exception exception, double delaySeconds);
}
