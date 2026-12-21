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

        var deleted = await service.ApplyRetentionAsync(null, null, CancellationToken.None);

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
            sessions, nodes, new FakeReservationRepository(), new FakeOrganizationRepository(), new FakeGateway(), artifacts,
            new WarmPool(sessions, Options.Create(new SessionOptions()), clock), Options.Create(new SessionOptions()), clock);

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

        public async Task<StoredArtifact?> WriteAsync(
            Guid sessionId, Guid artifactId, Stream content, long maxBytes, CancellationToken cancellationToken)
        {
            using var copy = new MemoryStream();
            await content.CopyToAsync(copy, cancellationToken);
            if (copy.Length == 0 || copy.Length > maxBytes)
            {
                return null;
            }

            _items[(sessionId, artifactId)] = copy.ToArray();
            return new StoredArtifact(copy.Length, Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(copy.ToArray())));
        }

        public Stream? OpenRead(Guid sessionId, Guid artifactId) =>
            _items.TryGetValue((sessionId, artifactId), out var bytes) ? new MemoryStream(bytes, false) : null;

        public void Delete(Guid sessionId, Guid artifactId) => _items.Remove((sessionId, artifactId));
    }
}
