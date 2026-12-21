using System.Net.Http.Json;
using System.Text.Json;
using OpenQA.Selenium;
using OpenQA.Selenium.Appium;
using OpenQA.Selenium.Appium.Android;

// CrossLab Android Appium sample (UiAutomator2 via CrossLab's authenticated /wd/hub gateway).
// Usage:
//   CROSSLAB_URL=http://127.0.0.1:5080
//   CROSSLAB_API_KEY=clk_...   (an API key with sessions:create, sessions:view and sessions:control)
//   CROSSLAB_AVD=crosslab_tv_val
//   CROSSLAB_APK=./samples/android-demo-app/dist/crosslab-demo.apk   (optional)
//   dotnet run --project samples/CrossLab.AppiumSample

var crossLabUrl = (Environment.GetEnvironmentVariable("CROSSLAB_URL") ?? "http://127.0.0.1:5080").TrimEnd('/');
var avdName = Environment.GetEnvironmentVariable("CROSSLAB_AVD")
    ?? throw new InvalidOperationException("Set CROSSLAB_AVD to an available Android AVD on a CrossLab node.");
var apkPath = Environment.GetEnvironmentVariable("CROSSLAB_APK");
var demoPackage = Environment.GetEnvironmentVariable("CROSSLAB_PACKAGE") ?? "com.crosslab.demo";

var apiKey = Environment.GetEnvironmentVariable("CROSSLAB_API_KEY")
    ?? throw new InvalidOperationException("Set CROSSLAB_API_KEY. Create a key on the dashboard's API keys page or with 'crosslab keys create'.");

using var api = new HttpClient { BaseAddress = new Uri(crossLabUrl + "/") };
api.Timeout = TimeSpan.FromMinutes(3);
api.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);

Console.WriteLine($"1. Creating CrossLab Android session for AVD '{avdName}'...");
var createRes = await api.PostAsJsonAsync("api/v1/sessions", new
{
    environmentId = "android",
    mode = "Automated",
    avdName,
    timeoutMinutes = 10,
});
createRes.EnsureSuccessStatusCode();
using var createdDoc = JsonDocument.Parse(await createRes.Content.ReadAsStringAsync());
var sessionId = createdDoc.RootElement.GetProperty("session").GetProperty("id").GetString()!;
var webDriverUrl = createdDoc.RootElement.GetProperty("webDriverUrl").GetString()!;
Console.WriteLine($"   Session ID: {sessionId}");

AndroidDriver? driver = null;
try
{
    Console.WriteLine("2. Waiting for emulator boot and managed UiAutomator2 session...");
    var deadline = DateTimeOffset.UtcNow.AddMinutes(5);
    while (true)
    {
        using var poll = await api.GetAsync($"api/v1/sessions/{sessionId}");
        poll.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await poll.Content.ReadAsStringAsync());
        var state = doc.RootElement.GetProperty("state").GetString();
        if (state is "Ready" or "Running")
        {
            Console.WriteLine($"   Session is {state}.");
            break;
        }

        if (state is "StartupFailed" or "AllocationFailed" or "ExecutionFailed" or "TimedOut" or "Cancelled" or "Completed")
        {
            var reason = doc.RootElement.TryGetProperty("failureReason", out var r) ? r.GetString() : null;
            throw new InvalidOperationException($"Session entered terminal state {state}: {reason}");
        }

        if (DateTimeOffset.UtcNow >= deadline)
        {
            throw new TimeoutException("Timed out waiting for Android session to become Ready.");
        }

        await Task.Delay(TimeSpan.FromSeconds(2));
    }

    if (!string.IsNullOrWhiteSpace(apkPath) && File.Exists(apkPath))
    {
        Console.WriteLine($"3. Uploading and installing APK '{Path.GetFileName(apkPath)}'...");
        using var form = new MultipartFormDataContent();
        await using var apkStream = File.OpenRead(apkPath);
        form.Add(new StreamContent(apkStream), "file", Path.GetFileName(apkPath));
        using var installRes = await api.PostAsync($"api/v1/sessions/{sessionId}/android/apps", form);
        var installBody = await installRes.Content.ReadAsStringAsync();
        installRes.EnsureSuccessStatusCode();
        Console.WriteLine($"   Install result: {installBody}");

        Console.WriteLine($"4. Launching '{demoPackage}'...");
        using var launchRes = await api.PostAsJsonAsync($"api/v1/sessions/{sessionId}/android/apps/launch", new
        {
            packageName = demoPackage,
        });
        Console.WriteLine($"   Launch status: {(int)launchRes.StatusCode} {await launchRes.Content.ReadAsStringAsync()}");
        await Task.Delay(TimeSpan.FromSeconds(2));
    }

    Console.WriteLine("5. Connecting Appium AndroidDriver via CrossLab /wd/hub gateway...");
    var options = new AppiumOptions
    {
        PlatformName = "Android",
        AutomationName = "UiAutomator2",
    };
    driver = new AndroidDriver(new Uri(webDriverUrl), options, TimeSpan.FromMinutes(2));

    var rect = driver.Manage().Window.Size;
    Console.WriteLine($"   Window size: {rect.Width}x{rect.Height}");
    Console.WriteLine($"   Current package: {driver.CurrentPackage}");
    Console.WriteLine($"   Current activity: {driver.CurrentActivity}");

    if (!string.IsNullOrWhiteSpace(apkPath) && File.Exists(apkPath))
    {
        var status = driver.FindElement(MobileBy.AccessibilityId("crosslab_status"));
        Console.WriteLine($"   Initial label: '{status.Text}'");
        var button = driver.FindElement(MobileBy.AccessibilityId("crosslab_tap_button"));
        button.Click();
        await Task.Delay(TimeSpan.FromMilliseconds(500));
        status = driver.FindElement(MobileBy.AccessibilityId("crosslab_status"));
        Console.WriteLine($"   After tap label: '{status.Text}'");
    }

    var shot = driver.GetScreenshot();
    var outPng = Path.Combine(Path.GetTempPath(), $"crosslab-android-{sessionId}.png");
    shot.SaveAsFile(outPng);
    Console.WriteLine($"   Saved screenshot: {outPng} ({new FileInfo(outPng).Length} bytes)");

    Console.WriteLine("6. Capturing Logcat artifact through CrossLab...");
    using var logRes = await api.PostAsync($"api/v1/sessions/{sessionId}/android/logcat", null);
    Console.WriteLine($"   Logcat status: {(int)logRes.StatusCode}");
}
finally
{
    if (driver is not null)
    {
        Console.WriteLine("7. Quitting Appium driver (triggers orderly CrossLab cleanup)...");
        try
        {
            driver.Quit();
        }
        catch (WebDriverException ex)
        {
            Console.WriteLine($"   driver.Quit() warning: {ex.Message}");
        }
    }
    else
    {
        Console.WriteLine("7. Stopping CrossLab session...");
        await api.PostAsync($"api/v1/sessions/{sessionId}/stop", null);
    }
}
