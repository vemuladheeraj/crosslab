using Microsoft.Extensions.Options;

namespace CrossLab.NodeAgent.Android;

/// <summary>
/// Recovers any orphaned CrossLab-owned Appium server on startup, runs discovery, starts Appium when
/// explicitly enabled with all prerequisites met, and stops it gracefully on shutdown.
/// </summary>
internal sealed partial class AppiumWorker(
    IAppiumServerService server,
    UiAutomator2SystemPortAllocator ports,
    AndroidCapabilities capabilities,
    IOptions<AndroidOptions> options,
    ILogger<AppiumWorker> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!options.Value.Enabled || !options.Value.Appium.Enabled)
        {
            return;
        }

        server.StateChanged += OnStateChanged;

        try
        {
            var recovered = await server.RecoverOrphanAsync(cancellationToken).ConfigureAwait(false);
            if (recovered is null || recovered.Outcome != AppiumRecoveryOutcome.StillRunning)
            {
                await ports.ClearStaleAsync().ConfigureAwait(false);
            }

            await capabilities.RefreshAsync(cancellationToken).ConfigureAwait(false);

            var report = capabilities.CurrentAppiumReport;
            if (report is { CanStartServer: true })
            {
                var result = await server.StartAsync(report, cancellationToken).ConfigureAwait(false);
                if (!result.Succeeded)
                {
                    var diag = result.Diagnostics.Count > 0 ? result.Diagnostics[0] : null;
                    LogStartupSkipped(diag?.Code.ToString() ?? "Unknown", diag?.Message ?? "Appium failed to start.");
                }
            }
            else
            {
                LogPrerequisitesMissing(
                    report?.NodeJs.State ?? AndroidCapabilityState.Unknown,
                    report?.Appium.State ?? AndroidCapabilityState.Unknown,
                    report?.UiAutomator2.Check.State ?? AndroidCapabilityState.Unknown);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Agent startup was cancelled.
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // Appium issues must never prevent the agent from serving browser or emulator sessions.
            LogAppiumError(ex);
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        server.StateChanged -= OnStateChanged;
        await server.StopAsync(cancellationToken).ConfigureAwait(false);
    }

    private void OnStateChanged(object? sender, AppiumServerState state) =>
        capabilities.SetAppiumServerRunning(state == AppiumServerState.Ready);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Appium server was not started ({Code}): {Message}")]
    private partial void LogStartupSkipped(string code, string message);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Appium remains inactive due to missing/unsupported prerequisites (node={Node}, appium={Appium}, uiautomator2={Driver})")]
    private partial void LogPrerequisitesMissing(
        AndroidCapabilityState node, AndroidCapabilityState appium, AndroidCapabilityState driver);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Appium startup encountered an error; agent continues normally")]
    private partial void LogAppiumError(Exception exception);
}
