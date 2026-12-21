using System.Globalization;
using CrossLab.Contracts.Extensions;
using CrossLab.Domain.Sessions;
using CrossLab.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CrossLab.Infrastructure.Extensions;

/// <summary>
/// Derives events from what is about to be saved, so that every path which ends a session or completes a run
/// is covered. Holds ids and states only.
/// </summary>
internal static class IntegrationEventCollector
{
    public static async Task<List<IntegrationEventDto>> CollectAsync(CrossLabDbContext db, CancellationToken cancellationToken)
    {
        List<IntegrationEventDto> events = [];
        foreach (var entry in db.ChangeTracker.Entries<BrowserSession>().Where(e => e.State == EntityState.Modified && !e.Entity.IsWarm).ToList())
        {
            var session = entry.Entity;
            var before = entry.Property(s => s.State).OriginalValue;
            if (before == session.State)
            {
                continue;
            }

            if (session.State == SessionState.Ready)
            {
                events.Add(ForSession(IntegrationEvents.SessionReady, session));
            }
            else if (session.IsTerminal)
            {
                events.Add(ForSession(IntegrationEvents.SessionEnded, session));
            }
        }

        foreach (var artifact in db.ChangeTracker.Entries<SessionArtifact>().Where(e => e.State == EntityState.Added).Select(e => e.Entity).ToList())
        {
            var session = db.Sessions.Local.FirstOrDefault(s => s.Id == artifact.SessionId)
                ?? await db.Sessions.IgnoreQueryFilters().AsNoTracking()
                    .FirstOrDefaultAsync(s => s.Id == artifact.SessionId, cancellationToken).ConfigureAwait(false);
            if (session is not null)
            {
                events.Add(New(IntegrationEvents.ArtifactCreated, session.OrganizationId, session.ProjectId, new()
                {
                    ["sessionId"] = session.Id.ToString(),
                    ["artifactId"] = artifact.Id.ToString(),
                    ["kind"] = artifact.Kind.ToString(),
                    ["sizeBytes"] = artifact.SizeBytes.ToString(CultureInfo.InvariantCulture),
                }));
            }
        }

        foreach (var entry in db.ChangeTracker.Entries<TestRun>().Where(e => e.State == EntityState.Modified).ToList())
        {
            if (entry.Property(r => r.Status).OriginalValue == TestRunStatus.Running && entry.Entity.Status != TestRunStatus.Running)
            {
                events.Add(New(IntegrationEvents.RunCompleted, entry.Entity.OrganizationId, entry.Entity.ProjectId, new()
                {
                    ["runId"] = entry.Entity.Id.ToString(),
                    ["name"] = entry.Entity.Name,
                    ["status"] = entry.Entity.Status.ToString(),
                    ["branch"] = entry.Entity.Branch,
                    ["commitSha"] = entry.Entity.CommitSha,
                }));
            }
        }

        foreach (var report in db.ChangeTracker.Entries<TestReport>().Where(e => e.State == EntityState.Added).Select(e => e.Entity).ToList())
        {
            var run = db.TestRuns.Local.FirstOrDefault(r => r.Id == report.TestRunId)
                ?? await db.TestRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == report.TestRunId, cancellationToken).ConfigureAwait(false);
            if (run is not null)
            {
                events.Add(New(IntegrationEvents.ResultsImported, run.OrganizationId, run.ProjectId, new()
                {
                    ["runId"] = run.Id.ToString(),
                    ["reportId"] = report.Id.ToString(),
                    ["passed"] = report.Passed.ToString(CultureInfo.InvariantCulture),
                    ["failed"] = report.Failed.ToString(CultureInfo.InvariantCulture),
                    ["skipped"] = report.Skipped.ToString(CultureInfo.InvariantCulture),
                }));
            }
        }

        return events;
    }

    private static IntegrationEventDto ForSession(string type, BrowserSession s) => New(type, s.OrganizationId, s.ProjectId, new()
    {
        ["sessionId"] = s.Id.ToString(),
        ["environmentId"] = s.EnvironmentId,
        ["state"] = s.State.ToString(),
        ["runId"] = s.TestRunId?.ToString(),
        ["testName"] = s.TestName,
    });

    private static IntegrationEventDto New(string type, Guid organizationId, Guid? projectId, Dictionary<string, string?> data) =>
        new(Guid.CreateVersion7(), type, DateTimeOffset.UtcNow, organizationId, projectId, data);
}
