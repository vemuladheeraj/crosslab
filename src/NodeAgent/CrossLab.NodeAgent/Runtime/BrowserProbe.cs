using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CrossLab.Contracts.Sessions;
using Microsoft.Extensions.Options;

namespace CrossLab.NodeAgent.Runtime;

public interface IBrowserProbe
{
    /// <summary>Waits until the WebDriver server in the container accepts sessions.</summary>
    Task WaitUntilReadyAsync(RuntimeEndpoints endpoints, string runtimeSecret, CancellationToken cancellationToken);

    /// <summary>Waits until the Playwright server port responds to HTTP.</summary>
    Task WaitUntilPlaywrightReadyAsync(RuntimeEndpoints endpoints, CancellationToken cancellationToken) =>
        WaitUntilReadyAsync(endpoints, string.Empty, cancellationToken);

    /// <summary>Opens a browser window for manual testing, reusing one that already exists.</summary>
    Task<string> OpenBrowserAsync(RuntimeEndpoints endpoints, string runtimeSecret, SessionAssignment assignment, CancellationToken cancellationToken);
}

public sealed class BrowserProbe(HttpClient http, IOptions<RuntimeOptions> options) : IBrowserProbe
{
    public static AuthenticationHeaderValue RouterAuthorization(string runtimeSecret) => new(
        "Basic",
        Convert.ToBase64String(Encoding.UTF8.GetBytes($"{SessionSecrets.RouterUser}:{SessionSecrets.RouterPassword(runtimeSecret)}")));

    public async Task WaitUntilPlaywrightReadyAsync(RuntimeEndpoints endpoints, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        var target = endpoints.Playwright ?? endpoints.WebDriver;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(options.Value.ReadinessTimeoutSeconds));
        try
        {
            while (true)
            {
                try
                {
                    using var response = await http.GetAsync(target, timeout.Token).ConfigureAwait(false);
                    if ((int)response.StatusCode is >= 200 and < 500)
                    {
                        return;
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException)
                {
                    // Still starting up.
                }

                await Task.Delay(TimeSpan.FromMilliseconds(500), timeout.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new InvalidOperationException("The Playwright server did not become ready in time.");
        }
    }

    public async Task WaitUntilReadyAsync(RuntimeEndpoints endpoints, string runtimeSecret, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(options.Value.ReadinessTimeoutSeconds));
        try
        {
            while (true)
            {
                var status = await TryGetStatusAsync(endpoints, runtimeSecret, timeout.Token).ConfigureAwait(false);
                // A server that already runs our browser reports "not ready" because its only slot is used.
                if (status is not null && (status["ready"]?.GetValue<bool>() == true || ExistingSession(status) is not null))
                {
                    return;
                }

                await Task.Delay(TimeSpan.FromMilliseconds(500), timeout.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new InvalidOperationException("The browser server did not become ready in time.");
        }
    }

    public async Task<string> OpenBrowserAsync(
        RuntimeEndpoints endpoints, string runtimeSecret, SessionAssignment assignment, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentNullException.ThrowIfNull(assignment);
        var browser = assignment.Browser;
        var status = await TryGetStatusAsync(endpoints, runtimeSecret, cancellationToken).ConfigureAwait(false);
        if (status is not null && ExistingSession(status) is { } existing)
        {
            return existing;
        }

        var driverBrowser = string.Equals(browser, "edge", StringComparison.OrdinalIgnoreCase)
            ? "MicrosoftEdge"
            : browser;
        // Files a tester downloads are kept as evidence.
        var alwaysMatch = new JsonObject { ["browserName"] = driverBrowser, ["se:downloadsEnabled"] = true };
        var logs = new JsonObject { ["browser"] = "ALL" };
        if (assignment.CaptureNetwork)
        {
            logs["performance"] = "ALL";
        }

        if (browser == "chrome")
        {
            alwaysMatch["goog:loggingPrefs"] = logs;
            alwaysMatch["goog:chromeOptions"] = new JsonObject { ["args"] = new JsonArray("--start-maximized") };
        }
        else if (string.Equals(browser, "edge", StringComparison.OrdinalIgnoreCase))
        {
            alwaysMatch["ms:loggingPrefs"] = logs;
            alwaysMatch["ms:edgeOptions"] = new JsonObject { ["args"] = new JsonArray("--start-maximized") };
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(endpoints.WebDriver, "session"))
        {
            Content = JsonContent.Create(new JsonObject { ["capabilities"] = new JsonObject { ["alwaysMatch"] = alwaysMatch } }),
        };
        request.Headers.Authorization = RouterAuthorization(runtimeSecret);
        using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var reply = await response.Content.ReadFromJsonAsync<JsonObject>(cancellationToken).ConfigureAwait(false);
        var driver = reply?["value"]?["sessionId"]?.GetValue<string>()
            ?? throw new InvalidOperationException("The browser did not return a WebDriver session.");
        if (NetworkProfiles.Find(assignment.NetworkProfile) is { } profile)
        {
            await SetNetworkAsync(endpoints, runtimeSecret, driver, profile, cancellationToken).ConfigureAwait(false);
        }

        return driver;
    }

    private async Task SetNetworkAsync(
        RuntimeEndpoints endpoints, string runtimeSecret, string driver, NetworkProfile profile, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Post, new Uri(endpoints.WebDriver, $"session/{Uri.EscapeDataString(driver)}/chromium/network_conditions"))
        {
            Content = JsonContent.Create(new { network_conditions = profile.ToChromiumConditions() }),
        };
        request.Headers.Authorization = RouterAuthorization(runtimeSecret);
        using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
    }

    private static string? ExistingSession(JsonNode status) =>
        (status["nodes"] as JsonArray ?? [])
            .SelectMany(n => n?["slots"] as JsonArray ?? [])
            .Select(s => s?["session"]?["sessionId"]?.GetValue<string>())
            .FirstOrDefault(id => id is not null);

    private async Task<JsonNode?> TryGetStatusAsync(RuntimeEndpoints endpoints, string runtimeSecret, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(endpoints.WebDriver, "status"));
        request.Headers.Authorization = RouterAuthorization(runtimeSecret);
        try
        {
            using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var body = await response.Content.ReadFromJsonAsync<JsonObject>(cancellationToken).ConfigureAwait(false);
            return body?["value"];
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException)
        {
            return null;
        }
    }
}
