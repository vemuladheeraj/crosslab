using CrossLab.Application.Abstractions;
using CrossLab.Domain.Sessions;
using Microsoft.EntityFrameworkCore;

namespace CrossLab.Infrastructure.Persistence.Repositories;

internal sealed class SessionRepository(CrossLabDbContext db) : ISessionRepository
{
    private static readonly SessionState[] ActiveStates =
    [
        SessionState.Requested, SessionState.Queued, SessionState.Allocating, SessionState.Starting,
        SessionState.Ready, SessionState.Running, SessionState.Stopping, SessionState.CollectingEvidence,
    ];

    public Task<BrowserSession?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        db.Sessions.FirstOrDefaultAsync(s => s.Id == id, cancellationToken);

    public async Task<IReadOnlyList<BrowserSession>> ListAsync(int limit, CancellationToken cancellationToken) =>
        await db.Sessions.AsNoTracking()
            .OrderByDescending(s => s.CreatedAt)
            .Take(limit)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public async Task<IReadOnlyList<BrowserSession>> ListFilteredAsync(
        SessionState? state,
        string? browser,
        SessionEngine? engine,
        Guid? testRunId,
        int limit,
        CancellationToken cancellationToken)
    {
        var query = db.Sessions.AsNoTracking().AsQueryable();
        if (state is { } st)
        {
            query = query.Where(s => s.State == st);
        }

        if (!string.IsNullOrWhiteSpace(browser))
        {
            var normalized = browser.Trim().ToLowerInvariant();
            query = query.Where(s => s.Browser == normalized);
        }

        if (engine is { } eng)
        {
            query = query.Where(s => s.Engine == eng);
        }

        if (testRunId is { } runId)
        {
            query = query.Where(s => s.TestRunId == runId);
        }

        return await query
            .OrderByDescending(s => s.CreatedAt)
            .Take(limit)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<BrowserSession>> ListOpenAsync(CancellationToken cancellationToken) =>
        await db.Sessions
            .Where(s => ActiveStates.Contains(s.State) || s.Cleanup == CleanupState.Pending)
            .OrderBy(s => s.CreatedAt)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public void AddTestRun(TestRun run) => db.TestRuns.Add(run);

    public Task<TestRun?> FindTestRunAsync(Guid id, CancellationToken cancellationToken) =>
        db.TestRuns.FirstOrDefaultAsync(r => r.Id == id, cancellationToken);

    public async Task<IReadOnlyList<TestRun>> ListTestRunsAsync(int limit, CancellationToken cancellationToken) =>
        await db.TestRuns.AsNoTracking()
            .OrderByDescending(r => r.StartedAt)
            .Take(limit)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public async Task<IReadOnlyList<BrowserSession>> ListSessionsForRunAsync(Guid testRunId, CancellationToken cancellationToken) =>
        await db.Sessions.AsNoTracking()
            .Where(s => s.TestRunId == testRunId)
            .OrderByDescending(s => s.CreatedAt)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public async Task<IReadOnlyList<BrowserSession>> ListSessionsForRunsAsync(
        IReadOnlyCollection<Guid> testRunIds, CancellationToken cancellationToken) =>
        await db.Sessions.AsNoTracking()
            .Where(s => s.TestRunId != null && testRunIds.Contains(s.TestRunId.Value))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public void Add(BrowserSession session) => db.Sessions.Add(session);

    public void AddEvent(SessionEvent sessionEvent) => db.SessionEvents.Add(sessionEvent);

    public async Task<IReadOnlyList<SessionEvent>> ListEventsAsync(Guid sessionId, CancellationToken cancellationToken) =>
        await db.SessionEvents.AsNoTracking()
            .Where(e => e.SessionId == sessionId)
            .OrderBy(e => e.At).ThenBy(e => e.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public void AddArtifact(SessionArtifact artifact) => db.SessionArtifacts.Add(artifact);

    public async Task<IReadOnlyList<SessionArtifact>> ListArtifactsAsync(Guid sessionId, CancellationToken cancellationToken) =>
        await db.SessionArtifacts.AsNoTracking()
            .Where(a => a.SessionId == sessionId)
            .OrderBy(a => a.CreatedAt)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public Task<SessionArtifact?> FindArtifactAsync(Guid sessionId, Guid artifactId, CancellationToken cancellationToken) =>
        db.SessionArtifacts.AsNoTracking()
            .FirstOrDefaultAsync(a => a.SessionId == sessionId && a.Id == artifactId, cancellationToken);

    public async Task<IReadOnlyList<SessionArtifact>> ListArtifactsOlderThanAsync(DateTimeOffset cutoff, CancellationToken cancellationToken) =>
        await db.SessionArtifacts
            .Where(a => a.CreatedAt < cutoff)
            .OrderBy(a => a.CreatedAt)
            .Take(500)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public void RemoveArtifact(SessionArtifact artifact) => db.SessionArtifacts.Remove(artifact);

    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConcurrencyConflictException("The session was changed by another request.", ex);
        }
    }

    public void Reset() => db.ChangeTracker.Clear();
}
