using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using CrossLab.Application.Sessions;
using CrossLab.Contracts;
using CrossLab.Contracts.Nodes;
using CrossLab.Contracts.Sessions;
using Microsoft.Extensions.DependencyInjection;

namespace CrossLab.Api.IntegrationTests;

public sealed class AndroidSessionApiTests : IDisposable
{
    private static readonly CreateSessionRequest Request = new("android", "Automated", AvdName: "Crosslab_Pixel");

    private readonly CrossLabApiFactory _factory = new();
    private readonly HttpClient _client;

    public AndroidSessionApiTests() => _client = _factory.CreateClient();

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [Fact]
    public async Task Android_session_goes_through_the_whole_lifecycle()
    {
        var node = await RegisterAsync();
        using var response = await _client.PostAsJsonAsync(ApiRoutes.Sessions, Request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = (await response.Content.ReadFromJsonAsync<CreateSessionResponse>())!;
        Assert.Equal("Android", created.Session.Engine);
        Assert.Equal(new AndroidSessionInfo("Crosslab_Pixel", null, null), created.Session.Android);
        Assert.Empty(created.WebDriverUrl);
        Assert.Null(created.PlaywrightUrl);

        await TickAsync();
        var assignment = Assert.Single((await SyncAsync(node)).Sessions);
        Assert.Equal(("Android", "Crosslab_Pixel", SessionActions.Run), (assignment.Engine, assignment.AvdName, assignment.Action));
        Assert.Null(assignment.RuntimeSecret);

        var id = created.Session.Id;
        var android = new AndroidSessionInfo("Crosslab_Pixel", Guid.NewGuid(), "emulator-5554");
        await SyncAsync(node, new SessionReport(id, SessionPhases.Starting, "Booting", Android: android));
        Assert.Equal(("Starting", android), await StateAsync(id));
        await SyncAsync(node, new SessionReport(id, SessionPhases.Ready, Android: android));
        Assert.Equal(("Ready", android), await StateAsync(id));

        // There is no remote access to the device yet.
        using var connection = await _client.GetAsync(new Uri($"{ApiRoutes.Sessions}/{id}/connection", UriKind.Relative));
        Assert.Equal(HttpStatusCode.Conflict, connection.StatusCode);
        using var screenshot = await _client.PostAsync(new Uri($"{ApiRoutes.Sessions}/{id}/screenshots", UriKind.Relative), null);
        Assert.Equal(HttpStatusCode.Conflict, screenshot.StatusCode);

        await StopAsync(id);
        await TickAsync();
        Assert.Equal(SessionActions.Remove, Assert.Single((await SyncAsync(node)).Sessions).Action);
        Assert.Empty((await SyncAsync(node, new SessionReport(id, SessionPhases.Removed))).Sessions);

        // What served the session stays on record.
        Assert.Equal(("Completed", android), await StateAsync(id));
        Assert.Single((await _client.GetFromJsonAsync<List<SessionDto>>($"{ApiRoutes.Sessions}?engine=Android"))!);
    }

    [Fact]
    public async Task One_avd_serves_one_session_at_a_time()
    {
        var node = await RegisterAsync();
        Guid[] ids = [await CreateAsync(), await CreateAsync()];
        await TickAsync();
        await TickAsync();

        var first = Assert.Single((await SyncAsync(node)).Sessions).SessionId;
        var second = ids.Single(id => id != first);
        Assert.Equal("Queued", (await StateAsync(second)).State);

        await StopAsync(first);
        await TickAsync();
        await SyncAsync(node, new SessionReport(first, SessionPhases.Removed));
        // Stopped before it was ready.
        Assert.Equal("Cancelled", (await StateAsync(first)).State);
        await TickAsync();
        Assert.Equal(second, Assert.Single((await SyncAsync(node)).Sessions).SessionId);
    }

    [Fact]
    public async Task Node_failure_reason_reaches_the_user()
    {
        var node = await RegisterAsync();
        var id = await CreateAsync();
        await TickAsync();
        await SyncAsync(node);
        await SyncAsync(node, new SessionReport(id, SessionPhases.Failed, "Android did not become ready."));

        var session = (await _client.GetFromJsonAsync<SessionDto>($"{ApiRoutes.Sessions}/{id}"))!;
        Assert.Equal("Android did not become ready.", session.FailureReason);
        Assert.Equal("StartupFailed", session.State);
    }

    [Theory]
    [InlineData(null, "Automated", 2d)]
    [InlineData("unknown", "Automated", 2d)]
    [InlineData("-read-only", "Automated", 2d)]
    [InlineData("a b", "Automated", 2d)]
    [InlineData("../x", "Automated", 2d)]
    [InlineData("Crosslab_Pixel", "Manual", 2d)]
    [InlineData("Crosslab_Pixel", "Automated", 1.5)]
    public async Task Invalid_requests_are_rejected(string? avd, string mode, double cpu)
    {
        await RegisterAsync();
        using var response = await _client.PostAsJsonAsync(
            ApiRoutes.Sessions, new CreateSessionRequest("android", mode, Cpu: cpu, AvdName: avd));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Node_that_is_not_ready_gets_no_session()
    {
        await RegisterAsync("android:avd:crosslab_pixel");
        using var response = await _client.PostAsJsonAsync(ApiRoutes.Sessions, Request);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Browser_sessions_do_not_carry_android_details()
    {
        await RegisterAsync("docker", "browser:chrome");
        using var response = await _client.PostAsJsonAsync(ApiRoutes.Sessions, new CreateSessionRequest("chrome", "Automated"));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.DoesNotContain("\"android\"", await response.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
    }

    private async Task<RegisterNodeResponse> RegisterAsync(params string[] capabilities)
    {
        // An Android-only node needs no gateway.
        using var request = new HttpRequestMessage(HttpMethod.Post, ApiRoutes.RegisterNode)
        {
            Content = JsonContent.Create(new RegisterNodeRequest(
                "android-node", "Linux", "X64", "0.1.0", 8, 16_000,
                capabilities.Length > 0 ? capabilities : ["android:ready", "android:avd:Crosslab_Pixel"],
                capabilities.Contains("docker") ? "http://node:5090/" : null)),
        };
        request.Headers.Add(CrossLabHeaders.RegistrationToken, CrossLabApiFactory.RegistrationToken);
        using var response = await _client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<RegisterNodeResponse>())!;
    }

    private async Task<Guid> CreateAsync()
    {
        using var response = await _client.PostAsJsonAsync(ApiRoutes.Sessions, Request);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<CreateSessionResponse>())!.Session.Id;
    }

    private async Task StopAsync(Guid id)
    {
        using var response = await _client.PostAsync(new Uri($"{ApiRoutes.Sessions}/{id}/stop", UriKind.Relative), null);
        response.EnsureSuccessStatusCode();
    }

    private async Task<(string State, AndroidSessionInfo? Android)> StateAsync(Guid id)
    {
        var session = (await _client.GetFromJsonAsync<SessionDto>($"{ApiRoutes.Sessions}/{id}"))!;
        return (session.State, session.Android);
    }

    private async Task<NodeSyncResponse> SyncAsync(RegisterNodeResponse node, params SessionReport[] reports)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, ApiRoutes.NodeSessionSync(node.NodeId))
        {
            Content = JsonContent.Create(new NodeSyncRequest(reports)),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", node.NodeSecret);
        using var response = await _client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<NodeSyncResponse>())!;
    }

    private async Task TickAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<CrossLab.Application.Identity.AccessContext>().UseSystem();
        await scope.ServiceProvider.GetRequiredService<SessionCoordinator>().TickAsync(CancellationToken.None);
    }
}
