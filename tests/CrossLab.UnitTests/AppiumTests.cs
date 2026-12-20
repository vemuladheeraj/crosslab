using System.ComponentModel.DataAnnotations;
using CrossLab.NodeAgent.Android;
using CrossLab.NodeAgent.Runtime;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CrossLab.UnitTests;

public sealed class AppiumTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 17, 0, 0, TimeSpan.Zero);

    // ---- Discovery tests ----

    [Fact]
    public async Task Discovery_windows_resolves_cmd_shim_to_node_entrypoint_and_parses_driver()
    {
        var shim = Path.Combine("C:", "Users", "alice", "AppData", "Roaming", "npm", "appium.cmd");
        var entry = Path.Combine("C:", "Users", "alice", "AppData", "Roaming", "npm", "node_modules", "appium", "index.js");
        var node = Path.Combine("C:", "Program Files", "nodejs", "node.exe");
        var npm = Path.Combine("C:", "Program Files", "nodejs", "npm.cmd");

        var env = new FakeAppiumEnv(isWindows: true, files: [shim, entry, node, npm]);
        var runner = new FakeAppiumRunner(cmd => cmd.FileName switch
        {
            "where" when cmd.Arguments is ["node"] => Ok(node),
            "where" when cmd.Arguments is ["npm"] => Ok(npm),
            "where" when cmd.Arguments is ["appium"] => Ok(shim),
            _ when cmd.Arguments is ["--version"] && cmd.FileName == node => Ok("v26.8.2"),
            _ when cmd.Arguments.Count == 2 && cmd.Arguments[0] == entry && cmd.Arguments[1] == "--version" => Ok("4.1.0"),
            _ when cmd.Arguments.Contains("driver") => Ok("""{"uiautomator2":{"version":"10.8.5","appiumVersion":"^4.0.0-beta.8","installed":true}}"""),
            _ => Fail("unexpected"),
        });

        var report = await CreateDiscovery(env, runner).DiscoverAsync(CancellationToken.None);

        Assert.Equal(AndroidCapabilityState.Available, report.NodeJs.State);
        Assert.Equal("26.8.2", report.NodeVersion);
        Assert.Equal(AndroidCapabilityState.Available, report.Npm.State);
        Assert.Equal(AndroidCapabilityState.Available, report.Appium.State);
        Assert.Equal("4.1.0", report.AppiumVersion);
        Assert.Equal(AndroidCapabilityState.Available, report.UiAutomator2.Check.State);
        Assert.Equal("10.8.5", report.UiAutomator2.Version);
        Assert.True(report.UiAutomator2.IsCompatible);
        Assert.True(report.CanStartServer);
        Assert.Equal(node, report.LaunchTarget!.FileName);
        Assert.Equal([entry], report.LaunchTarget.PrefixArguments);

        var tags = report.ToCapabilityTags(serverRunning: true);
        Assert.Contains("android:appium:enabled", tags);
        Assert.Contains("android:appium:server:available", tags);
        Assert.Contains("android:appium:server:running", tags);
        Assert.Contains("android:appium:driver:uiautomator2:available", tags);
        Assert.DoesNotContain(tags, t => t.Contains("alice", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(tags, t => t.Contains("AppData", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Discovery_linux_executes_appium_binary_directly()
    {
        var env = new FakeAppiumEnv(isWindows: false, files: ["/usr/bin/node", "/usr/bin/npm", "/usr/local/bin/appium"]);
        var runner = new FakeAppiumRunner(cmd => cmd.FileName switch
        {
            "which" when cmd.Arguments is ["node"] => Ok("/usr/bin/node"),
            "which" when cmd.Arguments is ["npm"] => Ok("/usr/bin/npm"),
            "which" when cmd.Arguments is ["appium"] => Ok("/usr/local/bin/appium"),
            "/usr/bin/node" => Ok("v22.12.0"),
            "/usr/local/bin/appium" when cmd.Arguments is ["--version"] => Ok("3.2.0"),
            "/usr/local/bin/appium" => Ok("""{"uiautomator2":{"version":"5.0.0","appiumVersion":"^3.0.0","installed":true}}"""),
            _ => Fail("unexpected"),
        });

        var report = await CreateDiscovery(env, runner).DiscoverAsync(CancellationToken.None);

        Assert.True(report.CanStartServer);
        Assert.Equal("/usr/local/bin/appium", report.LaunchTarget!.FileName);
        Assert.Empty(report.LaunchTarget.PrefixArguments);
        Assert.Equal("3.2.0", report.AppiumVersion);
        Assert.Equal("5.0.0", report.UiAutomator2.Version);
    }

    [Fact]
    public async Task Discovery_missing_node_reports_unavailable_without_assuming_appium()
    {
        var env = new FakeAppiumEnv(isWindows: false, files: []);
        var runner = new FakeAppiumRunner(_ => Fail("not found"));

        var report = await CreateDiscovery(env, runner).DiscoverAsync(CancellationToken.None);

        Assert.Equal(AndroidCapabilityState.Unavailable, report.NodeJs.State);
        Assert.Equal(AndroidCapabilityState.Unavailable, report.Npm.State);
        Assert.Equal(AndroidCapabilityState.Unavailable, report.Appium.State);
        Assert.Equal(AndroidCapabilityState.Unavailable, report.UiAutomator2.Check.State);
        Assert.False(report.CanStartServer);
    }

    [Fact]
    public async Task Discovery_missing_npm_still_reports_node_and_missing_appium()
    {
        var env = new FakeAppiumEnv(isWindows: false, files: ["/usr/bin/node"]);
        var runner = new FakeAppiumRunner(cmd => cmd.FileName switch
        {
            "which" when cmd.Arguments is ["node"] => Ok("/usr/bin/node"),
            "/usr/bin/node" => Ok("v22.0.0"),
            _ => Fail("not found"),
        });

        var report = await CreateDiscovery(env, runner).DiscoverAsync(CancellationToken.None);

        Assert.Equal(AndroidCapabilityState.Available, report.NodeJs.State);
        Assert.Equal(AndroidCapabilityState.Unavailable, report.Npm.State);
        Assert.Equal(AndroidCapabilityState.Unavailable, report.Appium.State);
        Assert.False(report.CanStartServer);
    }

    [Fact]
    public async Task Discovery_invalid_configured_executable_does_not_fall_back()
    {
        var env = new FakeAppiumEnv(isWindows: false, files: ["/usr/bin/node", "/usr/local/bin/appium"]);
        var runner = new FakeAppiumRunner(cmd => cmd.FileName switch
        {
            "which" when cmd.Arguments is ["node"] => Ok("/usr/bin/node"),
            "/usr/bin/node" => Ok("v22.0.0"),
            _ => Ok("/usr/local/bin/appium"),
        });

        var options = EnabledOptions();
        options.Appium.AppiumExecutablePath = "/missing/custom/appium";
        var report = await CreateDiscovery(env, runner, options).DiscoverAsync(CancellationToken.None);

        Assert.Equal(AndroidCapabilityState.Unavailable, report.Appium.State);
        Assert.Contains("AppiumExecutablePath", report.Appium.Summary, StringComparison.Ordinal);
        Assert.Null(report.LaunchTarget);
    }

    [Fact]
    public async Task Discovery_missing_uiautomator2_driver_reports_unavailable()
    {
        var env = new FakeAppiumEnv(isWindows: false, files: ["/usr/bin/node", "/usr/bin/npm", "/usr/local/bin/appium"]);
        var runner = new FakeAppiumRunner(cmd => cmd.FileName switch
        {
            "which" when cmd.Arguments is ["node"] => Ok("/usr/bin/node"),
            "which" when cmd.Arguments is ["npm"] => Ok("/usr/bin/npm"),
            "which" when cmd.Arguments is ["appium"] => Ok("/usr/local/bin/appium"),
            "/usr/bin/node" => Ok("v22.0.0"),
            "/usr/local/bin/appium" when cmd.Arguments is ["--version"] => Ok("4.1.0"),
            "/usr/local/bin/appium" => Ok("{}"),
            _ => Fail("unexpected"),
        });

        var report = await CreateDiscovery(env, runner).DiscoverAsync(CancellationToken.None);

        Assert.True(report.IsServerAvailable);
        Assert.False(report.IsDriverReady);
        Assert.False(report.CanStartServer);
        Assert.Equal(AndroidCapabilityState.Unavailable, report.UiAutomator2.Check.State);
        Assert.Contains("uiautomator2", report.UiAutomator2.Check.Summary, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Discovery_incompatible_uiautomator2_driver_reports_unsupported()
    {
        var env = new FakeAppiumEnv(isWindows: false, files: ["/usr/bin/node", "/usr/bin/npm", "/usr/local/bin/appium"]);
        var runner = new FakeAppiumRunner(cmd => cmd.FileName switch
        {
            "which" when cmd.Arguments is ["node"] => Ok("/usr/bin/node"),
            "which" when cmd.Arguments is ["npm"] => Ok("/usr/bin/npm"),
            "which" when cmd.Arguments is ["appium"] => Ok("/usr/local/bin/appium"),
            "/usr/bin/node" => Ok("v22.0.0"),
            "/usr/local/bin/appium" when cmd.Arguments is ["--version"] => Ok("4.1.0"),
            "/usr/local/bin/appium" => Ok("""{"uiautomator2":{"version":"3.0.0","appiumVersion":"^2.0.0","installed":true}}"""),
            _ => Fail("unexpected"),
        });

        var report = await CreateDiscovery(env, runner).DiscoverAsync(CancellationToken.None);

        Assert.Equal(AndroidCapabilityState.Unsupported, report.UiAutomator2.Check.State);
        Assert.False(report.UiAutomator2.IsCompatible);
        Assert.False(report.CanStartServer);
    }

    [Fact]
    public void Version_matcher_handles_prerelease_and_or_ranges()
    {
        Assert.True(AppiumVersionMatcher.IsCompatible("4.1.0", "^4.0.0-beta.8"));
        Assert.True(AppiumVersionMatcher.IsCompatible("3.1.2", "^2.0.0 || ^3.0.0"));
        Assert.False(AppiumVersionMatcher.IsCompatible("4.1.0", "^2.0.0 || ^3.0.0"));
        Assert.False(AppiumVersionMatcher.IsCompatible("2.5.0", ">=3.0.0"));
        Assert.Null(AppiumVersionMatcher.IsCompatible("custom", "^4.0.0"));
    }

    // ---- Configuration validation tests ----

    [Theory]
    [InlineData("0.0.0.0", 4723, null, true)]
    [InlineData("192.168.1.10", 4723, null, true)]
    [InlineData("127.0.0.1", 80, null, true)]
    [InlineData("127.0.0.1", 4723, "relative/appium", true)]
    [InlineData("127.0.0.1", 4723, null, false)]
    public void Invalid_configuration_is_rejected(string host, int port, string? execPath, bool androidEnabled)
    {
        var opts = new AndroidOptions
        {
            Enabled = androidEnabled,
            Appium = new AppiumOptions
            {
                Enabled = true,
                AppiumHost = host,
                AppiumPort = port,
                AppiumExecutablePath = execPath,
            },
        };

        var results = new List<ValidationResult>();
        var valid = Validator.TryValidateObject(opts, new ValidationContext(opts), results, validateAllProperties: true);

        Assert.False(valid);
        Assert.NotEmpty(results);
    }

    [Fact]
    public void Valid_loopback_configuration_is_accepted()
    {
        var opts = EnabledOptions();
        var results = new List<ValidationResult>();
        Assert.True(Validator.TryValidateObject(opts, new ValidationContext(opts), results, validateAllProperties: true));
    }

    // ---- Server lifecycle tests ----

    [Fact]
    public async Task Server_starts_checks_readiness_handles_duplicate_start_and_stops_gracefully()
    {
        var harness = new AppiumHarness();
        await using (harness)
        {
            harness.Probe.Ready = true;
            var first = await harness.Service.StartAsync(ReadyReport(), CancellationToken.None);
            Assert.True(first.Succeeded);
            Assert.Equal(AppiumServerState.Ready, first.Instance!.State);
            Assert.NotNull(harness.Store.Record);

            // Verifies safe loopback args and no insecure flags.
            var args = harness.Launcher.LastArguments!;
            Assert.Contains("--address", args);
            Assert.Contains("127.0.0.1", args);
            Assert.Contains("--port", args);
            Assert.Contains("4723", args);
            Assert.DoesNotContain("--allow-insecure", args);
            Assert.DoesNotContain("--relaxed-security", args);

            // Duplicate start is idempotent.
            var second = await harness.Service.StartAsync(ReadyReport(), CancellationToken.None);
            Assert.True(second.Succeeded);
            Assert.Single(harness.Launcher.Started);
            Assert.Equal(first.Instance.InstanceId, second.Instance!.InstanceId);

            // Graceful stop & duplicate stop are idempotent.
            var stop1 = await harness.Service.StopAsync(CancellationToken.None);
            var stop2 = await harness.Service.StopAsync(CancellationToken.None);
            Assert.True(stop1.Stopped);
            Assert.True(stop2.Stopped);
            Assert.True(harness.Launcher.Started[0].Terminated);
            Assert.Null(harness.Store.Record);
        }
    }

    [Fact]
    public async Task Server_startup_timeout_stops_process_and_clears_store()
    {
        var harness = new AppiumHarness(startupTimeoutSeconds: 5);
        await using (harness)
        {
            harness.Probe.Ready = false;
            var task = harness.Service.StartAsync(ReadyReport(), CancellationToken.None);
            await Task.Delay(50);
            harness.Clock.Advance(TimeSpan.FromSeconds(6));
            var result = await task;

            Assert.False(result.Succeeded);
            Assert.Equal(AppiumServerState.TimedOut, result.Instance!.State);
            Assert.Equal(AppiumErrorCode.StartupTimedOut, result.Diagnostics[0].Code);
            Assert.True(harness.Launcher.Started[0].Terminated);
            Assert.Null(harness.Store.Record);
        }
    }

    [Fact]
    public async Task Server_cancellation_during_startup_terminates_process()
    {
        var harness = new AppiumHarness();
        await using (harness)
        {
            harness.Probe.Ready = false;
            using var cts = new CancellationTokenSource();
            var task = harness.Service.StartAsync(ReadyReport(), cts.Token);
            await Task.Delay(50);
            await cts.CancelAsync();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
            Assert.True(harness.Launcher.Started[0].Terminated);
            Assert.Null(harness.Store.Record);
        }
    }

    [Fact]
    public async Task Server_crash_after_ready_transitions_to_failed()
    {
        var harness = new AppiumHarness();
        await using (harness)
        {
            harness.Probe.Ready = true;
            var started = await harness.Service.StartAsync(ReadyReport(), CancellationToken.None);
            Assert.True(started.Succeeded);

            harness.Launcher.Started[0].Exit(137);

            Assert.Equal(AppiumServerState.Failed, harness.Service.Current!.State);
            Assert.Equal(137, harness.Service.Current.ExitCode);
            Assert.Null(harness.Store.Record);
        }
    }

    [Fact]
    public async Task Server_refuses_to_start_when_port_is_occupied_by_external_process()
    {
        var harness = new AppiumHarness();
        await using (harness)
        {
            harness.Env.ListeningPorts.Add(4723);
            var result = await harness.Service.StartAsync(ReadyReport(), CancellationToken.None);

            Assert.False(result.Succeeded);
            Assert.Equal(AppiumErrorCode.PortInUse, result.Diagnostics[0].Code);
            Assert.Empty(harness.Launcher.Started);
        }
    }

    [Theory]
    [InlineData("node", 120)]
    [InlineData("notepad", 0)]
    [InlineData("node", null)]
    public async Task Recovery_never_kills_external_appium_process_without_matching_identity(string name, int? offsetSeconds)
    {
        var record = new AppiumProcessRecord(Guid.NewGuid(), 4242, Now, "127.0.0.1", 4723, Now);
        DateTimeOffset? actualStart = offsetSeconds is { } s ? Now.AddSeconds(s) : null;
        var external = new FakeHostProc(name, actualStart);
        var harness = new AppiumHarness(initialRecord: record, table: new FakeProcTable(4242, external));
        await using (harness)
        {
            var result = await harness.Service.RecoverOrphanAsync(CancellationToken.None);

            Assert.NotNull(result);
            Assert.Equal(AppiumRecoveryOutcome.OwnershipUnverified, result.Outcome);
            Assert.False(external.Killed);
            Assert.Null(harness.Store.Record);
        }
    }

    [Fact]
    public async Task Multiple_node_agent_instances_manage_independent_ports_and_stores()
    {
        var a = new AppiumHarness(port: 4723);
        var b = new AppiumHarness(port: 4725);
        await using (a)
        await using (b)
        {
            a.Probe.Ready = true;
            b.Probe.Ready = true;
            Assert.True((await a.Service.StartAsync(ReadyReport(), CancellationToken.None)).Succeeded);
            Assert.True((await b.Service.StartAsync(ReadyReport(), CancellationToken.None)).Succeeded);
            Assert.Equal(4723, a.Service.Current!.Port);
            Assert.Equal(4725, b.Service.Current!.Port);

            await a.Service.StopAsync(CancellationToken.None);
            Assert.Equal(AppiumServerState.Stopped, a.Service.Current.State);
            Assert.Equal(AppiumServerState.Ready, b.Service.Current.State);
        }
    }

    [Fact]
    public async Task Android_emulator_readiness_is_unaffected_when_appium_is_disabled_or_unavailable()
    {
        var ok = new CapabilityCheckResult("ok", AndroidCapabilityState.Available, "ok");
        var missing = new CapabilityCheckResult("appium", AndroidCapabilityState.Unavailable, "missing");
        var discovery = new StaticAndroidDiscovery(new AndroidHostReport(
            Now, new HostResourceSnapshot("Linux", "X64", 8, 16384, null),
            ok, ok, ok, ok, ok, ok, ok, ok, VirtualizationStatus.Usable, "37.3.10.0", [], [], [], "KVM"));
        var appiumDiscovery = new StaticAppiumDiscovery(new AppiumDiscoveryReport(
            Now, Enabled: true, missing, null, missing, missing, null, new AppiumDriverInfo("uiautomator2", missing), null));

        var caps = new AndroidCapabilities(
            discovery, Options.Create(EnabledOptions()), NullLogger<AndroidCapabilities>.Instance, null, appiumDiscovery);
        await caps.RefreshAsync(CancellationToken.None);

        Assert.True(caps.CurrentReport!.IsReadyForAndroidSessions);
        Assert.Contains("android:ready", caps.CurrentTags);
        Assert.Contains("android:appium:enabled", caps.CurrentTags);
        Assert.Contains("android:appium:server:unavailable", caps.CurrentTags);
        Assert.DoesNotContain("android:appium:server:running", caps.CurrentTags);
    }

    // ---- Helpers ----

    private static AndroidOptions EnabledOptions(int port = 4723, int startupTimeoutSeconds = 60) => new()
    {
        Enabled = true,
        Appium = new AppiumOptions
        {
            Enabled = true,
            AppiumHost = "127.0.0.1",
            AppiumPort = port,
            StartupTimeoutSeconds = startupTimeoutSeconds,
            HealthCheckIntervalSeconds = 30,
        },
    };

    private static AppiumDiscoveryReport ReadyReport()
    {
        var ok = new CapabilityCheckResult("ok", AndroidCapabilityState.Available, "ok");
        return new AppiumDiscoveryReport(
            Now, true, ok, "26.8.2", ok, ok, "4.1.0",
            new AppiumDriverInfo("uiautomator2", ok, "10.8.5", "^4.0.0-beta.8", true),
            new AppiumLaunchTarget("/usr/bin/node", ["/opt/appium/index.js"], "path"));
    }

    private static AppiumDiscoveryService CreateDiscovery(
        FakeAppiumEnv env, FakeAppiumRunner runner, AndroidOptions? options = null) =>
        new(env, runner, Options.Create(options ?? EnabledOptions()), new TimerClock(Now));

    private static CommandResult Ok(string output) => new(0, output, string.Empty);

    private static CommandResult Fail(string error) => new(1, string.Empty, error);

    private sealed class AppiumHarness : IAsyncDisposable
    {
        public TimerClock Clock { get; } = new(Now);
        public FakeAppiumEnv Env { get; } = new(isWindows: false, files: []);
        public FakeAppiumLauncher Launcher { get; } = new();
        public FakeStatusProbe Probe { get; } = new();
        public MemoryAppiumStore Store { get; }
        public AppiumServerService Service { get; }

        public AppiumHarness(
            int port = 4723,
            int startupTimeoutSeconds = 60,
            AppiumProcessRecord? initialRecord = null,
            IHostProcessTable? table = null)
        {
            Store = new MemoryAppiumStore { Record = initialRecord };
            Service = new AppiumServerService(
                Env, Launcher, Probe, Store, Options.Create(EnabledOptions(port, startupTimeoutSeconds)),
                Clock, NullLogger<AppiumServerService>.Instance, table);
        }

        public ValueTask DisposeAsync() => Service.DisposeAsync();
    }

    private sealed class FakeAppiumEnv(bool isWindows, IEnumerable<string> files) : IAndroidHostEnvironment
    {
        private readonly HashSet<string> _files = [.. files];
        public HashSet<int> ListeningPorts { get; } = [];
        public bool IsWindows => isWindows;
        public bool IsLinux => !isWindows;
        public bool IsMacOS => false;
        public string OperatingSystem => isWindows ? "Windows" : "Linux";
        public string Architecture => "X64";
        public int CpuCount => 8;
        public long TotalMemoryMb => 16384;
        public long? GetAvailableDiskMb(string? path) => null;
        public string? GetEnvironmentVariable(string name) => null;
        public bool FileExists(string path) => _files.Contains(path);
        public bool DirectoryExists(string path) => false;
        public bool CanOpenReadWrite(string path) => false;
        public IReadOnlyList<string> GetDirectories(string path) => [];
        public IReadOnlyList<string> GetFiles(string path, string searchPattern) => [];
        public Task<bool> ProbeTcpAsync(string host, int port, TimeSpan timeout, CancellationToken cancellationToken) =>
            Task.FromResult(ListeningPorts.Contains(port));
    }

    private sealed class FakeAppiumRunner(Func<(string FileName, IReadOnlyList<string> Arguments), CommandResult> handler) : IProcessRunner
    {
        public Task<CommandResult> RunAsync(
            string fileName,
            IReadOnlyList<string> arguments,
            IReadOnlyDictionary<string, string>? environment,
            TimeSpan timeout,
            CancellationToken cancellationToken) =>
            Task.FromResult(handler((fileName, arguments)));
    }

    private sealed class FakeAppiumLauncher : IEmulatorProcessLauncher
    {
        private int _nextPid = 5000;
        public List<FakeEmulatorProcess> Started { get; } = [];
        public IReadOnlyList<string>? LastArguments { get; private set; }

        public IEmulatorProcess Start(
            string executablePath,
            IReadOnlyList<string> arguments,
            IReadOnlyDictionary<string, string> environment,
            int maxLogLines)
        {
            LastArguments = [.. arguments];
            var proc = new FakeEmulatorProcess(_nextPid++);
            Started.Add(proc);
            return proc;
        }
    }

    private sealed class FakeStatusProbe : IAppiumStatusProbe
    {
        public bool Ready { get; set; }

        public Task<AppiumStatusResult> CheckAsync(string host, int port, TimeSpan timeout, CancellationToken cancellationToken) =>
            Task.FromResult(new AppiumStatusResult(Reachable: true, Ready: Ready, BuildVersion: Ready ? "4.1.0" : null));
    }

    private sealed class MemoryAppiumStore : IAppiumProcessStore
    {
        public AppiumProcessRecord? Record { get; set; }
        public AppiumProcessRecord? Load() => Record;
        public void Save(AppiumProcessRecord? record) => Record = record;
    }

    private sealed class FakeHostProc(string name, DateTimeOffset? startTime) : IHostProcess
    {
        public string Name => name;
        public DateTimeOffset? StartTimeUtc => startTime;
        public bool Killed { get; private set; }
        public Task<bool> KillTreeAsync(TimeSpan gracePeriod)
        {
            Killed = true;
            return Task.FromResult(true);
        }

        public void Dispose()
        {
        }
    }

    private sealed class FakeProcTable(int expectedPid, FakeHostProc proc) : IHostProcessTable
    {
        public IHostProcess? Find(int processId) => processId == expectedPid ? proc : null;
    }

    private sealed class StaticAndroidDiscovery(AndroidHostReport report) : IAndroidHostDiscovery
    {
        public Task<AndroidHostReport> DiscoverAsync(CancellationToken cancellationToken) => Task.FromResult(report);
    }

    private sealed class StaticAppiumDiscovery(AppiumDiscoveryReport report) : IAppiumDiscoveryService
    {
        public Task<AppiumDiscoveryReport> DiscoverAsync(CancellationToken cancellationToken) => Task.FromResult(report);
    }
}
