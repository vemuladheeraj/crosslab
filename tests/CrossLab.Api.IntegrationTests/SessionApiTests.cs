using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using CrossLab.Application.Sessions;
using CrossLab.Contracts;
using CrossLab.Contracts.Nodes;
using CrossLab.Contracts.Sessions;
using Microsoft.Extensions.DependencyInjection;

namespace CrossLab.Api.IntegrationTests;

/// <summary>
/// Drives the session API with a scripted node in place of a real agent. No browser runs here;
/// real containers are covered by CrossLab.E2E.Tests.
/// </summary>
public sealed class SessionApiTests : IDisposable
{
    private readonly CrossLabApiFactory _factory = new();
    private readonly HttpClient _client;

    public SessionApiTests() => _client = _factory.CreateClient();

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [Fact]
    public async Task Catalogue_shows_availability_from_node_capabilities()
    {
        var before = await _client.GetFromJsonAsync<List<EnvironmentDto>>(ApiRoutes.Environments);
        Assert.All(before!, e => Assert.False(e.Available));

        await RegisterNodeAsync();

        var after = await _client.GetFromJsonAsync<List<EnvironmentDto>>(ApiRoutes.Environments);
        Assert.True(after!.Single(e => e.Id == "chrome").Available);
        Assert.False(after!.Single(e => e.Id == "firefox").Available);
        Assert.All(after!, e => Assert.DoesNotContain(":latest", e.Image, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("netscape", "Manual", null)]
    [InlineData("chrome", "Sideways", null)]
    [InlineData("chrome", "Manual", 100000)]
    public async Task Invalid_requests_are_rejected(string environment, string mode, int? timeout)
    {
        using var response = await _client.PostAsJsonAsync(ApiRoutes.Sessions, new CreateSessionRequest(environment, mode, timeout));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Session_is_persisted_allocated_completed_and_keeps_evidence()
    {
        var node = await RegisterNodeAsync();
        var created = await CreateAsync();
        Assert.Equal("Queued", created.Session.State);

        await TickAsync();
        var assignment = Assert.Single((await SyncAsync(node)).Sessions);
        Assert.Equal(SessionActions.Run, assignment.Action);
        Assert.Equal("Starting", (await GetAsync(created.Session.Id)).State);

        await SyncAsync(node, new SessionReport(created.Session.Id, SessionPhases.Ready, WebDriverSessionId: "wd-1"));
        var ready = await GetAsync(created.Session.Id);
        Assert.Equal("Ready", ready.State);
        Assert.Equal("fake-node", ready.NodeName);

        await StopAsync(created.Session.Id);
        await StopAsync(created.Session.Id);
        await TickAsync();
        Assert.Equal(SessionActions.Remove, Assert.Single((await SyncAsync(node)).Sessions).Action);
        await SyncAsync(node, new SessionReport(created.Session.Id, SessionPhases.Removed, ContainerLog: "bye"));

        var done = await GetAsync(created.Session.Id);
        Assert.Equal(("Completed", "Done"), (done.State, done.CleanupState));
        Assert.Empty((await SyncAsync(node)).Sessions);

        var artifacts = await _client.GetFromJsonAsync<List<ArtifactDto>>($"{ApiRoutes.Sessions}/{done.Id}/artifacts");
        var log = Assert.Single(artifacts!, a => a.Kind == "ContainerLog");
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData("bye"u8)), log.Sha256);
        Assert.Equal("bye", await _client.GetStringAsync(new Uri($"{ApiRoutes.Sessions}/{done.Id}/artifacts/{log.Id}", UriKind.Relative)));
        Assert.Contains(artifacts!, a => a.Kind == "Screenshot");

        var events = await _client.GetFromJsonAsync<List<SessionEventDto>>($"{ApiRoutes.Sessions}/{done.Id}/events");
        Assert.Equal("Requested", events![0].Type);
        Assert.Equal("Completed", events[^1].Type);
        Assert.Single(events, e => e.Type == "Stopping");
    }

    [Fact]
    public async Task Runtime_failure_is_recorded_and_still_cleaned_up()
    {
        var node = await RegisterNodeAsync();
        var created = await CreateAsync();
        await TickAsync();
        await SyncAsync(node);

        var response = await SyncAsync(node, new SessionReport(created.Session.Id, SessionPhases.Failed, "image pull failed"));

        Assert.Equal(SessionActions.Remove, Assert.Single(response.Sessions).Action);
        var failed = await GetAsync(created.Session.Id);
        Assert.Equal(("StartupFailed", "Pending", "image pull failed"), (failed.State, failed.CleanupState, failed.FailureReason));

        await SyncAsync(node, new SessionReport(created.Session.Id, SessionPhases.Removed));
        Assert.Equal("Done", (await GetAsync(created.Session.Id)).CleanupState);
    }

    [Fact]
    public async Task A_node_cannot_sync_without_its_secret_or_touch_other_nodes_sessions()
    {
        var owner = await RegisterNodeAsync();
        var created = await CreateAsync();
        await TickAsync();
        await SyncAsync(owner);
        var other = await RegisterNodeAsync("other-node", "browser:firefox");

        using var wrong = await SendSyncAsync(owner with { NodeSecret = "nope" });
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);

        var response = await SyncAsync(other, new SessionReport(created.Session.Id, SessionPhases.Failed, "not mine"));
        Assert.Empty(response.Sessions);
        Assert.Equal("Starting", (await GetAsync(created.Session.Id)).State);
    }

    [Fact]
    public async Task Internal_secrets_are_never_returned_by_public_endpoints()
    {
        var node = await RegisterNodeAsync();
        var created = await CreateAsync();
        await TickAsync();
        var secret = Assert.Single((await SyncAsync(node)).Sessions).RuntimeSecret!;

        foreach (var path in new[] { ApiRoutes.Sessions, $"{ApiRoutes.Sessions}/{created.Session.Id}", ApiRoutes.Nodes })
        {
            var body = await _client.GetStringAsync(new Uri(path, UriKind.Relative));
            Assert.DoesNotContain(secret, body, StringComparison.Ordinal);
            Assert.DoesNotContain(created.AccessToken, body, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(null, "session", HttpStatusCode.Unauthorized)]
    [InlineData("wrong-token", "session", HttpStatusCode.Unauthorized)]
    [InlineData("own", "se/grid/node/drain", HttpStatusCode.NotFound)]
    [InlineData("own", "session", HttpStatusCode.InternalServerError)]
    public async Task Web_driver_endpoint_requires_the_session_token(string? token, string path, HttpStatusCode expected)
    {
        var created = await CreateAsync();
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{ApiRoutes.WebDriver}/{path}")
        {
            Content = JsonContent.Create(new { }),
        };
        if (token is not null)
        {
            var secret = token == "own" ? created.AccessToken : token;
            request.Headers.Authorization = new AuthenticationHeaderValue(
                "Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{created.Session.Id:N}:{secret}")));
        }

        using var response = await _client.SendAsync(request);

        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task Viewer_needs_a_live_session_and_a_valid_ticket()
    {
        var created = await CreateAsync();

        using var connection = await _client.GetAsync(new Uri($"{ApiRoutes.Sessions}/{created.Session.Id}/connection", UriKind.Relative));
        Assert.Equal(HttpStatusCode.Conflict, connection.StatusCode);

        using var viewer = await _client.GetAsync(new Uri($"{ApiRoutes.Sessions}/{created.Session.Id}/viewer?ticket=9999999999.AB", UriKind.Relative));
        Assert.Equal(HttpStatusCode.Unauthorized, viewer.StatusCode);
    }

    [Fact]
    public async Task Requests_for_an_unexpected_host_name_are_refused()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, ApiRoutes.Sessions);
        request.Headers.Host = "192.168.65.254";

        using var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Unknown_session_returns_not_found()
    {
        using var response = await _client.PostAsync(new Uri($"{ApiRoutes.Sessions}/{Guid.NewGuid()}/stop", UriKind.Relative), null);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Node_drain_and_undrain_control_availability()
    {
        var node = await RegisterNodeAsync();
        Assert.True((await _client.GetFromJsonAsync<List<EnvironmentDto>>(ApiRoutes.Environments))!.Single(e => e.Id == "chrome").Available);

        using var drained = await _client.PostAsync(new Uri($"{ApiRoutes.Nodes}/{node.NodeId}/drain", UriKind.Relative), null);
        Assert.Equal(HttpStatusCode.OK, drained.StatusCode);
        Assert.Equal("Draining", (await drained.Content.ReadFromJsonAsync<NodeDto>())!.Status);
        Assert.False((await _client.GetFromJsonAsync<List<EnvironmentDto>>(ApiRoutes.Environments))!.Single(e => e.Id == "chrome").Available);

        using var resumed = await _client.PostAsync(new Uri($"{ApiRoutes.Nodes}/{node.NodeId}/undrain", UriKind.Relative), null);
        Assert.Equal(HttpStatusCode.OK, resumed.StatusCode);
        Assert.Equal("Online", (await resumed.Content.ReadFromJsonAsync<NodeDto>())!.Status);
        Assert.True((await _client.GetFromJsonAsync<List<EnvironmentDto>>(ApiRoutes.Environments))!.Single(e => e.Id == "chrome").Available);
    }

    [Fact]
    public async Task Playwright_sessions_reject_manual_mode_and_return_ws_endpoint()
    {
        using var bad = await _client.PostAsJsonAsync(ApiRoutes.Sessions, new CreateSessionRequest("playwright-chromium", "Manual"));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

        using var ok = await _client.PostAsJsonAsync(
            ApiRoutes.Sessions, new CreateSessionRequest("playwright-chromium", "Automated", TestName: "PW smoke"));
        Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
        var created = (await ok.Content.ReadFromJsonAsync<CreateSessionResponse>())!;
        Assert.Equal("Playwright", created.Session.Engine);
        Assert.NotNull(created.PlaywrightUrl);
        Assert.StartsWith("ws://", created.PlaywrightUrl, StringComparison.Ordinal);

        using var unauthorized = await _client.GetAsync(new Uri($"{ApiRoutes.Playwright}/{created.Session.Id:N}?token=wrong", UriKind.Relative));
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
    }

    [Fact]
    public async Task Test_runs_group_and_filter_sessions_and_complete_with_summary()
    {
        using var runRes = await _client.PostAsJsonAsync(
            ApiRoutes.Runs, new CreateTestRunRequest("Nightly suite", "main", "abc1234", Tags: ["ci", "nightly"]));
        Assert.Equal(HttpStatusCode.Created, runRes.StatusCode);
        var run = (await runRes.Content.ReadFromJsonAsync<TestRunDto>())!;

        using var s1Res = await _client.PostAsJsonAsync(
            ApiRoutes.Sessions, new CreateSessionRequest("chrome", "Automated", RecordVideo: true, TestRunId: run.Id, TestName: "Login"));
        Assert.Equal(HttpStatusCode.Created, s1Res.StatusCode);
        var s1 = (await s1Res.Content.ReadFromJsonAsync<CreateSessionResponse>())!;
        Assert.True(s1.Session.RecordVideo);
        Assert.Equal(run.Id, s1.Session.TestRunId);

        await CreateAsync();

        var filtered = await _client.GetFromJsonAsync<List<SessionDto>>($"{ApiRoutes.Sessions}?testRunId={run.Id}");
        Assert.Single(filtered!, s => s.Id == s1.Session.Id);

        var detail = await _client.GetFromJsonAsync<TestRunDetailDto>($"{ApiRoutes.Runs}/{run.Id}");
        Assert.Equal(1, detail!.Run.TotalSessions);
        Assert.Single(detail.Sessions);

        using var doneRes = await _client.PostAsJsonAsync(
            $"{ApiRoutes.Runs}/{run.Id}/complete", new CompleteTestRunRequest("Completed", "All green"));
        Assert.Equal(HttpStatusCode.OK, doneRes.StatusCode);
        var done = (await doneRes.Content.ReadFromJsonAsync<TestRunDto>())!;
        Assert.Equal("Completed", done.Status);
        Assert.Equal("All green", done.Summary);
    }

    [Fact]
    public async Task Node_and_client_can_upload_binary_artifacts()
    {
        var node = await RegisterNodeAsync();
        var created = await CreateAsync();
        await TickAsync();
        await SyncAsync(node);

        using var nodeUpload = new HttpRequestMessage(
            HttpMethod.Post, $"{ApiRoutes.NodeSessionArtifacts(node.NodeId, created.Session.Id)}?kind=Video&fileName=session.mp4")
        {
            Content = new ByteArrayContent([0, 0, 0, 24, 102, 116, 121, 112]),
        };
        nodeUpload.Headers.Authorization = new AuthenticationHeaderValue("Bearer", node.NodeSecret);
        using var nodeRes = await _client.SendAsync(nodeUpload);
        Assert.Equal(HttpStatusCode.OK, nodeRes.StatusCode);

        using var traceUpload = new HttpRequestMessage(
            HttpMethod.Post, $"{ApiRoutes.Sessions}/{created.Session.Id}/artifacts?kind=PlaywrightTrace&fileName=trace.zip")
        {
            Content = new ByteArrayContent([0x50, 0x4B, 0x03, 0x04]),
        };
        using var traceRes = await _client.SendAsync(traceUpload);
        Assert.Equal(HttpStatusCode.OK, traceRes.StatusCode);

        var artifacts = await _client.GetFromJsonAsync<List<ArtifactDto>>($"{ApiRoutes.Sessions}/{created.Session.Id}/artifacts");
        Assert.Contains(artifacts!, a => a.Kind == "Video" && a.FileName == "session.mp4");
        Assert.Contains(artifacts!, a => a.Kind == "PlaywrightTrace" && a.FileName == "trace.zip");
    }

    private async Task<RegisterNodeResponse> RegisterNodeAsync(string name = "fake-node", string capability = "browser:chrome")
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, ApiRoutes.RegisterNode)
        {
            Content = JsonContent.Create(new RegisterNodeRequest(
                name, "Linux", "X64", "0.1.0", 8, 16_000, ["docker", capability], "http://fake-node:5090/")),
        };
        request.Headers.Add(CrossLabHeaders.RegistrationToken, CrossLabApiFactory.RegistrationToken);
        using var response = await _client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<RegisterNodeResponse>())!;
    }

    private async Task<CreateSessionResponse> CreateAsync()
    {
        using var response = await _client.PostAsJsonAsync(ApiRoutes.Sessions, new CreateSessionRequest("chrome", "Automated"));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CreateSessionResponse>())!;
    }

    private async Task<HttpResponseMessage> SendSyncAsync(RegisterNodeResponse node, params SessionReport[] reports)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, ApiRoutes.NodeSessionSync(node.NodeId))
        {
            Content = JsonContent.Create(new NodeSyncRequest(reports)),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", node.NodeSecret);
        return await _client.SendAsync(request);
    }

    private async Task<NodeSyncResponse> SyncAsync(RegisterNodeResponse node, params SessionReport[] reports)
    {
        using var response = await SendSyncAsync(node, reports);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<NodeSyncResponse>())!;
    }

    private async Task<SessionDto> GetAsync(Guid id) => (await _client.GetFromJsonAsync<SessionDto>($"{ApiRoutes.Sessions}/{id}"))!;

    private async Task StopAsync(Guid id)
    {
        using var response = await _client.PostAsync(new Uri($"{ApiRoutes.Sessions}/{id}/stop", UriKind.Relative), null);
        response.EnsureSuccessStatusCode();
    }

    private async Task TickAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<CrossLab.Application.Identity.AccessContext>().UseSystem();
        await scope.ServiceProvider.GetRequiredService<SessionCoordinator>().TickAsync(CancellationToken.None);
    }
}
