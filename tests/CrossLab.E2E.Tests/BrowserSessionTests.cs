using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using CrossLab.Contracts;
using CrossLab.Contracts.Sessions;
using OpenQA.Selenium;
using OpenQA.Selenium.Chrome;
using OpenQA.Selenium.Firefox;
using OpenQA.Selenium.Remote;

namespace CrossLab.E2E.Tests;

/// <summary>Runs only against a live stack; otherwise reported as skipped, never as passed.</summary>
public sealed class LiveStackFactAttribute : FactAttribute
{
    public const string Variable = "CROSSLAB_E2E_URL";

    public LiveStackFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Variable)))
        {
            Skip = $"No browser was tested: set {Variable} to a running CrossLab API (needs Docker), e.g. http://localhost:5080/.";
        }
    }
}

public sealed class BrowserSessionTests : IDisposable
{
    private static readonly TimeSpan ReadyTimeout = TimeSpan.FromMinutes(5);

    private readonly Uri _baseUrl = new(Environment.GetEnvironmentVariable(LiveStackFactAttribute.Variable) ?? "http://localhost:5080/");
    private readonly HttpClient _api;
    private readonly List<Guid> _created = [];

    public BrowserSessionTests() => _api = E2EApi.CreateClient(_baseUrl);

    [LiveStackFact]
    public async Task Selenium_test_drives_chrome_and_quit_cleans_up()
    {
        var session = await CreateReadySessionAsync("chrome", "Automated");
        Assert.Single(Containers(session.Session.Id));

        using (var driver = new RemoteWebDriver(DriverUri(session), new ChromeOptions()))
        {
            driver.Navigate().GoToUrl("https://example.com");
            Assert.Equal("Example Domain", driver.Title);
            ((IJavaScriptExecutor)driver).ExecuteScript("console.log('crosslab-e2e-marker')");
            Assert.NotEmpty(driver.GetScreenshot().AsByteArray);
            Assert.Equal("Running", (await GetAsync(session.Session.Id)).State);

            using var shot = await _api.PostAsync(new Uri($"{ApiRoutes.Sessions}/{session.Session.Id}/screenshots", UriKind.Relative), null);
            Assert.Equal(HttpStatusCode.OK, shot.StatusCode);

            driver.Quit();
        }

        var ended = await WaitForAsync(session.Session.Id, s => s.CleanupState == "Done");
        Assert.Equal("Completed", ended.State);
        Assert.Empty(Containers(session.Session.Id));

        var artifacts = await _api.GetFromJsonAsync<List<ArtifactDto>>($"{ApiRoutes.Sessions}/{session.Session.Id}/artifacts");
        Assert.Contains(artifacts!, a => a.Kind == "Screenshot");
        Assert.Contains(artifacts!, a => a.Kind == "ContainerLog");
        Assert.Contains(artifacts!, a => a.Kind == "Metadata");
        var log = Assert.Single(artifacts!, a => a.Kind == "BrowserLog");
        Assert.Contains("crosslab-e2e-marker", await DownloadTextAsync(session.Session.Id, log.Id), StringComparison.Ordinal);

        var png = await _api.GetByteArrayAsync(new Uri(
            $"{ApiRoutes.Sessions}/{session.Session.Id}/artifacts/{artifacts!.First(a => a.Kind == "Screenshot").Id}", UriKind.Relative));
        Assert.Equal([0x89, 0x50, 0x4E, 0x47], png[..4]);
    }

    [LiveStackFact]
    public async Task A_client_cannot_reach_another_clients_browser()
    {
        var first = await CreateReadySessionAsync("chrome", "Automated");
        var second = await CreateReadySessionAsync("chrome", "Automated");
        using var firstDriver = new RemoteWebDriver(DriverUri(first), new ChromeOptions());
        using var secondDriver = new RemoteWebDriver(DriverUri(second), new ChromeOptions());
        var secondId = secondDriver.SessionId.ToString();

        // Valid credentials of session one, WebDriver id of session two.
        Assert.Equal(HttpStatusCode.NotFound, await WebDriverStatusAsync(first.Session.Id, first.AccessToken, $"session/{secondId}/url"));
        Assert.Equal(HttpStatusCode.Unauthorized, await WebDriverStatusAsync(second.Session.Id, first.AccessToken, $"session/{secondId}/url"));
        Assert.Equal(HttpStatusCode.OK, await WebDriverStatusAsync(second.Session.Id, second.AccessToken, $"session/{secondId}/url"));

        firstDriver.Quit();
        secondDriver.Quit();
        foreach (var id in new[] { first.Session.Id, second.Session.Id })
        {
            await WaitForAsync(id, s => s.CleanupState == "Done");
            Assert.Empty(Containers(id));
        }
    }

    [LiveStackFact]
    public async Task Manual_session_serves_the_viewer_and_stop_is_repeatable()
    {
        var session = await CreateReadySessionAsync("chrome", "Manual");
        var id = session.Session.Id;
        var connection = await _api.GetFromJsonAsync<SessionConnectionDto>($"{ApiRoutes.Sessions}/{id}/connection");

        using (var socket = new ClientWebSocket())
        {
            socket.Options.AddSubProtocol("binary");
            var url = new UriBuilder(new Uri(_baseUrl, connection!.ViewerPath)) { Scheme = _baseUrl.Scheme == Uri.UriSchemeHttps ? "wss" : "ws" }.Uri;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await socket.ConnectAsync(url, timeout.Token);
            var buffer = new byte[12];
            await socket.ReceiveAsync(buffer, timeout.Token);
            Assert.StartsWith("RFB ", Encoding.ASCII.GetString(buffer), StringComparison.Ordinal);
        }

        using var shot = await _api.PostAsync(new Uri($"{ApiRoutes.Sessions}/{id}/screenshots", UriKind.Relative), null);
        Assert.Equal(HttpStatusCode.OK, shot.StatusCode);

        await StopAsync(id);
        await StopAsync(id);
        var ended = await WaitForAsync(id, s => s.CleanupState == "Done");
        Assert.Equal("Completed", ended.State);
        await StopAsync(id);
        Assert.Empty(Containers(id));
    }

    [LiveStackFact]
    public async Task Selenium_test_drives_firefox()
    {
        var session = await CreateReadySessionAsync("firefox", "Automated");
        using (var driver = new RemoteWebDriver(DriverUri(session), new FirefoxOptions()))
        {
            driver.Navigate().GoToUrl("https://example.com");
            Assert.Equal("Example Domain", driver.Title);
            driver.Quit();
        }

        Assert.Equal("Completed", (await WaitForAsync(session.Session.Id, s => s.CleanupState == "Done")).State);
        Assert.Empty(Containers(session.Session.Id));
    }

    [LiveStackFact]
    public async Task Browser_reaches_the_internet_only_through_the_filtering_proxy()
    {
        var session = await CreateReadySessionAsync("chrome", "Automated");
        using var driver = new RemoteWebDriver(DriverUri(session), new ChromeOptions());

        driver.Navigate().GoToUrl("https://example.com");
        Assert.Equal("Example Domain", driver.Title);

        // A private address: the proxy refuses it whether or not anything listens there.
        driver.Navigate().GoToUrl("http://10.255.255.1/");
        Assert.Contains("ERR_ACCESS_DENIED", driver.PageSource, StringComparison.Ordinal);

        // Ignoring the proxy gets nowhere, because the session network has no route out.
        var container = $"crosslab-session-{session.Session.Id:N}";
        Assert.NotEqual(0, DockerExitCode("exec", container, "curl", "--silent", "--noproxy", "*", "--max-time", "5", "https://1.1.1.1/"));
        Assert.Equal(0, DockerExitCode("exec", container, "curl", "--silent", "--max-time", "15", "https://1.1.1.1/"));
        driver.Quit();
    }

    [LiveStackFact]
    public async Task Expired_session_is_timed_out_and_removed()
    {
        var session = await CreateReadySessionAsync("chrome", "Manual", timeoutMinutes: 1);

        var ended = await WaitForAsync(session.Session.Id, s => s.State == "TimedOut" && s.CleanupState == "Done");

        Assert.NotNull(ended.FailureReason);
        Assert.Empty(Containers(session.Session.Id));
    }

    public void Dispose()
    {
        // Do not leave containers behind when an assertion fails.
        foreach (var id in _created)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{ApiRoutes.Sessions}/{id}/stop");
            using var response = _api.Send(request);
        }

        _api.Dispose();
    }

    // One CPU each, so that two sessions fit on a two-CPU machine such as a hosted CI runner.
    private async Task<CreateSessionResponse> CreateReadySessionAsync(string environment, string mode, int timeoutMinutes = 10)
    {
        using var response = await _api.PostAsJsonAsync(
            ApiRoutes.Sessions, new CreateSessionRequest(environment, mode, timeoutMinutes, Cpu: 1));
        response.EnsureSuccessStatusCode();
        var created = (await response.Content.ReadFromJsonAsync<CreateSessionResponse>())!;
        _created.Add(created.Session.Id);
        await WaitForAsync(created.Session.Id, s => s.State == "Ready");
        return created;
    }

    private Uri DriverUri(CreateSessionResponse session) => new UriBuilder(new Uri(_baseUrl, ApiRoutes.WebDriver))
    {
        UserName = session.Session.Id.ToString("N"),
        Password = session.AccessToken,
    }.Uri;

    private async Task<HttpStatusCode> WebDriverStatusAsync(Guid id, string token, string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{ApiRoutes.WebDriver}/{path}");
        request.Headers.Authorization = new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{id:N}:{token}")));
        using var response = await _api.SendAsync(request);
        return response.StatusCode;
    }

    private Task<string> DownloadTextAsync(Guid sessionId, Guid artifactId) =>
        _api.GetStringAsync(new Uri($"{ApiRoutes.Sessions}/{sessionId}/artifacts/{artifactId}", UriKind.Relative));

    private async Task<SessionDto> GetAsync(Guid id) => (await _api.GetFromJsonAsync<SessionDto>($"{ApiRoutes.Sessions}/{id}"))!;

    private async Task StopAsync(Guid id)
    {
        using var response = await _api.PostAsync(new Uri($"{ApiRoutes.Sessions}/{id}/stop", UriKind.Relative), null);
        response.EnsureSuccessStatusCode();
    }

    private async Task<SessionDto> WaitForAsync(Guid id, Func<SessionDto, bool> done)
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
                failed || clock.Elapsed > ReadyTimeout,
                $"Session {id} is {session.State}/{session.CleanupState}: {session.FailureReason}");
            await Task.Delay(500);
        }
    }

    /// <summary>Asks Docker directly, so cleanup is verified independently of what CrossLab reports.</summary>
    private static int DockerExitCode(params string[] arguments)
    {
        var start = new ProcessStartInfo("docker") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        process.StandardOutput.ReadToEnd();
        process.StandardError.ReadToEnd();
        process.WaitForExit();
        return process.ExitCode;
    }

    private static string[] Containers(Guid sessionId)
    {
        var start = new ProcessStartInfo("docker") { RedirectStandardOutput = true, UseShellExecute = false };
        foreach (var argument in new[] { "ps", "--all", "--quiet", "--filter", $"label=crosslab.session={sessionId}" })
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
        return output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }
}
