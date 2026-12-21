# Running Selenium tests against CrossLab (C#)

A CrossLab session is one isolated browser. Create it through the API with an API key, then point `RemoteWebDriver` at the `webDriverUrl` you get back. That URL is `http://<sessionId>:<token>@<host>/wd/hub`; Selenium sends the two values as HTTP Basic credentials, so a client can only reach its own browser.

`Program.cs` (package `Selenium.WebDriver` 4.55.0):

```csharp
using System.Net.Http.Json;
using System.Text.Json;
using OpenQA.Selenium.Chrome;
using OpenQA.Selenium.Remote;

var baseUrl = new Uri(Environment.GetEnvironmentVariable("CROSSLAB_URL") ?? "http://localhost:5080/");
using var api = new HttpClient { BaseAddress = baseUrl };
// An API key from the dashboard's API keys page or `crosslab keys create`, with the sessions scopes.
api.DefaultRequestHeaders.Authorization = new("Bearer", Environment.GetEnvironmentVariable("CROSSLAB_API_KEY"));

// 1. Ask CrossLab for an isolated Chrome.
var response = await api.PostAsJsonAsync("api/v1/sessions", new { environmentId = "chrome", mode = "Automated" });
response.EnsureSuccessStatusCode();
var created = await response.Content.ReadFromJsonAsync<JsonElement>();
var id = created.GetProperty("session").GetProperty("id").GetString();
// The URL carries this session's credentials; it is returned only once.
var webDriverUrl = new UriBuilder(created.GetProperty("webDriverUrl").GetString()!) { Host = baseUrl.Host, Port = baseUrl.Port }.Uri;

// 2. Wait until the browser is ready.
string state;
do
{
    await Task.Delay(1000);
    var session = await api.GetFromJsonAsync<JsonElement>($"api/v1/sessions/{id}");
    state = session.GetProperty("state").GetString()!;
    if (state.EndsWith("Failed") || state is "TimedOut" or "Cancelled")
        throw new InvalidOperationException($"Session {state}");
}
while (state != "Ready");

// 3. An ordinary Selenium test. Only the URL differs.
using var driver = new RemoteWebDriver(webDriverUrl, new ChromeOptions());
driver.Navigate().GoToUrl("https://example.com");
Console.WriteLine(driver.Title);
driver.Quit(); // also stops the CrossLab session and removes its container
```

Expected output: `Example Domain`.

## Using an existing test suite

Create the session in your fixture setup (steps 1 and 2) and pass `webDriverUrl` to the driver your tests already use. Match the options to the environment: `ChromeOptions` for `chrome`, `FirefoxOptions` for `firefox`.

## What differs from a plain Selenium Grid

| Behaviour | Detail |
|---|---|
| One driver per session | A second `new RemoteWebDriver` on the same URL is refused. |
| `driver.Quit()` | Returns at once. CrossLab then takes a last screenshot and the browser console log, and removes the container. |
| Not ready yet | Creating a driver before the session is `Ready` fails with `session not created`. |
| CDP and BiDi | Not routed. `se:cdp` is removed from the returned capabilities. |
| Admin endpoints | Only `status` and `session/...` are forwarded. |
| Manual sessions | WebDriver access is refused. |
| Chrome console logs | CrossLab adds `goog:loggingPrefs` if you did not set it, so logs can be kept. |

## The repository's own browser tests

```powershell
docker compose --profile e2e run --rm --build e2e
```
