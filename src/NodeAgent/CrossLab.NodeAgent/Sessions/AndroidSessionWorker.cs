using CrossLab.NodeAgent.Android;
using Microsoft.Extensions.Options;

namespace CrossLab.NodeAgent.Sessions;

/// <summary>
/// Recovers emulators when the agent starts and stops them when it shuts down. Registered last, so that it
/// is stopped first and nothing new is started while the agent is going away.
/// </summary>
internal sealed partial class AndroidSessionWorker(
    AndroidSessionSupervisor supervisor,
    IOptions<AndroidOptions> options,
    ILogger<AndroidSessionWorker> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!options.Value.Enabled)
        {
            return;
        }

        try
        {
            await supervisor.RecoverAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // Browser sessions must work even if Android recovery does not; it is retried on the next sync.
            LogRecoveryFailed(ex);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => supervisor.ShutdownAsync(cancellationToken);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Android emulator recovery failed")]
    private partial void LogRecoveryFailed(Exception exception);
}
