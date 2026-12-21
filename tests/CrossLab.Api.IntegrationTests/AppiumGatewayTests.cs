using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using CrossLab.Application.Sessions;
using CrossLab.Contracts;
using CrossLab.Contracts.Nodes;
using CrossLab.Contracts.Sessions;
using Microsoft.Extensions.DependencyInjection;

namespace CrossLab.Api.IntegrationTests;

public sealed class AppiumGatewayTests : IDisposable
{
    private readonly CrossLabApiFactory _factory = new();
    private readonly HttpClient _client;

    public AppiumGatewayTests() => _client = _factory.CreateClient();

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [Fact]
    public async Task Authorized_android_session_handshake_isolation_status_and_admin_blocking()
    {
        var node = await RegisterAsync();
        var (a, aToken, aAppium) = await CreateReadyAndroidWithAppiumAsync(node, "appium-a", 8200);
        var (b, bToken, bAppium) = await CreateReadyAndroidWithAppiumAsync(node, "appium-b", 8201, "crosslab_b");

        // System port must never leak in public SessionDto.
        var publicJson = await _client.GetStringAsync(new Uri($"{ApiRoutes.Sessions}/{a}", UriKind.Relative));
        Assert.DoesNotContain("systemPort", publicJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("8200", publicJson, StringComparison.Ordinal);

        // The node gateway serves automation only: there is no viewer, so no ticket or password is issued.
        using (var r = await _client.GetAsync(new Uri($"{ApiRoutes.Sessions}/{a}/connection", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        }

        // Unauthorized / unknown session -> 401.
        using (var unauth = NewRequest(HttpMethod.Get, $"{ApiRoutes.WebDriver}/status", Guid.NewGuid(), "bad-token"))
        using (var r = await _client.SendAsync(unauth))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        }

        // Authorized status returns CrossLab-scoped ready state.
        using (var status = NewRequest(HttpMethod.Get, $"{ApiRoutes.WebDriver}/status", a, aToken))
        using (var r = await _client.SendAsync(status))
        {
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
            using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
            Assert.True(doc.RootElement.GetProperty("value").GetProperty("ready").GetBoolean());
        }

        // Authorized POST /wd/hub/session returns managed AppiumSessionId without exposing systemPort.
        using (var create = NewJsonRequest(
            HttpMethod.Post,
            $"{ApiRoutes.WebDriver}/session",
            a,
            aToken,
            """{"capabilities":{"alwaysMatch":{"platformName":"Android","appium:automationName":"UiAutomator2"}}}"""))
        using (var r = await _client.SendAsync(create))
        {
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
            var text = await r.Content.ReadAsStringAsync();
            Assert.Contains(aAppium, text, StringComparison.Ordinal);
            Assert.DoesNotContain("systemPort", text, StringComparison.OrdinalIgnoreCase);
        }

        // Reserved capability override -> 400.
        using (var overrideReq = NewJsonRequest(
            HttpMethod.Post,
            $"{ApiRoutes.WebDriver}/session",
            a,
            aToken,
            """{"capabilities":{"alwaysMatch":{"appium:udid":"emulator-9999"}}}"""))
        using (var r = await _client.SendAsync(overrideReq))
        {
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        }

        // Cross-session isolation: session A token calling session B Appium session id -> 404.
        using (var cross = NewRequest(HttpMethod.Get, $"{ApiRoutes.WebDriver}/session/{bAppium}/source", a, aToken))
        using (var r = await _client.SendAsync(cross))
        {
            Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        }

        // Malformed / traversal / admin endpoints rejected.
        foreach (var blocked in new[]
        {
            $"{ApiRoutes.WebDriver}/sessions",
            $"{ApiRoutes.WebDriver}/session/{aAppium}/manage",
            $"{ApiRoutes.WebDriver}/session/{aAppium}/driver",
            $"{ApiRoutes.WebDriver}/session/{aAppium}/plugin",
            $"{ApiRoutes.WebDriver}/session/{aAppium}/shutdown",
            $"{ApiRoutes.WebDriver}/session/{aAppium}/reset",
            $"{ApiRoutes.WebDriver}/session/{aAppium}/..%2f..%2fstatus",
        })
        {
            using var req = NewRequest(HttpMethod.Get, blocked, a, aToken);
            using var r = await _client.SendAsync(req);
            Assert.True(r.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest, $"{blocked} returned {r.StatusCode}");
        }

        // DELETE stops CrossLab session cleanly.
        using (var del = NewRequest(HttpMethod.Delete, $"{ApiRoutes.WebDriver}/session/{bAppium}", b, bToken))
        using (var r = await _client.SendAsync(del))
        {
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        }

        var stopped = (await _client.GetFromJsonAsync<SessionDto>($"{ApiRoutes.Sessions}/{b}"))!;
        Assert.Equal("Stopping", stopped.State);

        // Calling stopped session rejects new commands.
        using (var afterStop = NewRequest(HttpMethod.Get, $"{ApiRoutes.WebDriver}/session/{bAppium}/source", b, bToken))
        using (var r = await _client.SendAsync(afterStop))
        {
            Assert.Equal(HttpStatusCode.InternalServerError, r.StatusCode);
        }
    }

    private async Task<RegisterNodeResponse> RegisterAsync()
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, ApiRoutes.RegisterNode)
        {
            Content = JsonContent.Create(new RegisterNodeRequest(
                "android-appium-node", "Windows", "X64", "0.1.0", 8, 16_000,
                [
                    "android:ready",
                    "android:avd:crosslab_a",
                    "android:avd:crosslab_b",
                    "android:appium:enabled",
                    "android:appium:server:available",
                    "android:appium:driver:uiautomator2:available",
                ],
                "http://127.0.0.1:5090/")),
        };
        request.Headers.Add(CrossLabHeaders.RegistrationToken, CrossLabApiFactory.RegistrationToken);
        using var response = await _client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<RegisterNodeResponse>())!;
    }

    private async Task<(Guid Id, string Token, string AppiumId)> CreateReadyAndroidWithAppiumAsync(
        RegisterNodeResponse node, string appiumId, int systemPort, string avd = "crosslab_a")
    {
        using var resp = await _client.PostAsJsonAsync(
            ApiRoutes.Sessions, new CreateSessionRequest("android", "Automated", AvdName: avd));
        resp.EnsureSuccessStatusCode();
        var created = (await resp.Content.ReadFromJsonAsync<CreateSessionResponse>())!;
        Assert.NotEmpty(created.WebDriverUrl);

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<CrossLab.Application.Identity.AccessContext>().UseSystem();
            await scope.ServiceProvider.GetRequiredService<SessionCoordinator>().TickAsync(CancellationToken.None);
        }

        await SyncAsync(node);
        var info = new AndroidSessionInfo(avd, Guid.NewGuid(), "emulator-5554", appiumId, "Ready");
        await SyncAsync(node, new SessionReport(created.Session.Id, SessionPhases.Ready, Android: info, SystemPort: systemPort));
        return (created.Session.Id, created.AccessToken, appiumId);
    }

    private async Task SyncAsync(RegisterNodeResponse node, params SessionReport[] reports)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, ApiRoutes.NodeSessionSync(node.NodeId))
        {
            Content = JsonContent.Create(new NodeSyncRequest(reports)),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", node.NodeSecret);
        using var response = await _client.SendAsync(request);
        response.EnsureSuccessStatusCode();
    }

    private static HttpRequestMessage NewRequest(HttpMethod method, string path, Guid sessionId, string token)
    {
        var req = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
        req.Headers.Authorization = new AuthenticationHeaderValue(
            "Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{sessionId:N}:{token}")));
        return req;
    }

    private static HttpRequestMessage NewJsonRequest(HttpMethod method, string path, Guid sessionId, string token, string json)
    {
        var req = NewRequest(method, path, sessionId, token);
        req.Content = new StringContent(json, Encoding.UTF8, "application/json");
        return req;
    }
}
