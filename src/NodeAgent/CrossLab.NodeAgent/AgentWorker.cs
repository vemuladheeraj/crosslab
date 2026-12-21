using CrossLab.NodeAgent.Android;
using CrossLab.NodeAgent.ControlPlane;
using CrossLab.NodeAgent.Gateway;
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
    AndroidCapabilities? android = null,
    GatewayCertificate? certificate = null) : BackgroundService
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

        if (options.Value.ControlPlaneUrl is { IsLoopback: false, Scheme: "http" } plain)
        {
            LogPlainControlPlane(plain);
        }

        var retryDelay = TimeSpan.FromSeconds(1);
        var maxRetry = TimeSpan.FromSeconds(options.Value.MaxRetryDelaySeconds);
        AgentState? state = null;
        var rejected = false;
        var interval = DefaultHeartbeat;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (state is null)
                {
                    // After a failed registration the saved identity is tried again: the rejection may have been a
                    // control plane that was being restored, and a pairing code works only once.
                    var register = rejected;
                    rejected = false;
                    state = await LoadOrRegisterAsync(register, stoppingToken).ConfigureAwait(false);
                }

                identity.Current = state;

                if (certificate is { NeedsRenewal: true })
                {
                    certificate.PrepareReplacement();
                }

                var report = host.BuildHeartbeat();
                var (status, response) = await controlPlane
                    .HeartbeatAsync(state.NodeId, state.NodeSecret, report, stoppingToken)
                    .ConfigureAwait(false);

                if (status == HeartbeatStatus.Rejected)
                {
                    LogCredentialsRejected(state.NodeId);
                    rejected = true;
                    state = null;
                    identity.Current = null;
                    continue;
                }

                certificate?.Confirm(report.GatewayCertificates);
                if (response is not null)
                {
                    interval = TimeSpan.FromSeconds(response.HeartbeatIntervalSeconds);
                    if (response.RotateSecret)
                    {
                        state = await RotateAsync(state, stoppingToken).ConfigureAwait(false);
                        identity.Current = state;
                        certificate?.PrepareReplacement();
                    }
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

    private async Task<AgentState> LoadOrRegisterAsync(bool registerAgain, CancellationToken ct)
    {
        var controlPlaneUrl = options.Value.ControlPlaneUrl!;
        var saved = registerAgain ? null : await stateStore.LoadAsync(ct).ConfigureAwait(false);
        if (saved is not null && saved.ControlPlaneUrl == controlPlaneUrl)
        {
            LogResumed(saved.NodeId, stateStore.FilePath);
            return saved;
        }

        if (string.IsNullOrWhiteSpace(options.Value.RegistrationToken))
        {
            throw new InvalidOperationException("Set Agent:RegistrationToken to a pairing code from the dashboard to join this node.");
        }

        var registration = await controlPlane
            .RegisterAsync(host.BuildRegistration(), options.Value.RegistrationToken, ct)
            .ConfigureAwait(false);
        var state = new AgentState(registration.NodeId, registration.NodeSecret, controlPlaneUrl);
        await stateStore.SaveAsync(state, ct).ConfigureAwait(false);
        LogRegistered(host.NodeName, registration.NodeId, controlPlaneUrl);
        return state;
    }

    private async Task<AgentState> RotateAsync(AgentState state, CancellationToken ct)
    {
        var next = state with { NodeSecret = await controlPlane.RotateSecretAsync(state.NodeId, state.NodeSecret, ct).ConfigureAwait(false) };
        await stateStore.SaveAsync(next, ct).ConfigureAwait(false);
        LogRotated(state.NodeId);
        return next;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The control plane address {ControlPlane} uses plain HTTP: this node's secret travels unencrypted. Use https:// unless that network is private to this host")]
    private partial void LogPlainControlPlane(Uri controlPlane);

    [LoggerMessage(Level = LogLevel.Information, Message = "Replaced the secret of node {NodeId}")]
    private partial void LogRotated(Guid nodeId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Registered node '{NodeName}' as {NodeId} with control plane {ControlPlane}")]
    private partial void LogRegistered(string nodeName, Guid nodeId, Uri controlPlane);

    [LoggerMessage(Level = LogLevel.Information, Message = "Resuming as node {NodeId} (state file {StateFile})")]
    private partial void LogResumed(Guid nodeId, string stateFile);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Control plane rejected credentials for node {NodeId}; re-registering")]
    private partial void LogCredentialsRejected(Guid nodeId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Control plane unavailable; retrying in {DelaySeconds}s")]
    private partial void LogControlPlaneUnavailable(Exception exception, double delaySeconds);
}
