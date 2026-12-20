using CrossLab.Domain.Sessions;

namespace CrossLab.Application.Abstractions;

public interface ISessionRepository
{
    Task<BrowserSession?> FindAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Newest first.</summary>
    Task<IReadOnlyList<BrowserSession>> ListAsync(int limit, CancellationToken cancellationToken);

    /// <summary>Newest first, filtered by optional criteria.</summary>
    Task<IReadOnlyList<BrowserSession>> ListFilteredAsync(
        SessionState? state,
        string? browser,
        SessionEngine? engine,
        Guid? testRunId,
        int limit,
        CancellationToken cancellationToken);

    /// <summary>Sessions that are not finished, or whose container removal is not yet confirmed.</summary>
    Task<IReadOnlyList<BrowserSession>> ListOpenAsync(CancellationToken cancellationToken);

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

    Task<IReadOnlyList<SessionArtifact>> ListArtifactsOlderThanAsync(DateTimeOffset cutoff, CancellationToken cancellationToken);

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
