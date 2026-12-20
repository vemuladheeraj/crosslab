using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using CrossLab.Contracts;
using CrossLab.Contracts.Nodes;
using CrossLab.Contracts.Sessions;

namespace CrossLab.E2E.Tests;

/// <summary>Runs only against a live API with an Android-ready node; otherwise reported as skipped, never as passed.</summary>
public sealed class LiveAndroidFactAttribute : FactAttribute
{
    public const string UrlVariable = "CROSSLAB_ANDROID_E2E_URL";
    public const string AvdVariable = "CROSSLAB_ANDROID_E2E_AVD";

    public LiveAndroidFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(UrlVariable))
            || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(AvdVariable)))
        {
            Skip = $"No Android emulator was tested: set {UrlVariable} and {AvdVariable} to a running CrossLab API with an Android-ready node.";
        }
    }
}

public sealed class AndroidSessionTests : IDisposable
{
    private static readonly TimeSpan ReadyTimeout = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan CleanupTimeout = TimeSpan.FromMinutes(2);

    private readonly Uri _baseUrl = new(Environment.GetEnvironmentVariable(LiveAndroidFactAttribute.UrlVariable) ?? "http://localhost:5080/");
    private readonly string _avdName = Environment.GetEnvironmentVariable(LiveAndroidFactAttribute.AvdVariable) ?? string.Empty;
    private readonly HttpClient _api;
    private readonly List<Guid> _created = [];

    public AndroidSessionTests() => _api = new HttpClient { BaseAddress = _baseUrl };

    [LiveAndroidFact]
    public async Task Android_session_discovers_node_boots_reports_artifacts_and_cleans_up()
    {
        var nodes = await _api.GetFromJsonAsync<List<NodeDto>>(ApiRoutes.Nodes);
        Assert.NotNull(nodes);
        var node = nodes.FirstOrDefault(n =>
            n.Status == "Online"
            && n.Capabilities.Contains("android:ready", StringComparer.OrdinalIgnoreCase)
            && n.Capabilities.Contains($"android:avd:{_avdName}", StringComparer.OrdinalIgnoreCase));
        Assert.NotNull(node);
        var hasAppium = node.Capabilities.Contains("android:appium:enabled", StringComparer.OrdinalIgnoreCase);

        var created = await CreateReadySessionAsync();
        var id = created.Session.Id;
        var ready = await GetAsync(id);
        Assert.Equal("Android", ready.Engine);
        Assert.NotNull(ready.Android);
        Assert.Equal(_avdName, ready.Android.AvdName, ignoreCase: true);
        Assert.NotNull(ready.Android.EmulatorInstanceId);
        Assert.Matches(@"^emulator-\d+$", ready.Android.AdbSerial!);
        Assert.Equal(hasAppium, created.WebDriverUrl.Length > 0);
        Assert.Equal(hasAppium, ready.Android.AppiumSessionId is not null);
        Assert.Null(created.PlaywrightUrl);

        var filtered = await _api.GetFromJsonAsync<List<SessionDto>>($"{ApiRoutes.Sessions}?engine=Android");
        Assert.Contains(filtered!, s => s.Id == id);

        // There is no live viewer for Android sessions.
        using var connection = await _api.GetAsync(new Uri($"{ApiRoutes.Sessions}/{id}/connection", UriKind.Relative));
        Assert.Equal(HttpStatusCode.Conflict, connection.StatusCode);
        if (hasAppium)
        {
            using var shot = await _api.PostAsync(new Uri($"{ApiRoutes.Sessions}/{id}/screenshots", UriKind.Relative), null);
            Assert.Equal(HttpStatusCode.OK, shot.StatusCode);
        }

        // Duplicate stop requests are safe and idempotent.
        await StopAsync(id);
        await StopAsync(id);
        var ended = await WaitForAsync(id, s => s.CleanupState == "Done", CleanupTimeout);
        Assert.Equal("Completed", ended.State);
        Assert.Equal(ready.Android.EmulatorInstanceId, ended.Android?.EmulatorInstanceId);
        Assert.Equal(ready.Android.AdbSerial, ended.Android?.AdbSerial);
        await StopAsync(id);

        var artifacts = await _api.GetFromJsonAsync<List<ArtifactDto>>($"{ApiRoutes.Sessions}/{id}/artifacts");
        Assert.NotNull(artifacts);
        Assert.Contains(artifacts, a => a.Kind == "Metadata");
    }

    [LiveAndroidFact]
    public async Task Invalid_android_session_requests_are_rejected()
    {
        var cases = new[]
        {
            new CreateSessionRequest("android", "Automated", AvdName: null),
            new CreateSessionRequest("android", "Automated", AvdName: "crosslab_does_not_exist"),
            new CreateSessionRequest("android", "Manual", AvdName: _avdName),
            new CreateSessionRequest("android", "Automated", Cpu: 1.5, AvdName: _avdName),
        };

        foreach (var request in cases)
        {
            using var response = await _api.PostAsJsonAsync(ApiRoutes.Sessions, request);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
    }

    [LiveAndroidFact]
    public async Task Concurrent_requests_for_same_avd_serialize_cleanly()
    {
        var first = await CreateAsync();
        var second = await CreateAsync();
        var firstSession = await WaitForAsync(first.Session.Id, s => s.State == "Ready", ReadyTimeout);
        var secondDuringFirst = await GetAsync(second.Session.Id);

        Assert.Equal("Queued", secondDuringFirst.State);

        await StopAsync(first.Session.Id);
        var firstEnded = await WaitForAsync(first.Session.Id, s => s.CleanupState == "Done", CleanupTimeout);
        Assert.Equal("Completed", firstEnded.State);

        var secondReady = await WaitForAsync(second.Session.Id, s => s.State == "Ready", ReadyTimeout);
        Assert.NotEqual(firstSession.Android!.EmulatorInstanceId, secondReady.Android!.EmulatorInstanceId);

        await StopAsync(second.Session.Id);
        var secondEnded = await WaitForAsync(second.Session.Id, s => s.CleanupState == "Done", CleanupTimeout);
        Assert.Equal("Completed", secondEnded.State);
    }

    public void Dispose()
    {
        foreach (var id in _created)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, $"{ApiRoutes.Sessions}/{id}/stop");
                using var response = _api.Send(request);
            }
            catch (HttpRequestException)
            {
                // Best-effort cleanup on test teardown.
            }
        }

        _api.Dispose();
    }

    private async Task<CreateSessionResponse> CreateAsync(int timeoutMinutes = 10)
    {
        using var response = await _api.PostAsJsonAsync(
            ApiRoutes.Sessions, new CreateSessionRequest("android", "Automated", timeoutMinutes, Cpu: 2, MemoryMb: 2048, AvdName: _avdName));
        response.EnsureSuccessStatusCode();
        var created = (await response.Content.ReadFromJsonAsync<CreateSessionResponse>())!;
        _created.Add(created.Session.Id);
        return created;
    }

    private async Task<CreateSessionResponse> CreateReadySessionAsync(int timeoutMinutes = 10)
    {
        var created = await CreateAsync(timeoutMinutes);
        await WaitForAsync(created.Session.Id, s => s.State == "Ready", ReadyTimeout);
        return created;
    }

    private async Task<SessionDto> GetAsync(Guid id) =>
        (await _api.GetFromJsonAsync<SessionDto>($"{ApiRoutes.Sessions}/{id}"))!;

    private async Task StopAsync(Guid id)
    {
        using var response = await _api.PostAsync(new Uri($"{ApiRoutes.Sessions}/{id}/stop", UriKind.Relative), null);
        response.EnsureSuccessStatusCode();
    }

    private async Task<SessionDto> WaitForAsync(Guid id, Func<SessionDto, bool> done, TimeSpan timeout)
    {
        var clock = Stopwatch.StartNew();
        while (true)
        {
            var session = await GetAsync(id);
            if (done(session))
            {
                return session;
            }

            var failed = session.State is "AllocationFailed" or "StartupFailed" or "ExecutionFailed";
            Assert.False(
                failed || clock.Elapsed > timeout,
                $"Android session {id} is {session.State}/{session.CleanupState}: {session.FailureReason}");
            await Task.Delay(500);
        }
    }
}
