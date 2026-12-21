using System.Globalization;
using CrossLab.Application.Abstractions;
using CrossLab.Application.Sessions;
using CrossLab.Contracts.Operations;
using CrossLab.Infrastructure.Artifacts;
using CrossLab.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace CrossLab.Infrastructure.Extensions;

internal sealed class InstallationProbe(
    CrossLabDbContext db, LocalArtifactStore store, IOptions<SessionOptions> sessions,
    IConfiguration configuration, IHostEnvironment environment) : IInstallationProbe
{
    /// <summary>The public example value from .env.example and docker-compose.yml.</summary>
    private const string ExampleToken = "dev-registration-token-change-me";
    private const long LowDiskMb = 5 * 1024;

    public async Task<IReadOnlyList<DiagnosticCheckDto>> CheckAsync(CancellationToken cancellationToken) =>
        [await CheckDatabaseAsync(cancellationToken).ConfigureAwait(false), .. CheckStorage(), .. CheckConfiguration()];

    private async Task<DiagnosticCheckDto> CheckDatabaseAsync(CancellationToken cancellationToken)
    {
        var pending = db.Database.IsRelational()
            ? (await db.Database.GetPendingMigrationsAsync(cancellationToken).ConfigureAwait(false)).Count()
            : 0;
        return pending == 0
            ? Check("database", "Database", DiagnosticStatus.Ok, "Connected, and its schema is up to date.")
            : Check("database", "Database", DiagnosticStatus.Error, $"{pending} database migrations have not been applied.",
                "Back up the database, set Database:MigrateOnStartup to true and restart the API.");
    }

    private IEnumerable<DiagnosticCheckDto> CheckStorage()
    {
        var (writable, freeMb) = store.Probe();
        var free = (freeMb / 1024.0).ToString("0.#", CultureInfo.InvariantCulture) + " GB";
        yield return !writable
            ? Check("storage", "Evidence storage", DiagnosticStatus.Error, "Evidence cannot be written.",
                "Give the API's user write access to the folder in Artifacts:Directory.")
            : freeMb < LowDiskMb
                ? Check("storage", "Evidence storage", DiagnosticStatus.Warning, $"Only {free} is free for evidence.", "Shorten the retention or add disk space.")
                : Check("storage", "Evidence storage", DiagnosticStatus.Ok, $"Writable, {free} free.");
        yield return store.IsEncrypting
            ? Check("storage.encryption", "Evidence storage", DiagnosticStatus.Ok, "Evidence files are encrypted.")
            : Check("storage.encryption", "Evidence storage", DiagnosticStatus.Warning, "Evidence files are not encrypted.",
                "Set Artifacts:EncryptionKey; see the deployment guide.");
    }

    private IEnumerable<DiagnosticCheckDto> CheckConfiguration()
    {
        var url = sessions.Value.PublicUrl;
        yield return url.IsLoopback
            ? Check("config.url", "Configuration", DiagnosticStatus.Ok, "Reachable from this machine only.")
            : url.Scheme == Uri.UriSchemeHttps
                ? Check("config.url", "Configuration", DiagnosticStatus.Ok, "Tests connect over HTTPS.")
                : Check("config.url", "Configuration", DiagnosticStatus.Error, "Tests connect over plain HTTP, which exposes session credentials.",
                    "Put HTTPS in front and set Sessions:PublicUrl to the https address.");
        if (configuration["Nodes:RegistrationToken"] == ExampleToken && !environment.IsDevelopment())
        {
            yield return Check("config.registration-token", "Configuration", DiagnosticStatus.Error, "The registration token is the public example value.",
                "Set CROSSLAB_REGISTRATION_TOKEN to a random value and restart the API and agents, or use pairing codes only.");
        }
    }

    private static DiagnosticCheckDto Check(string id, string area, string status, string summary, string? action = null) =>
        new(id, area, null, status, summary, action);
}
