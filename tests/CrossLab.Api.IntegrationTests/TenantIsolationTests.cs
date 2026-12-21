using System.Net;
using System.Net.Http.Json;
using CrossLab.Application.Nodes;
using CrossLab.Application.Sessions;
using CrossLab.Contracts;
using CrossLab.Contracts.Identity;
using CrossLab.Contracts.Nodes;
using CrossLab.Contracts.Operations;
using CrossLab.Contracts.Sessions;

namespace CrossLab.Api.IntegrationTests;

/// <summary>Two organizations on one installation must not be able to see, guess or touch each other's things.</summary>
public sealed class TenantIsolationTests : IDisposable
{
    private readonly CrossLabApiFactory _factory = new();
    private readonly HttpClient _owner;

    public TenantIsolationTests() => _owner = _factory.CreateClient();

    public void Dispose()
    {
        _owner.Dispose();
        _factory.Dispose();
    }

    [Fact]
    public async Task Another_organization_sees_and_changes_nothing()
    {
        var node = await _owner.RegisterNodeAsync(CrossLabApiFactory.RegistrationToken, "private-node").ReadAsync<RegisterNodeResponse>();
        var project = await _owner.CreateProjectAsync("secret project");
        var session = await _owner.CreateSessionAsync(project.Id);
        var run = await _owner.PostAsJsonAsync(ApiRoutes.Runs, new CreateTestRunRequest("secret run", ProjectId: project.Id)).ReadAsync<TestRunDto>();
        var key = await _owner.PostAsJsonAsync(ApiRoutes.ApiKeys, new CreateApiKeyRequest("secret key", ["sessions:view"])).ReadAsync<CreateApiKeyResponse>();
        var reservation = await _owner.PostAsJsonAsync(ApiRoutes.Reservations, new CreateReservationRequest(
            node.NodeId, DateTimeOffset.UtcNow.AddHours(2), DateTimeOffset.UtcNow.AddHours(3), ProjectId: project.Id)).ReadAsync<ReservationDto>();
        await _factory.AsSystemAsync<ArtifactService, ArtifactDto?>(async a => ArtifactService.ToDto(
            (await a.AddAsync(session.Id, Domain.Sessions.ArtifactKind.Screenshot, new byte[] { 1, 2, 3 }, CancellationToken.None))!));
        await _factory.AsSystemAsync<Infrastructure.Persistence.CrossLabDbContext, int>(db => db.SaveChangesAsync());
        var artifacts = await _owner.GetJsonAsync<List<ArtifactDto>>($"{ApiRoutes.Sessions}/{session.Id}/artifacts");

        var (stranger, strangerUser) = await _factory.AddOutsiderAsync();
        using var _ = stranger;
        var ownerOrganization = (await _owner.GetJsonAsync<CurrentUserDto>($"{ApiRoutes.Auth}/me")).OrganizationId;

        foreach (var list in new[]
                 {
                     ApiRoutes.Sessions, ApiRoutes.Runs, ApiRoutes.Nodes, ApiRoutes.ApiKeys, ApiRoutes.Reservations, ApiRoutes.Artifacts,
                     ApiRoutes.Devices,
                 })
        {
            Assert.Equal("[]", await stranger.GetStringAsync(list.Relative()));
        }

        Assert.DoesNotContain(await stranger.GetJsonAsync<List<ProjectDto>>(ApiRoutes.Projects), p => p.Id == project.Id);
        Assert.Equal([strangerUser.Id], (await stranger.GetJsonAsync<List<MemberDto>>($"{ApiRoutes.Organization}/members")).Select(m => m.UserId));
        Assert.DoesNotContain("secret", await stranger.GetStringAsync(ApiRoutes.Audit.Relative()), StringComparison.Ordinal);
        var overview = await stranger.GetJsonAsync<OverviewDto>(ApiRoutes.Overview);
        Assert.Equal((0, 0, 0), (overview.QueuedSessions, overview.TotalNodes, overview.RunningTestRuns));

        foreach (var get in new[]
                 {
                     $"{ApiRoutes.Sessions}/{session.Id}", $"{ApiRoutes.Sessions}/{session.Id}/connection",
                     $"{ApiRoutes.Sessions}/{session.Id}/artifacts/{artifacts.FirstOrDefault()?.Id ?? Guid.NewGuid()}",
                     $"{ApiRoutes.Runs}/{run.Id}", $"{ApiRoutes.Nodes}/{node.NodeId}",
                 })
        {
            await stranger.GetAsync(get.Relative()).ExpectAsync(HttpStatusCode.NotFound);
        }

        foreach (var events in new[] { "events", "artifacts" })
        {
            using var response = await stranger.GetAsync($"{ApiRoutes.Sessions}/{session.Id}/{events}".Relative());
            Assert.True(
                response.StatusCode == HttpStatusCode.NotFound || await response.Content.ReadAsStringAsync() == "[]", events);
        }

        foreach (var delete in new[]
                 {
                     $"{ApiRoutes.ApiKeys}/{key.ApiKey.Id}", $"{ApiRoutes.Reservations}/{reservation.Id}",
                 })
        {
            await stranger.DeletePathAsync(delete).ExpectAsync(HttpStatusCode.NotFound);
        }

        foreach (var post in new[]
                 {
                     $"{ApiRoutes.Nodes}/{node.NodeId}/drain", $"{ApiRoutes.Nodes}/{node.NodeId}/revoke", $"{ApiRoutes.Nodes}/{node.NodeId}/rotate",
                     $"{ApiRoutes.Sessions}/{session.Id}/stop", $"{ApiRoutes.Sessions}/{session.Id}/screenshot", $"{ApiRoutes.Runs}/{run.Id}/complete",
                 })
        {
            await stranger.PostAsync(post.Relative(), null).ExpectAsync(HttpStatusCode.NotFound);
        }

        await stranger.PutAsJsonAsync($"{ApiRoutes.Projects}/{project.Id}", new SaveProjectRequest("taken")).ExpectAsync(HttpStatusCode.NotFound);

        // Foreign ids inside a request body are no way in either.
        foreach (var body in new[]
                 {
                     new CreateSessionRequest("chrome", "Automated", ProjectId: project.Id),
                     new CreateSessionRequest("chrome", "Automated", TestRunId: run.Id),
                 })
        {
            using var response = await stranger.PostAsJsonAsync(ApiRoutes.Sessions, body);
            Assert.True(response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound, response.StatusCode.ToString());
        }

        using (var response = await stranger.PostAsJsonAsync(ApiRoutes.Reservations, new CreateReservationRequest(
                   node.NodeId, DateTimeOffset.UtcNow.AddHours(5), DateTimeOffset.UtcNow.AddHours(6))))
        {
            Assert.False(response.IsSuccessStatusCode);
        }

        // Naming the other organization does not help.
        await stranger.GetAsync($"{ApiRoutes.Sessions}?org={ownerOrganization}".Relative()).ExpectAsync(HttpStatusCode.Forbidden);
        await stranger.GetAsync($"{ApiRoutes.Sessions}?org={Guid.NewGuid()}".Relative()).ExpectAsync(HttpStatusCode.Forbidden);

        // Nothing changed for the owner.
        Assert.Equal("Queued", (await _owner.GetJsonAsync<SessionDto>($"{ApiRoutes.Sessions}/{session.Id}")).State);
        Assert.Equal("Online", (await _owner.GetJsonAsync<NodeDto>($"{ApiRoutes.Nodes}/{node.NodeId}")).Status);
    }

    [Fact]
    public async Task Members_see_only_the_projects_they_were_added_to()
    {
        var open = await _owner.CreateProjectAsync("open");
        var closed = await _owner.CreateProjectAsync("closed");
        var visible = await _owner.CreateSessionAsync(open.Id);
        var hidden = await _owner.CreateSessionAsync(closed.Id);
        var (developer, user) = await _factory.AddMemberAsync("Developer", [open.Id]);
        using var _ = developer;

        Assert.Equal([visible.Id], (await developer.GetJsonAsync<List<SessionDto>>(ApiRoutes.Sessions)).Select(s => s.Id));
        await developer.GetAsync($"{ApiRoutes.Sessions}/{hidden.Id}".Relative()).ExpectAsync(HttpStatusCode.NotFound);
        await developer.StopSessionAsync(hidden.Id).ExpectAsync(HttpStatusCode.NotFound);

        await _owner.PutAsJsonAsync($"{ApiRoutes.Organization}/members/{user.Id}/projects", new SetMemberProjectsRequest([closed.Id]))
            .ExpectAsync(HttpStatusCode.NoContent);
        Assert.Equal([hidden.Id], (await developer.GetJsonAsync<List<SessionDto>>(ApiRoutes.Sessions)).Select(s => s.Id));
    }

    [Fact]
    public async Task Sessions_run_only_on_the_organizations_own_or_shared_nodes()
    {
        var (stranger, _) = await _factory.AddOutsiderAsync();
        using var __ = stranger;
        var node = await _owner.RegisterNodeAsync(CrossLabApiFactory.RegistrationToken, "home", "browser:chrome").ReadAsync<RegisterNodeResponse>();
        var session = await stranger.CreateSessionAsync();

        await TickAsync();
        Assert.Equal("Queued", (await stranger.GetJsonAsync<SessionDto>($"{ApiRoutes.Sessions}/{session.Id}")).State);

        await _owner.PatchAsJsonAsync($"{ApiRoutes.Nodes}/{node.NodeId}", new UpdateNodeRequest(null, IsShared: true)).ReadAsync<NodeDto>();
        await TickAsync();
        var running = await stranger.GetAsync($"{ApiRoutes.Sessions}/{session.Id}".Relative());
        Assert.DoesNotContain("home", await running.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal("Allocating", (await running.Content.ReadFromJsonAsync<SessionDto>())!.State);

        // Borrowing capacity gives no say over the node.
        await stranger.PostAsync($"{ApiRoutes.Nodes}/{node.NodeId}/drain".Relative(), null).ExpectAsync(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Pairing_code_joins_a_node_to_the_organization_that_made_it()
    {
        var (stranger, _) = await _factory.AddOutsiderAsync();
        using var __ = stranger;
        var code = await stranger.PostAsync($"{ApiRoutes.Nodes}/pairing-codes".Relative(), null).ReadAsync<PairingCodeDto>();
        using var agent = _factory.CreateAnonymousClient();
        var node = await agent.RegisterNodeAsync(code.Code, "theirs").ReadAsync<RegisterNodeResponse>();
        await agent.RegisterNodeAsync(code.Code, "again").ExpectAsync(HttpStatusCode.Unauthorized);

        Assert.Equal([node.NodeId], (await stranger.GetJsonAsync<List<NodeDto>>(ApiRoutes.Nodes)).Select(n => n.Id));
        Assert.Empty(await _owner.GetJsonAsync<List<NodeDto>>(ApiRoutes.Nodes));
    }

    [Fact]
    public async Task Revoked_node_cannot_come_back_with_the_shared_token()
    {
        var node = await _owner.RegisterNodeAsync(CrossLabApiFactory.RegistrationToken, "lost-laptop").ReadAsync<RegisterNodeResponse>();
        await _owner.PostAsync($"{ApiRoutes.Nodes}/{node.NodeId}/revoke".Relative(), null).ReadAsync<NodeDto>();

        using var agent = _factory.CreateClientFor(node.NodeSecret);
        await agent.PostAsJsonAsync(ApiRoutes.NodeHeartbeat(node.NodeId), new NodeHeartbeatRequest("Linux", "X64", "0.5.0", 8, 16_000, [])).ExpectAsync(HttpStatusCode.Unauthorized);
        await agent.PostAsJsonAsync(ApiRoutes.NodeSessionSync(node.NodeId), new NodeSyncRequest([])).ExpectAsync(HttpStatusCode.Unauthorized);
        await agent.RegisterNodeAsync(CrossLabApiFactory.RegistrationToken, "lost-laptop").ExpectAsync(HttpStatusCode.Forbidden);
    }

    private Task<int> TickAsync() => _factory.AsSystemAsync<SessionCoordinator, int>(async c =>
    {
        await c.TickAsync(CancellationToken.None);
        return 0;
    });
}
