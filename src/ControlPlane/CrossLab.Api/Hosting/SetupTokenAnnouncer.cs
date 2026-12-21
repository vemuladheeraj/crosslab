using CrossLab.Application.Abstractions;
using CrossLab.Application.Identity;

namespace CrossLab.Api.Hosting;

/// <summary>Tells the operator how to create the first account while none exists.</summary>
internal sealed partial class SetupTokenAnnouncer(
    IServiceScopeFactory scopes, SetupGate setup, ILogger<SetupTokenAnnouncer> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = scopes.CreateSystemScope();
            if (await scope.ServiceProvider.GetRequiredService<IUserRepository>().AnyAsync(stoppingToken).ConfigureAwait(false))
            {
                return;
            }

            if (setup.IsGenerated)
            {
                LogGenerated(setup.Token);
            }
            else
            {
                LogConfigured();
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogUnknown(ex);
        }
    }

    // Deliberately logged: it exists only until the first account does, and reading the log proves control of the host.
    [LoggerMessage(Level = LogLevel.Warning, Message = "No account exists yet. Create the first one in the dashboard with this setup token: {SetupToken}")]
    private partial void LogGenerated(string setupToken);

    [LoggerMessage(Level = LogLevel.Information, Message = "No account exists yet. Create the first one with the configured Auth:SetupToken")]
    private partial void LogConfigured();

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not check whether an account exists")]
    private partial void LogUnknown(Exception exception);
}
