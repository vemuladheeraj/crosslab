using CrossLab.Domain.Nodes;

namespace CrossLab.UnitTests;

public class ExecutionNodeTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 10, 0, 0, TimeSpan.Zero);

    private static NodeHostInfo Host(params string[] caps) =>
        new("Windows 11", "X64", "0.1.0", 18, 24_000, caps);

    [Fact]
    public void Register_sets_online_status_and_normalises_capabilities()
    {
        var node = ExecutionNode.Register("  dev-box ", Host("Docker", "os:windows", "docker", " "), "hash", Now);

        Assert.Equal("dev-box", node.Name);
        Assert.Equal(NodeStatus.Online, node.Status);
        Assert.Equal(["docker", "os:windows"], node.Capabilities);
        Assert.Equal(Now, node.LastHeartbeatAt);
        Assert.NotEqual(Guid.Empty, node.Id);
    }

    [Fact]
    public void Register_rejects_overlong_name() =>
        Assert.Throws<ArgumentException>(() =>
            ExecutionNode.Register(new string('x', ExecutionNode.MaxNameLength + 1), Host(), "hash", Now));

    [Fact]
    public void Stale_node_goes_offline_and_heartbeat_brings_it_back()
    {
        var node = ExecutionNode.Register("n1", Host(), "hash", Now);

        Assert.False(node.MarkOfflineIfStale(Now.AddSeconds(-1)));
        Assert.True(node.MarkOfflineIfStale(Now.AddSeconds(1)));
        Assert.Equal(NodeStatus.Offline, node.Status);

        node.RecordHeartbeat(Host(), Now.AddMinutes(5));
        Assert.Equal(NodeStatus.Online, node.Status);
    }

    [Fact]
    public void Heartbeat_does_not_clear_draining()
    {
        var node = ExecutionNode.Register("n1", Host(), "hash", Now);
        node.Drain();

        node.RecordHeartbeat(Host(), Now.AddSeconds(10));

        Assert.Equal(NodeStatus.Draining, node.Status);
    }
}
