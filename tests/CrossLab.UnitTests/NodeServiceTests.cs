using CrossLab.Application;
using CrossLab.Application.Identity;
using CrossLab.Application.Nodes;
using CrossLab.Contracts.Nodes;
using CrossLab.Domain.Identity;
using Microsoft.Extensions.Options;

namespace CrossLab.UnitTests;

public class NodeServiceTests
{
    private const string Token = "unit-test-registration-token";
    private readonly FakeNodeRepository _repo = new();
    private readonly ManualTimeProvider _clock = new(new DateTimeOffset(2026, 12, 13, 10, 0, 0, TimeSpan.Zero));
    private readonly AccessContext _access = new();
    private readonly FakeAuditRepository _audit = new();
    private readonly NodeService _service;
    private readonly NodeAdminService _admin;

    public NodeServiceTests()
    {
        var options = Options.Create(new NodeOptions { RegistrationToken = Token, HeartbeatIntervalSeconds = 15, OfflineAfterSeconds = 60 });
        var trail = new AuditTrail(_audit, _access, _clock);
        _service = new NodeService(_repo, trail, options, _clock);
        _admin = new NodeAdminService(_repo, new FakeSessionRepository(), trail, _access, options, _clock);
        _access.EnterOrganization(
            Organization.DefaultId, OrganizationRole.Owner, Permissions.For(OrganizationRole.Owner), allProjects: true, []);
    }

    private async Task<RegisterNodeResponse> RegisterAsync(string name = "dev-box", string token = Token)
    {
        var result = await _service.RegisterAsync(Registration(name), token, CancellationToken.None);
        Assert.Null(result.Error);
        return result.Value!;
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
        var response = await RegisterAsync();

        var node = Assert.Single(_repo.Nodes);
        Assert.Equal(response.NodeId, node.Id);
        Assert.NotEqual(response.NodeSecret, node.SecretHash);
        Assert.True(NodeSecrets.Verify(response.NodeSecret, node.SecretHash));
        Assert.Equal(15, response.HeartbeatIntervalSeconds);
    }

    [Fact]
    public async Task Re_registering_same_name_rotates_secret_and_keeps_id()
    {
        var first = await RegisterAsync();
        var second = await RegisterAsync();

        Assert.Single(_repo.Nodes);
        Assert.Equal(first.NodeId, second.NodeId);
        Assert.NotEqual(first.NodeSecret, second.NodeSecret);

        var stale = await _service.HeartbeatAsync(first.NodeId, first.NodeSecret, Heartbeat(), CancellationToken.None);
        Assert.Equal(HeartbeatOutcome.InvalidSecret, stale.Outcome);
    }

    [Fact]
    public async Task Heartbeat_outcomes()
    {
        var reg = await RegisterAsync();

        Assert.Equal(HeartbeatOutcome.Accepted, (await _service.HeartbeatAsync(reg.NodeId, reg.NodeSecret, Heartbeat(), CancellationToken.None)).Outcome);
        Assert.Equal(HeartbeatOutcome.InvalidSecret, (await _service.HeartbeatAsync(reg.NodeId, "nope", Heartbeat(), CancellationToken.None)).Outcome);
        Assert.Equal(HeartbeatOutcome.InvalidSecret, (await _service.HeartbeatAsync(reg.NodeId, null, Heartbeat(), CancellationToken.None)).Outcome);
        Assert.Equal(HeartbeatOutcome.UnknownNode, (await _service.HeartbeatAsync(Guid.NewGuid(), reg.NodeSecret, Heartbeat(), CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task Nodes_without_heartbeat_are_marked_offline()
    {
        await RegisterAsync("a");
        var b = await RegisterAsync("b");

        _clock.Advance(TimeSpan.FromSeconds(45));
        await _service.HeartbeatAsync(b.NodeId, b.NodeSecret, Heartbeat(), CancellationToken.None);
        _clock.Advance(TimeSpan.FromSeconds(30));

        Assert.Equal(1, await _service.MarkStaleNodesOfflineAsync(CancellationToken.None));
        var nodes = await _admin.ListAsync(CancellationToken.None);
        Assert.Equal("Offline", nodes.Single(n => n.Name == "a").Status);
        Assert.Equal("Online", nodes.Single(n => n.Name == "b").Status);
    }

    [Fact]
    public async Task Pairing_code_works_once_and_only_until_it_expires()
    {
        var code = await _admin.CreatePairingCodeAsync(CancellationToken.None);
        Assert.DoesNotContain(_repo.Codes, c => c.CodeHash == code.Code);

        await RegisterAsync("paired", code.Code);
        var again = await _service.RegisterAsync(Registration("second"), code.Code, CancellationToken.None);
        Assert.Equal(ErrorKind.Unauthorized, again.Error!.Kind);

        var late = await _admin.CreatePairingCodeAsync(CancellationToken.None);
        _clock.Advance(TimeSpan.FromHours(1));
        Assert.NotNull((await _service.RegisterAsync(Registration("late"), late.Code, CancellationToken.None)).Error);
        Assert.Single(_repo.Nodes);
    }

    [Fact]
    public async Task Rotation_keeps_the_old_secret_until_the_new_one_is_used()
    {
        var node = await RegisterAsync();
        Assert.False((await BeatAsync(node.NodeId, node.NodeSecret)).Response!.RotateSecret);

        await _admin.RotateAsync(node.NodeId, CancellationToken.None);
        Assert.True((await BeatAsync(node.NodeId, node.NodeSecret)).Response!.RotateSecret);
        var (_, rotated) = await _service.RotateSecretAsync(node.NodeId, node.NodeSecret, CancellationToken.None);

        // The response may have been lost: the old secret must still work.
        Assert.Equal(HeartbeatOutcome.Accepted, (await BeatAsync(node.NodeId, node.NodeSecret)).Outcome);
        var first = await BeatAsync(node.NodeId, rotated!.NodeSecret);
        Assert.Equal(HeartbeatOutcome.Accepted, first.Outcome);
        Assert.False(first.Response!.RotateSecret);
        Assert.Equal(HeartbeatOutcome.InvalidSecret, (await BeatAsync(node.NodeId, node.NodeSecret)).Outcome);
    }

    [Fact]
    public async Task Old_secrets_are_rotated_without_being_asked()
    {
        var node = await RegisterAsync();
        _clock.Advance(TimeSpan.FromDays(31));
        Assert.True((await BeatAsync(node.NodeId, node.NodeSecret)).Response!.RotateSecret);
    }

    [Fact]
    public async Task Revoked_node_is_refused_and_returns_only_with_a_pairing_code()
    {
        var node = await RegisterAsync();
        await _admin.RevokeAsync(node.NodeId, CancellationToken.None);

        Assert.Equal(HeartbeatOutcome.InvalidSecret, (await BeatAsync(node.NodeId, node.NodeSecret)).Outcome);
        var shared = await _service.RegisterAsync(Registration(), Token, CancellationToken.None);
        Assert.Equal(ErrorKind.Forbidden, shared.Error!.Kind);

        var code = await _admin.CreatePairingCodeAsync(CancellationToken.None);
        var back = await RegisterAsync("dev-box", code.Code);
        Assert.Equal(node.NodeId, back.NodeId);
        Assert.Equal(HeartbeatOutcome.Accepted, (await BeatAsync(back.NodeId, back.NodeSecret)).Outcome);
        Assert.Contains(_audit.Events, e => e.Action == "node.revoke");
    }

    [Fact]
    public async Task Only_the_installation_administrator_shares_a_node()
    {
        var node = await RegisterAsync();
        var refused = await _admin.UpdateAsync(node.NodeId, new UpdateNodeRequest(3, IsShared: true), CancellationToken.None);
        Assert.Equal(ErrorKind.Forbidden, refused.Error!.Kind);

        var limited = await _admin.UpdateAsync(node.NodeId, new UpdateNodeRequest(3), CancellationToken.None);
        Assert.Equal((3, false), (limited.Value!.MaxSessions, limited.Value.IsShared));
    }

    private Task<HeartbeatResult> BeatAsync(Guid id, string secret) =>
        _service.HeartbeatAsync(id, secret, Heartbeat(), CancellationToken.None);

    [Fact]
    public void Validator_rejects_missing_name()
    {
        var errors = RegisterNodeRequestValidator.Validate(Registration(" "));
        Assert.Contains("Name", errors.Keys);
    }
}
