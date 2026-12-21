using CrossLab.Application.Abstractions;
using CrossLab.Contracts.Sessions;
using CrossLab.Domain.Sessions;

namespace CrossLab.UnitTests;

internal sealed class FakeGateway : INodeGateway
{
    public Task<byte[]?> CaptureScreenshotAsync(GatewayTarget target, string webDriverSessionId, CancellationToken cancellationToken) =>
        Task.FromResult<byte[]?>([0x89, 0x50, 0x4E, 0x47]);

    public Task<byte[]?> GetBrowserLogAsync(GatewayTarget target, string webDriverSessionId, CancellationToken cancellationToken) =>
        Task.FromResult<byte[]?>("[]"u8.ToArray());

    public Task<IReadOnlyList<DownloadedFile>> GetDownloadsAsync(
        GatewayTarget target, string webDriverSessionId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<DownloadedFile>>([]);

    public Task<byte[]?> GetPerformanceLogAsync(GatewayTarget target, string webDriverSessionId, CancellationToken cancellationToken) =>
        Task.FromResult<byte[]?>(null);

    public Task<bool> SetNetworkProfileAsync(
        GatewayTarget target, string webDriverSessionId, NetworkProfile? profile, CancellationToken cancellationToken) =>
        Task.FromResult(true);
}

internal sealed class FakeSessionRepository : ISessionRepository
{
    public List<BrowserSession> Sessions { get; } = [];
    public List<SessionEvent> Events { get; } = [];
    public List<SessionArtifact> Artifacts { get; } = [];
    public List<TestRun> Runs { get; } = [];

    public Task<BrowserSession?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Sessions.FirstOrDefault(s => s.Id == id));

    public Task<IReadOnlyList<BrowserSession>> ListFilteredAsync(
        SessionState? state, string? browser, SessionEngine? engine, Guid? testRunId, Guid? projectId, int limit, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<BrowserSession>>(Sessions.Take(limit).ToList());

    public Task<IReadOnlyList<BrowserSession>> ListOpenAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<BrowserSession>>(Sessions.Where(s => !s.IsTerminal || s.Cleanup == CleanupState.Pending).ToList());

    public void Add(BrowserSession session) => Sessions.Add(session);
    public void AddEvent(SessionEvent sessionEvent) => Events.Add(sessionEvent);
    public Task<IReadOnlyList<SessionEvent>> ListEventsAsync(Guid sessionId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<SessionEvent>>(Events.Where(e => e.SessionId == sessionId).ToList());
    public void AddArtifact(SessionArtifact artifact) => Artifacts.Add(artifact);
    public Task<IReadOnlyList<SessionArtifact>> ListArtifactsAsync(Guid sessionId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<SessionArtifact>>(Artifacts.Where(a => a.SessionId == sessionId).ToList());
    public Task<SessionArtifact?> FindArtifactAsync(Guid sessionId, Guid artifactId, CancellationToken cancellationToken) =>
        Task.FromResult(Artifacts.FirstOrDefault(a => a.SessionId == sessionId && a.Id == artifactId));
    public Task<IReadOnlyList<SessionArtifact>> ListArtifactsOlderThanAsync(
        Guid? organizationId, DateTimeOffset cutoff, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<SessionArtifact>>(Artifacts.Where(a => a.CreatedAt < cutoff).ToList());
    public void RemoveArtifact(SessionArtifact artifact) => Artifacts.Remove(artifact);
    public Task<int> CountQueuedAsync(Guid organizationId, CancellationToken cancellationToken) =>
        Task.FromResult(Sessions.Count(s => s.OrganizationId == organizationId && s.State == SessionState.Queued));

    public Task<IReadOnlyList<NodeLoad>> ListNodeLoadAsync(IReadOnlyCollection<Guid> nodeIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<NodeLoad>>(Sessions.Where(s => s.HoldsNodeResources && nodeIds.Contains(s.NodeId!.Value))
            .GroupBy(s => s.NodeId!.Value)
            .Select(g => new NodeLoad(g.Key, g.Count(), g.Sum(s => s.CpuLimit), g.Sum(s => (long)s.MemoryMb))).ToList());

    public Task<IReadOnlyList<BrowserSession>> ListHeldOnNodeAsync(Guid nodeId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<BrowserSession>>(Sessions.Where(s => s.NodeId == nodeId && !s.IsTerminal).ToList());

    public Task<BrowserSession?> FindReadyWarmAsync(Guid organizationId, string environmentId, CancellationToken cancellationToken) =>
        Task.FromResult(Sessions.FirstOrDefault(s => s.IsWarm && s.State == SessionState.Ready && s.EnvironmentId == environmentId));

    public Task<bool> HasRecentWarmFailureAsync(Guid organizationId, DateTimeOffset since, CancellationToken cancellationToken) =>
        Task.FromResult(Sessions.Any(s => s is { IsWarm: true, FailureReason: not null } && s.EndedAt >= since));

    public Task<SessionStatistics> GetStatisticsAsync(DateTimeOffset since, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<IReadOnlyList<BrowserSession>> ListFinishedBeforeAsync(DateTimeOffset cutoff, int limit, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<BrowserSession>>(Sessions.Where(s => s.EndedAt < cutoff && s.Cleanup != CleanupState.Pending).ToList());

    public void Remove(BrowserSession session) => Sessions.Remove(session);

    public Task<int> RemoveEmptyTestRunsAsync(DateTimeOffset cutoff, CancellationToken cancellationToken) =>
        Task.FromResult(Runs.RemoveAll(r => r.EndedAt < cutoff && Sessions.All(s => s.TestRunId != r.Id)));

    public Task<IReadOnlyList<(SessionArtifact Artifact, BrowserSession Session)>> ListRecentArtifactsAsync(
        ArtifactKind? kind, Guid? projectId, DateTimeOffset? before, int limit, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public void AddTestRun(TestRun run) => Runs.Add(run);
    public Task<TestRun?> FindTestRunAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Runs.FirstOrDefault(r => r.Id == id));
    public Task<IReadOnlyList<TestRun>> ListTestRunsAsync(int limit, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<TestRun>>(Runs.Take(limit).ToList());
    public Task<IReadOnlyList<BrowserSession>> ListSessionsForRunAsync(Guid testRunId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<BrowserSession>>(Sessions.Where(s => s.TestRunId == testRunId).ToList());
    public Task<IReadOnlyList<BrowserSession>> ListSessionsForRunsAsync(IReadOnlyCollection<Guid> testRunIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<BrowserSession>>(Sessions.Where(s => s.TestRunId is { } r && testRunIds.Contains(r)).ToList());
    public Task SaveChangesAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public void Reset()
    {
    }
}
