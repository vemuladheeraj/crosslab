using CrossLab.Client;
using OpenQA.Selenium;
using OpenQA.Selenium.Chrome;
using OpenQA.Selenium.Firefox;
using OpenQA.Selenium.Remote;
using Xunit;
using Xunit.Abstractions;

namespace SeleniumSample;

/// <summary>Each test starts its own browser, so tests can run at the same time.</summary>
public sealed class ExampleTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("chrome")]
    [InlineData("firefox")]
    public async Task Signing_up_greets_the_person(string browser)
    {
        // Reads CROSSLAB_URL and CROSSLAB_API_KEY.
        using var crosslab = new CrossLabClient(CrossLabClientOptions.FromEnvironment());
        Guid? run = Guid.TryParse(Environment.GetEnvironmentVariable("CROSSLAB_RUN"), out var id) ? id : null;

        await using var session = await crosslab.Sessions.StartAsync(
            new(browser, "Automated", TestRunId: run, TestName: $"Sign up in {browser}", TimeoutMinutes: 5));
        output.WriteLine($"crosslab-session: {session.Id}"); // Links the result to the session when it is imported.

        DriverOptions options = browser == "firefox" ? new FirefoxOptions() : new ChromeOptions();
        using var driver = new RemoteWebDriver(new Uri(session.WebDriverUrl), options);
        driver.Navigate().GoToUrl("data:text/html;charset=utf-8," + Uri.EscapeDataString(Page)); // Your site's address in a real test.

        driver.FindElement(By.TagName("input")).SendKeys("Ada");
        driver.FindElement(By.TagName("button")).Click();
        Assert.Equal("Hello Ada", driver.FindElement(By.TagName("output")).Text);
    }

    /// <summary>A small page of its own, so that the sample needs no other site.</summary>
    private const string Page = """
        <h1>Sign up</h1>
        <input aria-label="Name">
        <button onclick="document.querySelector('output').textContent = 'Hello ' + document.querySelector('input').value">Join</button>
        <output></output>
        """;
}
