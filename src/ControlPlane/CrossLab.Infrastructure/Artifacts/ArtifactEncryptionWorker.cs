using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CrossLab.Infrastructure.Artifacts;

/// <summary>Says at start whether evidence is encrypted, and moves older files to the current key.</summary>
internal sealed partial class ArtifactEncryptionWorker(LocalArtifactStore store, ILogger<ArtifactEncryptionWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!store.IsEncrypting)
        {
            LogNotEncrypted();
        }

        try
        {
            var (converted, failed, plain) = await Task.Run(() => store.ConvertAsync(stoppingToken), stoppingToken).ConfigureAwait(false);
            if (converted > 0)
            {
                LogConverted(converted);
            }

            if (failed > 0)
            {
                LogFailed(failed);
            }

            if (plain > 0 && store.IsEncrypting)
            {
                LogRefused(plain);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Continues at the next start.
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogScanFailed(ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Evidence files are stored without encryption. Set Artifacts:EncryptionKey, or encrypt the disk")]
    private partial void LogNotEncrypted();

    [LoggerMessage(Level = LogLevel.Information, Message = "Encrypted {Count} evidence files with the current key")]
    private partial void LogConverted(int count);

    [LoggerMessage(Level = LogLevel.Error, Message = "{Count} evidence files could not be moved to the current key: damaged, in use, or their key is not configured")]
    private partial void LogFailed(int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Count} evidence files are not encrypted and are refused. Start once with Artifacts:RequireEncryption=false to encrypt them")]
    private partial void LogRefused(int count);

    [LoggerMessage(Level = LogLevel.Error, Message = "The evidence folder could not be checked")]
    private partial void LogScanFailed(Exception exception);
}
