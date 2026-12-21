using CrossLab.Application.Operations;
using CrossLab.Application.Sessions;
using CrossLab.Contracts.Nodes;
using CrossLab.Contracts.Operations;
using CrossLab.Contracts.Sessions;
using Microsoft.Extensions.Options;

namespace CrossLab.UnitTests;

public sealed class OperationsTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("crosslab-ext-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void Settings_accept_only_known_safe_values()
    {
        Assert.Empty(SessionSettingsRules.Validate(new SessionSettings(
            1600, 900, "de-DE", "America/Argentina/Buenos_Aires", new Dictionary<string, string> { ["SE_SCREEN_DPI"] = "120" })));
        Assert.Contains("screen", SessionSettingsRules.Validate(new SessionSettings(1600)).Keys);
        Assert.Contains("screen", SessionSettingsRules.Validate(new SessionSettings(1, 1)).Keys);
        Assert.Contains("locale", SessionSettingsRules.Validate(new SessionSettings(Locale: "de; rm -rf /")).Keys);
        Assert.Contains("timeZone", SessionSettingsRules.Validate(new SessionSettings(TimeZone: "../../etc/passwd")).Keys);
        Assert.Contains("variables", SessionSettingsRules.Validate(
            new SessionSettings(Variables: new Dictionary<string, string> { ["SE_VNC_NO_PASSWORD"] = "1" })).Keys);
        Assert.Contains("variables", SessionSettingsRules.Validate(
            new SessionSettings(Variables: new Dictionary<string, string> { ["SE_SCREEN_DPI"] = "96\n" })).Keys);
    }

    [Fact]
    public void Template_values_apply_unless_the_request_gives_its_own()
    {
        var template = new SaveTemplateRequest(
            "chrome", TimeoutMinutes: 20, MemoryMb: 3072, CaptureNetwork: true, Settings: new SessionSettings(1600, 900, "de-DE"));
        var merged = SessionRequestRules.Apply(template, new CreateSessionRequest(MemoryMb: 4096, Settings: new SessionSettings(Locale: "fr-FR")));
        Assert.Equal(("chrome", "Automated", 20, 4096, true), (merged.EnvironmentId, merged.Mode, merged.TimeoutMinutes, merged.MemoryMb, merged.CaptureNetwork));
        Assert.Equal((1600, "fr-FR"), (merged.Settings!.ScreenWidth, merged.Settings.Locale));
    }

    [Fact]
    public void Diagnostics_say_what_is_wrong_with_a_node_and_what_to_do()
    {
        var now = DateTimeOffset.UtcNow;
        var healthy = Node(now, "docker", "browser:chrome", SessionSettingsRules.Capability);
        var checks = DiagnosticsService.CheckNode(healthy, now);
        Assert.Equal(DiagnosticStatus.Ok, DiagnosticsService.Worst(checks));
        Assert.Equal(DiagnosticStatus.Off, checks.Single(c => c.Id == "node.android").Status);

        var offline = Assert.Single(DiagnosticsService.CheckNode(healthy with { Status = "Offline", LastHeartbeatAt = now.AddMinutes(-7) }, now));
        Assert.Equal((DiagnosticStatus.Error, "Offline. Last heard from 7 min ago."), (offline.Status, offline.Summary));

        var broken = DiagnosticsService.CheckNode(Node(
            now, "android:sdk:available", "android:adb:available", "android:emulator:missing", "android:appium:enabled", "android:appium:server:missing")
            with
        { DiskFreeMb = 100, Transport = "Http" }, now);
        Assert.Contains("emulator", broken.Single(c => c.Id == "node.android").Summary, StringComparison.Ordinal);
        Assert.Equal(DiagnosticStatus.Warning, broken.Single(c => c.Id == "node.gateway").Status);
        Assert.All(broken.Where(c => c.Status == DiagnosticStatus.Error), c => Assert.False(string.IsNullOrEmpty(c.Action)));
        Assert.Equal(["node.disk", "node.browsers", "node.android", "node.appium"], broken.Where(c => c.Status == DiagnosticStatus.Error).Select(c => c.Id));
    }

    [Theory]
    [InlineData("cannot connect to http://user:pw@10.0.0.5:5555/wd", "cannot connect to <address>")]
    [InlineData("dial 192.168.1.4:22 refused", "dial <address> refused")]
    [InlineData(@"open C:\Users\ada\sdk\adb.exe", @"open C:\Users\<user>\sdk\adb.exe")]
    [InlineData("password=hunter2 failed", "password=<secret> failed")]
    [InlineData("key clk_abcdef", "key <secret>")]
    [InlineData("container exited with code 1", "container exited with code 1")]
    public void Support_bundles_redact_addresses_names_and_credentials(string text, string expected) =>
        Assert.Equal(expected, SupportBundleService.Redact(text));

    [Fact]
    public void Extensions_are_checked_and_a_bad_one_does_not_affect_others()
    {
        Write("good", """
            {"manifestVersion":1,"id":"acme.nightly","version":"1.0.0","minCrossLab":"0.2.0",
             "environments":{"chrome-old":{"displayName":"Chrome 120","browser":"chrome","version":"120","image":"selenium/standalone-chrome:120.0"}},
             "templates":{"old-german":{"environmentId":"chrome-old","settings":{"locale":"de-DE"}}}}
            """);
        Write("future", """{"manifestVersion":1,"id":"acme.future","version":"1.0.0","minCrossLab":"99.0.0"}""");
        Write("latest", """
            {"manifestVersion":1,"id":"acme.latest","version":"1.0.0","minCrossLab":"0.2.0",
             "environments":{"x":{"displayName":"X","browser":"chrome","version":"1","image":"selenium/standalone-chrome:latest"}}}
            """);
        Write("code", """{"manifestVersion":1,"id":"acme.code","version":"1.0.0","minCrossLab":"0.2.0","script":"rm -rf /"}""");
        Write("hook", """
            {"manifestVersion":1,"id":"acme.hook","version":"1.0.0","minCrossLab":"0.2.0",
             "webhooks":[{"name":"n","url":"http://a.example","events":["session.ended","nonsense"]}]}
            """);
        var catalogue = new ExtensionCatalogue(Options.Create(new ExtensionOptions { Directory = _folder }));
        var sessions = new SessionOptions();
        catalogue.ApplyTo(sessions);

        var list = catalogue.List().ToDictionary(e => e.Id);
        Assert.Equal("Active", list["acme.nightly"].Status);
        Assert.Equal("chrome-old", sessions.Environments.Keys.Single(k => k == "chrome-old"));
        Assert.Equal("extension:acme.nightly", catalogue.Templates["old-german"].Source);
        Assert.All(list.Where(e => e.Key != "acme.nightly"), e => Assert.Equal("Rejected", e.Value.Status));
        Assert.Contains("does not support", list["acme.future"].Problems[0], StringComparison.Ordinal);
        Assert.Contains("fixed tag", list["acme.latest"].Problems[0], StringComparison.Ordinal);
        Assert.Equal(3, list["acme.hook"].Problems.Count);
        Assert.Contains("code", list.Keys); // Unknown members are refused, so the manifest has no usable id.
        Assert.Empty(catalogue.Webhooks);
    }

    private void Write(string name, string json) => File.WriteAllText(Path.Combine(_folder, name + ".json"), json);

    private static NodeDto Node(DateTimeOffset now, params string[] capabilities) => new(
        Guid.NewGuid(), "n1", "Online", "Linux", "X64", CrossLab.Application.ProductVersion.Text, 8, 16_000, capabilities, now, now)
    {
        DiskFreeMb = 50_000,
        Transport = "PinnedTls",
    };
}
