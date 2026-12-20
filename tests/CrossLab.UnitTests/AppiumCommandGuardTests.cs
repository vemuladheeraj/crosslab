using System.Text;
using System.Text.Json;
using CrossLab.NodeAgent.Android;

namespace CrossLab.UnitTests;

public sealed class AppiumCommandGuardTests
{
    [Theory]
    [InlineData("session/app-1")]
    [InlineData("session/app-1/element")]
    [InlineData("session/app-1/execute/sync")]
    [InlineData("session/app-1/window/rect")]
    [InlineData("session/app-1/appium/device/app_state")]
    public void Ordinary_commands_are_forwarded(string path) => Assert.True(AppiumCommandGuard.IsPathAllowed(path.Split('/')));

    [Theory]
    [InlineData("session/app-1/manage")]
    [InlineData("session/app-1/Shutdown")]
    [InlineData("session/app-1/plugin/x")]
    [InlineData("session/app-1/appium/capabilities")]
    [InlineData("session/app-1/Appium/CAPABILITIES")]
    [InlineData("session/app-1/appium/device/install_app")]
    [InlineData("session/app-1/appium/device/Install_App")]
    public void Host_level_commands_are_refused_in_any_case(string path) => Assert.False(AppiumCommandGuard.IsPathAllowed(path.Split('/')));

    [Theory]
    [InlineData("execute/sync", """{"script":"mobile: installApp","args":[{"appPath":"/tmp/a.apk"}]}""")]
    [InlineData("execute/sync", """{"script":"mobile:installApp","args":[]}""")]
    [InlineData("Execute/Sync", """{"script":"mobile: \t\u00a0installApp ","args":[]}""")]
    [InlineData("execute/sync", """{"script":"mobile: \u0069nstallApp","args":[]}""")]
    [InlineData("execute", """{"script":"mobile: installMultipleApks","args":[]}""")]
    [InlineData("execute/sync", """{"script":"mobile: stopMediaProjectionRecording","args":[{"remotePath":"http://127.0.0.1/"}]}""")]
    [InlineData("execute/sync", """{"script":"mobile: stopMediaProjectionRecording","args":{"remotePath":"http://127.0.0.1/"}}""")]
    [InlineData("appium/stop_recording_screen", """{"options":{"remotePath":"http://127.0.0.1/"}}""")]
    [InlineData("appium/stop_recording_screen", """{"remotePath":"http://127.0.0.1/"}""")]
    [InlineData("appium/start_recording_screen", """{"options":{"remotePath":"ftp://example.test/a"}}""")]
    [InlineData("execute/sync", "script=mobile%3A+installApp")]
    [InlineData("execute/sync", "")]
    [InlineData("execute/sync", "[]")]
    public void Commands_that_reach_the_host_are_refused(string command, string body)
    {
        var segments = $"session/app-1/{command}".Split('/');

        Assert.True(AppiumCommandGuard.NeedsBodyCheck(segments));
        Assert.NotNull(AppiumCommandGuard.CheckBody(segments, Encoding.UTF8.GetBytes(body)));
    }

    [Theory]
    [InlineData("execute/sync", """{"script":"mobile: deviceInfo","args":[]}""")]
    [InlineData("execute/sync", """{"script":"mobile: isAppInstalled","args":[{"appId":"a.b"}]}""")]
    [InlineData("execute/sync", """{"script":"mobile: stopMediaProjectionRecording","args":[{}]}""")]
    [InlineData("appium/start_recording_screen", """{"options":{"timeLimit":"10"}}""")]
    [InlineData("appium/stop_recording_screen", """{"options":{"remotePath":""}}""")]
    [InlineData("appium/stop_recording_screen", "{}")]
    public void Commands_that_stay_on_the_emulator_are_allowed(string command, string body) =>
        Assert.Null(AppiumCommandGuard.CheckBody($"session/app-1/{command}".Split('/'), Encoding.UTF8.GetBytes(body)));

    [Fact]
    public void Errors_keep_their_code_but_lose_stack_trace_and_host_paths()
    {
        var sanitized = AppiumCommandGuard.SanitizeError(
            """{"value":{"error":"no such element","message":"Missing at /opt/appium/home/driver.js","stacktrace":"at /opt/appium/x.js:1"}}""");

        var value = JsonDocument.Parse(sanitized).RootElement.GetProperty("value");
        Assert.Equal("no such element", value.GetProperty("error").GetString());
        Assert.Equal(string.Empty, value.GetProperty("stacktrace").GetString());
        Assert.StartsWith("Missing at", value.GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.DoesNotContain("/opt/", sanitized, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("<html>Cannot GET /opt/appium</html>")]
    [InlineData("""{"value":"/opt/appium"}""")]
    [InlineData("[]")]
    public void Errors_in_an_unknown_shape_are_replaced(string body) =>
        Assert.DoesNotContain("/opt/", AppiumCommandGuard.SanitizeError(body), StringComparison.Ordinal);
}
