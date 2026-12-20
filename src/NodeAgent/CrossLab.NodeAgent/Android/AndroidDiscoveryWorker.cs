using Microsoft.Extensions.Options;

namespace CrossLab.NodeAgent.Android;

/// <summary>Periodically refreshes Android host capabilities without blocking or crashing the agent.</summary>
internal sealed partial class AndroidDiscoveryWorker(
    AndroidCapabilities capabilities,
    IOptions<AndroidOptions> options,
    ILogger<AndroidDiscoveryWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            return;
        }

        var interval = TimeSpan.FromSeconds(Math.Clamp(options.Value.RefreshIntervalSeconds, 15, 3600));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await capabilities.RefreshAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                LogDiscoveryFailed(ex);
            }

            try
            {
                await Task.Delay(interval, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Android host capability discovery failed; agent continues normally")]
    private partial void LogDiscoveryFailed(Exception exception);
}
