using CrossLab.Application.Sessions;
using CrossLab.Domain.Nodes;
using CrossLab.Domain.Sessions;

namespace CrossLab.UnitTests;

public class BrowserSessionTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 10, 0, 0, TimeSpan.Zero);

    private static BrowserSession NewSession(double cpu = 2, int memoryMb = 2048) =>
        BrowserSession.Create("chrome", "chrome", "159", "selenium/standalone-chrome:159", SessionMode.Automated,
            cpu, memoryMb, 30, "hash", "secret", Now);

    private static ExecutionNode Node(string name, int cpu = 8, long memoryMb = 8192, string? gateway = "http://node:5090/", params string[] capabilities) =>
        ExecutionNode.Register(
            name,
            new NodeHostInfo("Linux", "X64", "0.1.0", cpu, memoryMb, capabilities.Length > 0 ? capabilities : ["browser:chrome"], gateway),
            "hash",
            Now);

    private static BrowserSession InState(SessionState state)
    {
        var s = NewSession();
        if (state == SessionState.Requested)
        {
            return s;
        }

        s.Enqueue(Now);
        if (state == SessionState.Queued)
        {
            return s;
        }

        s.Allocate(Guid.NewGuid(), Now);
        if (state == SessionState.Allocating)
        {
            return s;
        }

        s.MarkStarting(Now);
        if (state == SessionState.Starting)
        {
            return s;
        }

        s.MarkReady("wd", Now);
        if (state == SessionState.Ready)
        {
            return s;
        }

        s.MarkRunning(Now);
        if (state == SessionState.Running)
        {
            return s;
        }

        s.RequestStop(Now);
        if (state == SessionState.Stopping)
        {
            return s;
        }

        s.MarkCollectingEvidence(Now);
        if (state == SessionState.CollectingEvidence)
        {
            return s;
        }

        s.Complete(Now);
        return s;
    }

    [Fact]
    public void Happy_path_reaches_completed_and_drops_the_runtime_secret()
    {
        var session = InState(SessionState.Completed);

        Assert.True(session.IsTerminal);
        Assert.Null(session.RuntimeSecret);
        Assert.Equal(CleanupState.Pending, session.Cleanup);
        session.ConfirmCleanup();
        Assert.Equal(CleanupState.Done, session.Cleanup);
        Assert.False(session.HoldsNodeResources);
    }

    [Theory]
    [InlineData(SessionState.Requested, SessionState.Ready)]
    [InlineData(SessionState.Queued, SessionState.Running)]
    [InlineData(SessionState.Ready, SessionState.Completed)]
    [InlineData(SessionState.Running, SessionState.Ready)]
    [InlineData(SessionState.Completed, SessionState.Running)]
    [InlineData(SessionState.Stopping, SessionState.Completed)]
    public void Arbitrary_transitions_are_rejected(SessionState from, SessionState to) =>
        Assert.False(InState(from).CanTransitionTo(to));

    [Fact]
    public void Illegal_move_throws() =>
        Assert.Throws<InvalidSessionTransitionException>(() => InState(SessionState.Queued).MarkRunning(Now));

    [Theory]
    [InlineData(SessionState.Queued, SessionState.Cancelled)]
    [InlineData(SessionState.Starting, SessionState.Cancelled)]
    [InlineData(SessionState.Ready, SessionState.Stopping)]
    [InlineData(SessionState.Running, SessionState.Stopping)]
    public void Stop_depends_on_stage_and_is_repeatable(SessionState from, SessionState expected)
    {
        var session = InState(from);

        Assert.True(session.RequestStop(Now));
        Assert.False(session.RequestStop(Now));
        Assert.Equal(expected, session.State);
    }

    [Theory]
    [InlineData(SessionState.Queued, SessionState.AllocationFailed)]
    [InlineData(SessionState.Starting, SessionState.StartupFailed)]
    [InlineData(SessionState.Running, SessionState.ExecutionFailed)]
    [InlineData(SessionState.CollectingEvidence, SessionState.ExecutionFailed)]
    public void Failure_state_matches_the_stage(SessionState from, SessionState expected)
    {
        var session = InState(from);

        session.Fail("boom", Now);

        Assert.Equal(expected, session.State);
        Assert.Equal("boom", session.FailureReason);
    }

    [Fact]
    public void Failed_session_still_holds_node_resources_until_cleanup_is_confirmed()
    {
        var session = InState(SessionState.Running);
        session.Fail("crash", Now);

        Assert.True(session.HoldsNodeResources);
        session.ConfirmCleanup();
        Assert.False(session.HoldsNodeResources);
    }

    [Fact]
    public void Ids_are_random_version_4()
    {
        var id = NewSession().Id.ToString("D");
        Assert.Equal('4', id[14]);
    }

    [Fact]
    public void Scheduler_prefers_the_node_with_most_free_memory()
    {
        var small = Node("small", memoryMb: 4096);
        var large = Node("large", memoryMb: 16384);

        Assert.Same(large, SessionScheduler.SelectNode(InState(SessionState.Queued), [small, large], []));
    }

    [Fact]
    public void Scheduler_skips_nodes_that_cannot_host_the_browser()
    {
        var noGateway = Node("a", gateway: null);
        var wrongBrowser = Node("b", capabilities: "browser:firefox");
        var tooSmall = Node("c", cpu: 1);
        var offline = Node("d");
        offline.MarkOfflineIfStale(Now.AddMinutes(1));
        var draining = Node("e");
        draining.Drain();

        Assert.Null(SessionScheduler.SelectNode(InState(SessionState.Queued), [noGateway, wrongBrowser, tooSmall, offline, draining], []));
    }

    [Fact]
    public void Scheduler_counts_resources_already_reserved()
    {
        var node = Node("only", cpu: 4, memoryMb: 8192);
        var held = NewSession(cpu: 3);
        held.Enqueue(Now);
        held.Allocate(node.Id, Now);

        Assert.Null(SessionScheduler.SelectNode(InState(SessionState.Queued), [node], [held]));
    }

    [Fact]
    public void Scheduler_matches_playwright_capability_separately_from_selenium()
    {
        var seleniumNode = Node("sel", capabilities: "browser:chromium");
        var playwrightNode = Node("pw", capabilities: "playwright:chromium");
        var session = BrowserSession.Create(
            "playwright-chromium", "chromium", "1.66.0", "mcr.microsoft.com/playwright:v1.66.0-noble",
            SessionMode.Automated, 2, 2048, 30, "hash", "secret", Now, SessionEngine.Playwright);
        session.Enqueue(Now);

        Assert.Same(playwrightNode, SessionScheduler.SelectNode(session, [seleniumNode, playwrightNode], []));
    }
}
