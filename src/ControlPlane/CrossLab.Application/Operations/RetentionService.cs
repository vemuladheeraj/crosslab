using CrossLab.Application.Abstractions;
using CrossLab.Application.Identity;
using CrossLab.Application.Sessions;
using Microsoft.Extensions.Options;

namespace CrossLab.Application.Operations;

/// <summary>
/// Deletes what is past its keeping time. Evidence follows each organization's setting; sessions, sign-ins and
/// the audit trail follow the installation's. Runs in the system scope, in small batches.
/// </summary>
public sealed class RetentionService(
    ISessionRepository sessions,
    IOrganizationRepository organizations,
    IUserRepository users,
    IAuditRepository audit,
    IArtifactStore store,
    ArtifactService artifacts,
    IOptions<RetentionOptions> options,
    TimeProvider clock)
{
    private const int Batch = 200;

    public async Task ApplyAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        foreach (var organization in await organizations.ListAsync(cancellationToken).ConfigureAwait(false))
        {
            await artifacts.ApplyRetentionAsync(organization.Id, organization.RetentionDays, cancellationToken).ConfigureAwait(false);
        }

        foreach (var session in await sessions.ListFinishedBeforeAsync(
            now.AddDays(-options.Value.SessionDays), Batch, cancellationToken).ConfigureAwait(false))
        {
            foreach (var artifact in await sessions.ListArtifactsAsync(session.Id, cancellationToken).ConfigureAwait(false))
            {
                store.Delete(session.Id, artifact.Id);
            }

            sessions.Remove(session);
        }

        await sessions.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await sessions.RemoveEmptyTestRunsAsync(now.AddDays(-options.Value.SessionDays), cancellationToken).ConfigureAwait(false);
        await sessions.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        // A day of grace keeps the difference between "expired" and "unknown" visible while somebody asks.
        await users.PurgeExpiredAsync(now.AddDays(-1), cancellationToken).ConfigureAwait(false);
        await audit.PurgeAsync(now.AddDays(-options.Value.AuditDays), cancellationToken).ConfigureAwait(false);
    }
}
