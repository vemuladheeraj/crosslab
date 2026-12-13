using CrossLab.Application.Nodes;
using CrossLab.Contracts.Nodes;
using Microsoft.Extensions.Options;

namespace CrossLab.UnitTests;

public class NodeServiceTests
{
    private const string Token = "unit-test-registration-token";
    private readonly FakeNodeRepository _repo = new();
    private readonly ManualTimeProvider _clock = new(new DateTimeOffset(2026, 12, 13, 10, 0, 0, TimeSpan.Zero));
    private readonly NodeService _service;

    public NodeServiceTests()
    {
        _service = new NodeService(
            _repo,
            Options.Create(new NodeOptions { RegistrationToken = Token, HeartbeatIntervalSeconds = 15, OfflineAfterSeconds = 60 }),
            _clock);
    }

    private static RegisterNodeRequest Registration(string name = "dev-box") =>
        new(name, "Windows 11", "X64", "0.1.0", 18, 24_000, ["os:windows"]);

    private static NodeHeartbeatRequest Heartbeat() =>
        new("Windows 11", "X64", "0.1.0", 18, 24_000, ["os:windows"]);

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("wrong", false)]
    [InlineData(Token, true)]
    public void Validates_registration_token(string? presented, bool expected) =>
        Assert.Equal(expected, _service.IsValidRegistrationToken(presented));

    [Fact]
    public async Task Register_returns_secret_that_is_stored_only_as_hash()
    {
        var response = await _service.RegisterAsync(Registration(), CancellationToken.None);

        var node = Assert.Single(_repo.Nodes);
        Assert.Equal(response.NodeId, node.Id);
        Assert.NotEqual(response.NodeSecret, node.SecretHash);
        Assert.True(NodeSecrets.Verify(response.NodeSecret, node.SecretHash));
        Assert.Equal(15, response.HeartbeatIntervalSeconds);
    }

    [Fact]
    public async Task Re_registering_same_name_rotates_secret_and_keeps_id()
    {
        var first = await _service.RegisterAsync(Registration(), CancellationToken.None);
        var second = await _service.RegisterAsync(Registration(), CancellationToken.None);

        Assert.Single(_repo.Nodes);
        Assert.Equal(first.NodeId, second.NodeId);
        Assert.NotEqual(first.NodeSecret, second.NodeSecret);

        var stale = await _service.HeartbeatAsync(first.NodeId, first.NodeSecret, Heartbeat(), CancellationToken.None);
        Assert.Equal(HeartbeatOutcome.InvalidSecret, stale.Outcome);
    }

    [Fact]
    public async Task Heartbeat_outcomes()
    {
        var reg = await _service.RegisterAsync(Registration(), CancellationToken.None);

        Assert.Equal(HeartbeatOutcome.Accepted, (await _service.HeartbeatAsync(reg.NodeId, reg.NodeSecret, Heartbeat(), CancellationToken.None)).Outcome);
        Assert.Equal(HeartbeatOutcome.InvalidSecret, (await _service.HeartbeatAsync(reg.NodeId, "nope", Heartbeat(), CancellationToken.None)).Outcome);
        Assert.Equal(HeartbeatOutcome.InvalidSecret, (await _service.HeartbeatAsync(reg.NodeId, null, Heartbeat(), CancellationToken.None)).Outcome);
        Assert.Equal(HeartbeatOutcome.UnknownNode, (await _service.HeartbeatAsync(Guid.NewGuid(), reg.NodeSecret, Heartbeat(), CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task Nodes_without_heartbeat_are_marked_offline()
    {
        await _service.RegisterAsync(Registration("a"), CancellationToken.None);
        var b = await _service.RegisterAsync(Registration("b"), CancellationToken.None);

        _clock.Advance(TimeSpan.FromSeconds(45));
        await _service.HeartbeatAsync(b.NodeId, b.NodeSecret, Heartbeat(), CancellationToken.None);
        _clock.Advance(TimeSpan.FromSeconds(30));

        Assert.Equal(1, await _service.MarkStaleNodesOfflineAsync(CancellationToken.None));
        var nodes = await _service.ListAsync(CancellationToken.None);
        Assert.Equal("Offline", nodes.Single(n => n.Name == "a").Status);
        Assert.Equal("Online", nodes.Single(n => n.Name == "b").Status);
    }

    [Fact]
    public void Validator_rejects_missing_name()
    {
        var errors = RegisterNodeRequestValidator.Validate(Registration(" "));
        Assert.Contains("Name", errors.Keys);
    }
}
