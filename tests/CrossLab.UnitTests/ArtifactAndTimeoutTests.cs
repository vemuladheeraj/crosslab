using CrossLab.Application.Abstractions;
using CrossLab.Application.Sessions;
using CrossLab.Domain.Nodes;
using CrossLab.Domain.Sessions;
using Microsoft.Extensions.Options;

namespace CrossLab.UnitTests;

public sealed class ArtifactAndTimeoutTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Retention_removes_only_expired_artifacts_from_store_and_repo()
    {
        var clock = new ManualTimeProvider(Now);
        var repo = new FakeSessionRepository();
        var store = new MemoryArtifactStore();
        var service = new ArtifactService(
            repo, store, Options.Create(new ArtifactOptions { RetentionDays = 7 }), clock);
        var sessionId = Guid.NewGuid();

        var oldArtifact = await service.AddAsync(sessionId, ArtifactKind.Screenshot, new byte[] { 1, 2, 3 }, CancellationToken.None);
        Assert.NotNull(oldArtifact);

        clock.Advance(TimeSpan.FromDays(8));
        var freshArtifact = await service.AddAsync(sessionId, ArtifactKind.Screenshot, new byte[] { 4, 5, 6 }, CancellationToken.None);
        Assert.NotNull(freshArtifact);
        await repo.SaveChangesAsync(CancellationToken.None);

        var deleted = await service.ApplyRetentionAsync(CancellationToken.None);

        Assert.Equal(1, deleted);
        Assert.Null(store.OpenRead(sessionId, oldArtifact.Id));
        Assert.NotNull(store.OpenRead(sessionId, freshArtifact.Id));
        Assert.Single(repo.Artifacts, a => a.Id == freshArtifact.Id);
    }

    [Fact]
    public async Task Coordinator_captures_final_screenshot_and_logs_on_timeout()
    {
        var clock = new ManualTimeProvider(Now);
        var nodes = new FakeNodeRepository();
        var node = ExecutionNode.Register(
            "n1",
            new NodeHostInfo("Linux", "X64", "0.1.0", 8, 8192, ["browser:chrome"], "http://node:5090/"),
            "hash",
            Now);
        nodes.Add(node);
        await nodes.SaveChangesAsync(CancellationToken.None);

        var sessions = new FakeSessionRepository();
        var session = BrowserSession.Create(
            "chrome", "chrome", "159", "selenium/standalone-chrome:159", SessionMode.Automated,
            2, 2048, 10, "hash", "secret", Now);
        session.Enqueue(Now);
        session.Allocate(node.Id, Now);
        session.MarkStarting(Now);
        session.MarkReady("wd-123", Now);
        sessions.Add(session);

        var store = new MemoryArtifactStore();
        var artifacts = new ArtifactService(sessions, store, Options.Create(new ArtifactOptions()), clock);
        var coordinator = new SessionCoordinator(
            sessions, nodes, new FakeGateway(), artifacts, Options.Create(new SessionOptions()), clock);

        clock.Advance(TimeSpan.FromMinutes(11));
        await coordinator.TickAsync(CancellationToken.None);

        Assert.Equal(SessionState.TimedOut, session.State);
        Assert.Contains(sessions.Artifacts, a => a.Kind == ArtifactKind.Screenshot);
        Assert.Contains(sessions.Artifacts, a => a.Kind == ArtifactKind.BrowserLog);
        Assert.Contains(sessions.Artifacts, a => a.Kind == ArtifactKind.Metadata);
    }

    [Fact]
    public void Test_run_normalizes_tags_and_completes_once()
    {
        var run = TestRun.Create("  Nightly  ", " main ", "deadbeef", "ci-42", ["Smoke", " smoke ", "E2E"], Now);

        Assert.Equal("Nightly", run.Name);
        Assert.Equal("main", run.Branch);
        Assert.Equal(["e2e", "smoke"], run.Tags);
        Assert.Equal(TestRunStatus.Running, run.Status);
        Assert.True(run.Complete(TestRunStatus.Failed, "1 failed", Now.AddMinutes(5)));
        Assert.False(run.Complete(TestRunStatus.Completed, "later", Now.AddMinutes(6)));
        Assert.Equal(TestRunStatus.Failed, run.Status);
        Assert.Equal("1 failed", run.Summary);
    }

    private sealed class MemoryArtifactStore : IArtifactStore
    {
        private readonly Dictionary<(Guid, Guid), byte[]> _items = [];

        public Task WriteAsync(Guid sessionId, Guid artifactId, ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
        {
            _items[(sessionId, artifactId)] = content.ToArray();
            return Task.CompletedTask;
        }

        public Stream? OpenRead(Guid sessionId, Guid artifactId) =>
            _items.TryGetValue((sessionId, artifactId), out var bytes) ? new MemoryStream(bytes, false) : null;

        public void Delete(Guid sessionId, Guid artifactId) => _items.Remove((sessionId, artifactId));
    }

    private sealed class FakeGateway : INodeGateway
    {
        public Task<byte[]?> CaptureScreenshotAsync(GatewayTarget target, string webDriverSessionId, CancellationToken cancellationToken) =>
            Task.FromResult<byte[]?>([0x89, 0x50, 0x4E, 0x47]);

        public Task<byte[]?> GetBrowserLogAsync(GatewayTarget target, string webDriverSessionId, CancellationToken cancellationToken) =>
            Task.FromResult<byte[]?>("[]"u8.ToArray());
    }

    private sealed class FakeSessionRepository : ISessionRepository
    {
        public List<BrowserSession> Sessions { get; } = [];
        public List<SessionEvent> Events { get; } = [];
        public List<SessionArtifact> Artifacts { get; } = [];
        public List<TestRun> Runs { get; } = [];

        public Task<BrowserSession?> FindAsync(Guid id, CancellationToken cancellationToken) =>
            Task.FromResult(Sessions.FirstOrDefault(s => s.Id == id));

        public Task<IReadOnlyList<BrowserSession>> ListAsync(int limit, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<BrowserSession>>(Sessions.OrderByDescending(s => s.CreatedAt).Take(limit).ToList());

        public Task<IReadOnlyList<BrowserSession>> ListFilteredAsync(
            SessionState? state, string? browser, SessionEngine? engine, Guid? testRunId, int limit, CancellationToken cancellationToken) =>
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
        public Task<IReadOnlyList<SessionArtifact>> ListArtifactsOlderThanAsync(DateTimeOffset cutoff, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<SessionArtifact>>(Artifacts.Where(a => a.CreatedAt < cutoff).ToList());
        public void RemoveArtifact(SessionArtifact artifact) => Artifacts.Remove(artifact);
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
}
