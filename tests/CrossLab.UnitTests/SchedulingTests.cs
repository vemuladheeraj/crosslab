using CrossLab.Application.Sessions;
using CrossLab.Domain.Identity;
using CrossLab.Domain.Nodes;
using CrossLab.Domain.Reservations;
using CrossLab.Domain.Sessions;
using Microsoft.Extensions.Options;

namespace CrossLab.UnitTests;

/// <summary>The coordinator with several nodes, organizations and projects, without a database.</summary>
public sealed class SchedulingTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 21, 9, 0, 0, TimeSpan.Zero);

    private readonly ManualTimeProvider _clock = new(Start);
    private readonly FakeNodeRepository _nodes = new();
    private readonly FakeSessionRepository _sessions = new();
    private readonly FakeReservationRepository _reservations = new();
    private readonly FakeOrganizationRepository _organizations = new();
    private readonly SessionOptions _options = new();
    private readonly SessionCoordinator _coordinator;

    public SchedulingTests()
    {
        _options.Environments["chrome"] = new BrowserEnvironment { Browser = "chrome", Image = "img:1", Version = "1", Cpu = 2, MemoryMb = 2048 };
        _organizations.Add(Organization.Create("Default", Start, Organization.DefaultId));
        var options = Options.Create(_options);
        _coordinator = new SessionCoordinator(
            _sessions, _nodes, _reservations, _organizations, new FakeGateway(),
            new ArtifactService(_sessions, new NoStore(), Options.Create(new ArtifactOptions()), _clock),
            new WarmPool(_sessions, options, _clock), options, _clock);
    }

    [Fact]
    public async Task Sessions_spread_over_nodes_and_never_oversubscribe_them()
    {
        var a = Node("a", cpu: 4, memory: 4096);
        var b = Node("b", cpu: 4, memory: 4096);
        var all = Enumerable.Range(0, 6).Select(_ => Queue()).ToList();

        await TickAsync();

        Assert.Equal(2, all.Count(s => s.NodeId == a.Id));
        Assert.Equal(2, all.Count(s => s.NodeId == b.Id));
        Assert.Equal(2, all.Count(s => s.State == SessionState.Queued));

        // Ended is not enough: the node must confirm that the container is gone.
        all[0].RequestStop(_clock.GetUtcNow());
        await TickAsync();
        Assert.Equal(2, all.Count(s => s.State == SessionState.Queued));
        all[0].ConfirmCleanup();
        await TickAsync();
        Assert.Equal(1, all.Count(s => s.State == SessionState.Queued));
    }

    [Fact]
    public async Task Node_limit_drain_disk_and_maintenance_keep_new_sessions_away()
    {
        var limited = Node("limited");
        limited.Configure(1, false);
        Node("draining").Drain();
        Node("maintenance").StartMaintenance();
        var full = Node("full-disk");
        full.RecordHeartbeat(Host(), Start, new NodeUsage(null, null, 100));
        var sessions = new[] { Queue(), Queue() };

        await TickAsync();

        Assert.Equal([limited.Id], sessions.Where(s => s.NodeId is not null).Select(s => s.NodeId!.Value));
    }

    [Fact]
    public async Task A_large_batch_cannot_starve_another_organization_or_project()
    {
        Node("n", cpu: 6, memory: 6144);
        var other = Organization.Create("Other", Start);
        _organizations.Add(other);
        var flood = Enumerable.Range(0, 20).Select(_ => Queue()).ToList();
        var late = Queue(organization: other.Id);
        var otherProject = Queue(project: Guid.NewGuid());
        Assert.All(_nodes.Nodes, n => n.Configure(null, true));

        await TickAsync();

        Assert.NotNull(late.NodeId);
        Assert.NotNull(otherProject.NodeId);
        Assert.Single(flood, s => s.NodeId is not null);
    }

    [Fact]
    public async Task A_large_batch_of_one_person_cannot_starve_a_colleague_in_the_same_project()
    {
        Node("n", cpu: 8, memory: 6144);
        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());
        var batch = Enumerable.Range(0, 4).Select(_ => Queue(person: first)).ToList();
        _clock.Advance(TimeSpan.FromSeconds(5));
        var colleague = Queue(person: second);
        await TickAsync();
        Assert.NotNull(colleague.NodeId);
        Assert.Equal(2, batch.Count(s => s.NodeId is not null));
    }

    [Fact]
    public async Task Organization_and_project_limits_hold_sessions_back_with_a_reason()
    {
        Node("n", cpu: 32, memory: 65536);
        var project = Project.Create(Organization.DefaultId, "small", null, 1, Start);
        _organizations.Add(project);
        _organizations.Organizations[0].Configure(2, null, []);
        var inProject = new[] { Queue(project: project.Id), Queue(project: project.Id) };
        var rest = new[] { Queue(), Queue() };

        await TickAsync();
        Assert.Single(inProject, s => s.NodeId is not null);
        Assert.Single(rest, s => s.NodeId is not null);

        _clock.Advance(TimeSpan.FromSeconds(_options.QueueTimeoutSeconds + 1));
        Assert.All(_nodes.Nodes, n => n.RecordHeartbeat(Host(32, 65536), _clock.GetUtcNow()));
        await TickAsync();
        Assert.All(inProject.Concat(rest).Where(s => s.State == SessionState.AllocationFailed), s =>
            Assert.Contains("limit", s.FailureReason, StringComparison.Ordinal));
        Assert.Equal(2, inProject.Concat(rest).Count(s => s.State == SessionState.AllocationFailed));
    }

    [Fact]
    public async Task Reserved_node_serves_only_its_project()
    {
        var node = Node("n");
        var mine = Guid.NewGuid();
        _reservations.Add(Reservation.Create(
            Organization.DefaultId, mine, Guid.NewGuid(), node.Id, null, Start.AddMinutes(5), Start.AddHours(2), null, Start));
        var foreign = Queue();
        var own = Queue(project: mine);

        await TickAsync();

        // It has not begun, but the foreign session could still be running when it does.
        Assert.Null(foreign.NodeId);
        Assert.Equal(node.Id, own.NodeId);
        _reservations.Items[0].Cancel(Start);
        await TickAsync();
        Assert.Equal(node.Id, foreign.NodeId);
    }

    [Fact]
    public async Task Session_lost_before_it_was_ready_moves_to_another_node()
    {
        var first = Node("a", memory: 16000);
        var second = Node("b", memory: 8000);
        var session = Queue();
        await TickAsync();
        Assert.Equal(first.Id, session.NodeId);
        session.MarkStarting(Start);

        first.MarkOfflineIfStale(Start.AddSeconds(1));
        await TickAsync();
        Assert.Equal(second.Id, session.NodeId);

        // Once somebody could have used it, moving would silently lose their work.
        session.MarkStarting(Start);
        session.MarkReady("wd", Start);
        second.MarkOfflineIfStale(Start.AddSeconds(1));
        await TickAsync();
        Assert.Equal(SessionState.ExecutionFailed, session.State);
    }

    [Fact]
    public async Task Maintenance_stops_running_sessions_and_revocation_releases_them()
    {
        var node = Node("n");
        var session = Queue();
        await TickAsync();
        session.MarkStarting(Start);
        session.MarkReady("wd", Start);
        node.StartMaintenance();
        await TickAsync();
        Assert.Equal(SessionState.Stopping, session.State);

        node.Revoke(Start);
        await TickAsync();
        Assert.True(session.IsTerminal);
        Assert.Equal(CleanupState.Pending, session.Cleanup);
        _clock.Advance(TimeSpan.FromMinutes(6));
        await TickAsync();
        Assert.NotEqual(CleanupState.Pending, session.Cleanup);
    }

    [Fact]
    public async Task Warm_pool_fills_when_idle_and_gives_way_to_waiting_sessions()
    {
        Node("n", cpu: 2, memory: 2048);
        _organizations.Organizations[0].Configure(null, null, ["chrome=1"]);
        await TickAsync();
        await TickAsync();
        var warm = Assert.Single(_sessions.Sessions);
        Assert.True(warm.IsWarm);
        Assert.Null(warm.ProjectId);
        warm.MarkStarting(Start);
        warm.MarkReady("wd", Start);

        // Another engine needs the only slot: the warm session is stopped, and no new one started meanwhile.
        var waiting = Queue(memory: 1024);
        await TickAsync();
        Assert.Equal(SessionState.Stopping, warm.State);
        await TickAsync();
        Assert.Equal(2, _sessions.Sessions.Count);
        warm.Complete(Start);
        warm.ConfirmCleanup();
        await TickAsync();
        Assert.NotNull(waiting.NodeId);
    }

    [Fact]
    public void Prepared_browsers_nobody_asks_for_any_more_are_surplus()
    {
        BrowserSession Warm(string environment, int age)
        {
            var session = BrowserSession.Create(
                environment, "Chrome", "1", "img", SessionMode.Automated, 1, 1024, 60, "h", "s", Start.AddMinutes(-age)).AsWarm(Organization.DefaultId);
            session.Enqueue(Start);
            return session;
        }

        var organization = Organization.Create("Default", Start, Organization.DefaultId);
        var tenants = new Dictionary<Guid, Organization> { [organization.Id] = organization };
        BrowserSession[] open = [Warm("chrome", 1), Warm("chrome", 9), Warm("firefox", 1)];

        organization.Configure(null, null, ["chrome=2", "firefox=1"]);
        Assert.Null(WarmPool.FindSurplus(tenants, open));
        organization.Configure(null, null, ["chrome=1", "firefox=1"]);
        Assert.Same(open[1], WarmPool.FindSurplus(tenants, open));
        organization.Configure(null, null, ["chrome=2"]);
        Assert.Same(open[2], WarmPool.FindSurplus(tenants, open));

        // A claimed one belongs to a person and is never touched.
        Assert.Null(WarmPool.FindSurplus(tenants, [open[0], open[1]]));
    }

    [Fact]
    public void Claimed_warm_session_belongs_to_its_user_and_can_be_claimed_once()
    {
        var session = BrowserSession.Create("chrome", "chrome", "1", "img", SessionMode.Automated, 1, 1024, 60, "old", "secret", Start)
            .AsWarm(Organization.DefaultId);
        session.Enqueue(Start);
        session.Allocate(Guid.NewGuid(), Start);
        session.MarkStarting(Start);
        session.MarkReady("wd", Start);
        var (project, user) = (Guid.NewGuid(), Guid.NewGuid());
        session.Claim(project, user, null, "new", 15, null, "t", null, Start.AddMinutes(1));

        Assert.Equal(((Guid?)project, (Guid?)user, "new", false), (session.ProjectId, session.OwnerUserId, session.AccessTokenHash, session.IsWarm));
        Assert.Equal(Start.AddMinutes(16), session.ExpiresAt);
        Assert.Throws<InvalidOperationException>(() => session.Claim(project, user, null, "x", 15, null, null, null, Start));
    }

    private Task TickAsync() => _coordinator.TickAsync(CancellationToken.None);

    private static NodeHostInfo Host(int cpu = 8, long memory = 16384) =>
        new("Linux", "X64", "0.5.0", cpu, memory, ["browser:chrome"], "http://node:5090/");

    private ExecutionNode Node(string name, int cpu = 8, long memory = 16384)
    {
        var node = ExecutionNode.Register(name, Host(cpu, memory), "hash", Start);
        _nodes.Nodes.Add(node);
        return node;
    }

    private BrowserSession Queue(Guid? organization = null, Guid? project = null, int memory = 2048, Guid? person = null)
    {
        var session = BrowserSession.Create(
            "chrome", "chrome", "1", "img", SessionMode.Automated, 2, memory, 30, "hash", "secret", _clock.GetUtcNow())
            .OwnedBy(organization ?? Organization.DefaultId, project ?? Project.DefaultId, person, null);
        session.Enqueue(_clock.GetUtcNow());
        _sessions.Add(session);
        return session;
    }

    private sealed class NoStore : Application.Abstractions.IArtifactStore
    {
        public Task<Application.Abstractions.StoredArtifact?> WriteAsync(
            Guid sessionId, Guid artifactId, Stream content, long maxBytes, CancellationToken cancellationToken) =>
            Task.FromResult<Application.Abstractions.StoredArtifact?>(null);

        public Stream? OpenRead(Guid sessionId, Guid artifactId) => null;

        public void Delete(Guid sessionId, Guid artifactId)
        {
        }
    }
}
