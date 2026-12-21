using CrossLab.Application.Nodes;

namespace CrossLab.Api.Hosting;

/// <summary>Periodically marks nodes offline when they stop sending heartbeats.</summary>
internal sealed partial class NodeLivenessMonitor(IServiceScopeFactory scopes, ILogger<NodeLivenessMonitor> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                await using var scope = scopes.CreateSystemScope();
                var nodes = scope.ServiceProvider.GetRequiredService<NodeService>();
                var changed = await nodes.MarkStaleNodesOfflineAsync(stoppingToken).ConfigureAwait(false);
                if (changed > 0)
                {
                    LogNodesOffline(changed);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogSweepFailed(ex);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Marked {Count} node(s) offline after missed heartbeats")]
    private partial void LogNodesOffline(int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Node liveness sweep failed")]
    private partial void LogSweepFailed(Exception exception);
}
