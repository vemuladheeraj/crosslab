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

    public async Task<IReadOnlyList<BrowserSession>> ListFilteredAsync(
        SessionState? state,
        string? browser,
        SessionEngine? engine,
        Guid? testRunId,
        Guid? projectId,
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

        if (projectId is { } project)
        {
            query = query.Where(s => s.ProjectId == project);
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

    public Task<int> CountQueuedAsync(Guid organizationId, CancellationToken cancellationToken) =>
        db.Sessions.IgnoreQueryFilters().CountAsync(
            s => s.OrganizationId == organizationId && !s.IsWarm
                && (s.State == SessionState.Queued || s.State == SessionState.Requested),
            cancellationToken);

    public async Task<IReadOnlyList<NodeLoad>> ListNodeLoadAsync(IReadOnlyCollection<Guid> nodeIds, CancellationToken cancellationToken)
    {
        var held = await db.Sessions.IgnoreQueryFilters()
            .Where(s => s.NodeId != null && nodeIds.Contains(s.NodeId.Value)
                && (ActiveStates.Contains(s.State) || s.Cleanup == CleanupState.Pending))
            .Select(s => new { NodeId = s.NodeId!.Value, s.CpuLimit, s.MemoryMb })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return held.GroupBy(h => h.NodeId)
            .Select(g => new NodeLoad(g.Key, g.Count(), g.Sum(h => h.CpuLimit), g.Sum(h => (long)h.MemoryMb)))
            .ToList();
    }

    public async Task<IReadOnlyList<BrowserSession>> ListHeldOnNodeAsync(Guid nodeId, CancellationToken cancellationToken) =>
        await db.Sessions.IgnoreQueryFilters().AsNoTracking()
            .Where(s => s.NodeId == nodeId && ActiveStates.Contains(s.State))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public Task<BrowserSession?> FindReadyWarmAsync(Guid organizationId, string environmentId, CancellationToken cancellationToken) =>
        db.Sessions.IgnoreQueryFilters()
            .Where(s => s.OrganizationId == organizationId && s.IsWarm && s.State == SessionState.Ready && s.EnvironmentId == environmentId)
            .OrderBy(s => s.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<bool> HasRecentWarmFailureAsync(Guid organizationId, DateTimeOffset since, CancellationToken cancellationToken) =>
        db.Sessions.AnyAsync(
            s => s.OrganizationId == organizationId && s.IsWarm && s.EndedAt >= since
                && (s.State == SessionState.AllocationFailed || s.State == SessionState.StartupFailed || s.State == SessionState.ExecutionFailed),
            cancellationToken);

    public async Task<SessionStatistics> GetStatisticsAsync(DateTimeOffset since, CancellationToken cancellationToken)
    {
        var open = await db.Sessions.Where(s => ActiveStates.Contains(s.State))
            .GroupBy(s => s.State).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Count, cancellationToken).ConfigureAwait(false);
        var finished = await db.Sessions.Where(s => s.EndedAt >= since && !s.IsWarm)
            .GroupBy(s => s.State).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Count, cancellationToken).ConfigureAwait(false);
        var started = await db.Sessions.Where(s => s.ReadyAt >= since && s.ReadyAt > s.CreatedAt)
            .OrderByDescending(s => s.ReadyAt).Take(1000)
            .Select(s => new { s.CreatedAt, ReadyAt = s.ReadyAt!.Value })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var oldest = await db.Sessions.Where(s => s.State == SessionState.Queued)
            .OrderBy(s => s.StateChangedAt).Select(s => (DateTimeOffset?)s.StateChangedAt)
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        var runs = await db.TestRuns.CountAsync(r => r.Status == TestRunStatus.Running, cancellationToken).ConfigureAwait(false);
        return new SessionStatistics(open, finished, started.Select(s => (s.ReadyAt - s.CreatedAt).TotalSeconds).ToList(), oldest, runs);
    }

    public async Task<IReadOnlyList<BrowserSession>> ListFinishedBeforeAsync(
        DateTimeOffset cutoff, int limit, CancellationToken cancellationToken) =>
        await db.Sessions
            .Where(s => s.EndedAt < cutoff && s.Cleanup != CleanupState.Pending)
            .OrderBy(s => s.EndedAt)
            .Take(limit)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public void Remove(BrowserSession session) => db.Sessions.Remove(session);

    public async Task<int> RemoveEmptyTestRunsAsync(DateTimeOffset cutoff, CancellationToken cancellationToken)
    {
        var old = await db.TestRuns
            .Where(r => r.EndedAt < cutoff && !db.Sessions.Any(s => s.TestRunId == r.Id))
            .OrderBy(r => r.Id)
            .Take(500)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        db.TestRuns.RemoveRange(old);
        return old.Count;
    }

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

    public async Task<IReadOnlyList<(SessionArtifact Artifact, BrowserSession Session)>> ListRecentArtifactsAsync(
        ArtifactKind? kind, Guid? projectId, DateTimeOffset? before, int limit, CancellationToken cancellationToken)
    {
        // The join applies the session filter, so only visible sessions contribute.
        var rows = await db.SessionArtifacts.AsNoTracking()
            .Where(a => (kind == null || a.Kind == kind) && (before == null || a.CreatedAt < before))
            .Join(
                db.Sessions.AsNoTracking().Where(s => projectId == null || s.ProjectId == projectId),
                a => a.SessionId, s => s.Id, (a, s) => new { a, s })
            .OrderByDescending(r => r.a.CreatedAt)
            .Take(limit)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return rows.Select(r => (r.a, r.s)).ToList();
    }

    public async Task<IReadOnlyList<SessionArtifact>> ListArtifactsOlderThanAsync(
        Guid? organizationId, DateTimeOffset cutoff, CancellationToken cancellationToken) =>
        await db.SessionArtifacts
            .Where(a => a.CreatedAt < cutoff
                && (organizationId == null || db.Sessions.Any(s => s.Id == a.SessionId && s.OrganizationId == organizationId)))
            .OrderBy(a => a.CreatedAt)
            .Take(500)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public void RemoveArtifact(SessionArtifact artifact) => db.SessionArtifacts.Remove(artifact);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveAsync(cancellationToken);

    public void Reset() => db.ChangeTracker.Clear();
}
