using CrossLab.Application.Operations;
using CrossLab.Application.Sessions;
using Microsoft.Extensions.Options;
using SessionOptions = CrossLab.Application.Sessions.SessionOptions;

namespace CrossLab.Api.Hosting;

/// <summary>Drives <see cref="SessionCoordinator"/> and evidence retention.</summary>
internal sealed partial class SessionCoordinatorService(
    IServiceScopeFactory scopes,
    IOptions<SessionOptions> options,
    TimeProvider clock,
    ILogger<SessionCoordinatorService> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan RetentionInterval = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.CoordinatorEnabled)
        {
            return;
        }

        var nextRetention = clock.GetUtcNow();
        using var timer = new PeriodicTimer(Interval);
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                await using var scope = scopes.CreateSystemScope();
                await scope.ServiceProvider.GetRequiredService<SessionCoordinator>()
                    .TickAsync(stoppingToken).ConfigureAwait(false);

                if (clock.GetUtcNow() >= nextRetention)
                {
                    nextRetention = clock.GetUtcNow() + RetentionInterval;
                    await scope.ServiceProvider.GetRequiredService<RetentionService>()
                        .ApplyAsync(stoppingToken).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                LogTickFailed(ex);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Session coordination pass failed")]
    private partial void LogTickFailed(Exception exception);
}
