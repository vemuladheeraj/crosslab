# CrossLab.Client

.NET client for [CrossLab](https://github.com/vemuladheeraj/crosslab), the self-hosted browser and Android test lab. It
starts sessions, collects evidence and reports test runs. Drive the browser or device itself with Selenium, Playwright or
Appium.

Needs .NET 10. The package has the same version number as the CrossLab release it was made for and works with that and
later minor releases.

```csharp
using CrossLab.Client;
using OpenQA.Selenium.Chrome;
using OpenQA.Selenium.Remote;

// Reads CROSSLAB_URL and CROSSLAB_API_KEY.
using var crosslab = new CrossLabClient(CrossLabClientOptions.FromEnvironment());

var run = await crosslab.Runs.CreateAsync(new("Checkout", Branch: "main"));
await using (var session = await crosslab.Sessions.StartAsync(
    new("chrome", "Automated", TestRunId: run.Id, TestName: "Buys a book", RecordVideo: true)))
{
    using var driver = new RemoteWebDriver(new Uri(session.WebDriverUrl), new ChromeOptions());
    driver.Navigate().GoToUrl("https://example.com");
} // Stops the session, also when the test fails.

await crosslab.Runs.CompleteAsync(run.Id); // Failed if a session or an imported test failed.
```

With Playwright: `ConnectAsync(session.PlaywrightUrl!, new() { Headers = session.PlaywrightHeaders })`.
`session.WebDriverUrl` and `session.PlaywrightHeaders` contain the session's credential. Do not log them.

## API keys

Create a key on the dashboard's API keys page or with `crosslab keys create`. The example needs the scopes
`sessions:view`, `sessions:create`, `sessions:control` and `runs:write`.

## Dependency injection

```csharp
builder.Services.AddCrossLabClient(options =>
{
    options.BaseUrl = new Uri(builder.Configuration["CrossLab:Url"]!);
    options.ApiKey = builder.Configuration["CrossLab:ApiKey"];
});
```

The call returns the `IHttpClientBuilder`, to add a proxy, a private certificate authority or logging handlers.

## Errors

| Exception | Meaning |
| --- | --- |
| `CrossLabValidationException` | A field is wrong; see `Errors` |
| `CrossLabAuthenticationException` | The key is wrong, revoked or expired |
| `CrossLabPermissionException` | The key lacks a scope |
| `CrossLabNotFoundException` | It does not exist, or the key may not see it |
| `CrossLabConflictException` | The current state does not allow it |
| `CrossLabRateLimitException` | Too many requests or sessions; see `RetryAfter` |
| `CrossLabSessionException` | A session ended or was not ready in time; see `Session` |
| `CrossLabConnectionException` | CrossLab cannot be reached |

All derive from `CrossLabException`. Reads are repeated up to three times after a broken connection, `429`, `502` or `503`.
Changes are never repeated, because a session could then be started twice.

## Lists

`Sessions.ListAsync` and `Runs.ListAsync` return one page. `ListAllAsync` reads every page:

```csharp
await foreach (var s in crosslab.Sessions.ListAllAsync(new(State: "Failed"))) Console.WriteLine($"{s.TestName}: {s.FailureReason}");
```
