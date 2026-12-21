using CrossLab.Domain.Sessions;

namespace CrossLab.Application.Abstractions;

/// <summary>What sessions currently hold on one node, whoever they belong to.</summary>
public sealed record NodeLoad(Guid NodeId, int Sessions, double Cpu, long MemoryMb);

/// <summary>Counts for the overview and metrics. Covers what the current scope can see.</summary>
public sealed record SessionStatistics(
    IReadOnlyDictionary<SessionState, int> Open,
    IReadOnlyDictionary<SessionState, int> Finished,
    IReadOnlyList<double> StartupSeconds,
    DateTimeOffset? OldestQueuedAt,
    int RunningTestRuns);

public interface ISessionRepository
{
    Task<BrowserSession?> FindAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Newest first, filtered by optional criteria.</summary>
    Task<IReadOnlyList<BrowserSession>> ListFilteredAsync(
        SessionState? state,
        string? browser,
        SessionEngine? engine,
        Guid? testRunId,
        Guid? projectId,
        int limit,
        CancellationToken cancellationToken);

    /// <summary>Sessions that are not finished, or whose container removal is not yet confirmed.</summary>
    Task<IReadOnlyList<BrowserSession>> ListOpenAsync(CancellationToken cancellationToken);

    /// <summary>Waiting sessions of the whole organization, including projects the actor cannot see.</summary>
    Task<int> CountQueuedAsync(Guid organizationId, CancellationToken cancellationToken);

    Task<IReadOnlyList<NodeLoad>> ListNodeLoadAsync(IReadOnlyCollection<Guid> nodeIds, CancellationToken cancellationToken);

    /// <summary>Open sessions on one node across all projects and organizations, for conflict checks only.</summary>
    Task<IReadOnlyList<BrowserSession>> ListHeldOnNodeAsync(Guid nodeId, CancellationToken cancellationToken);

    /// <summary>An unused warm session that is ready. It belongs to no project, so the project filter does not apply.</summary>
    Task<BrowserSession?> FindReadyWarmAsync(Guid organizationId, string environmentId, CancellationToken cancellationToken);

    Task<bool> HasRecentWarmFailureAsync(Guid organizationId, DateTimeOffset since, CancellationToken cancellationToken);

    Task<SessionStatistics> GetStatisticsAsync(DateTimeOffset since, CancellationToken cancellationToken);

    /// <summary>Finished and cleaned up sessions that ended before <paramref name="cutoff"/>, oldest first.</summary>
    Task<IReadOnlyList<BrowserSession>> ListFinishedBeforeAsync(DateTimeOffset cutoff, int limit, CancellationToken cancellationToken);

    void Remove(BrowserSession session);

    /// <summary>Removes runs that ended before <paramref name="cutoff"/> and have no sessions left.</summary>
    Task<int> RemoveEmptyTestRunsAsync(DateTimeOffset cutoff, CancellationToken cancellationToken);

    void AddTestRun(TestRun run);

    Task<TestRun?> FindTestRunAsync(Guid id, CancellationToken cancellationToken);

    Task<IReadOnlyList<TestRun>> ListTestRunsAsync(int limit, CancellationToken cancellationToken);

    Task<IReadOnlyList<BrowserSession>> ListSessionsForRunAsync(Guid testRunId, CancellationToken cancellationToken);

    Task<IReadOnlyList<BrowserSession>> ListSessionsForRunsAsync(IReadOnlyCollection<Guid> testRunIds, CancellationToken cancellationToken);

    void Add(BrowserSession session);

    void AddEvent(SessionEvent sessionEvent);

    Task<IReadOnlyList<SessionEvent>> ListEventsAsync(Guid sessionId, CancellationToken cancellationToken);

    void AddArtifact(SessionArtifact artifact);

    Task<IReadOnlyList<SessionArtifact>> ListArtifactsAsync(Guid sessionId, CancellationToken cancellationToken);

    Task<SessionArtifact?> FindArtifactAsync(Guid sessionId, Guid artifactId, CancellationToken cancellationToken);

    /// <summary>Newest first, across every session the actor can see.</summary>
    Task<IReadOnlyList<(SessionArtifact Artifact, BrowserSession Session)>> ListRecentArtifactsAsync(
        ArtifactKind? kind, Guid? projectId, DateTimeOffset? before, int limit, CancellationToken cancellationToken);

    /// <param name="organizationId">Null for every organization.</param>
    Task<IReadOnlyList<SessionArtifact>> ListArtifactsOlderThanAsync(Guid? organizationId, DateTimeOffset cutoff, CancellationToken cancellationToken);

    void RemoveArtifact(SessionArtifact artifact);

    /// <exception cref="ConcurrencyConflictException">Another request changed a session first.</exception>
    Task SaveChangesAsync(CancellationToken cancellationToken);

    /// <summary>Forgets tracked entities so that they are re-read after a conflict.</summary>
    void Reset();
}

public sealed class ConcurrencyConflictException : Exception
{
    public ConcurrencyConflictException()
    {
    }

    public ConcurrencyConflictException(string message)
        : base(message)
    {
    }

    public ConcurrencyConflictException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
