using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using CrossLab.Contracts.Sessions;
using CrossLab.NodeAgent.Android;
using CrossLab.NodeAgent.Runtime;
using CrossLab.NodeAgent.Sessions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CrossLab.UnitTests;

public sealed partial class AppiumSessionTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 18, 0, 0, TimeSpan.Zero);

    // ---- Capability validation & construction ----

    [Fact]
    public void Capability_builder_sets_managed_w3c_capabilities_and_platform_version()
    {
        var json = AppiumSessionService.BuildCapabilitiesJson("crosslab_pixel", "emulator-5554", 8201, 36, 300);
        using var doc = JsonDocument.Parse(json);
        var always = doc.RootElement.GetProperty("capabilities").GetProperty("alwaysMatch");

        Assert.Equal("Android", always.GetProperty("platformName").GetString());
        Assert.Equal("UiAutomator2", always.GetProperty("appium:automationName").GetString());
        Assert.Equal("emulator-5554", always.GetProperty("appium:udid").GetString());
        Assert.Equal("crosslab_pixel", always.GetProperty("appium:deviceName").GetString());
        Assert.Equal(8201, always.GetProperty("appium:systemPort").GetInt32());
        Assert.Equal("16", always.GetProperty("appium:platformVersion").GetString());
        Assert.Equal(300, always.GetProperty("appium:newCommandTimeout").GetInt32());
        Assert.True(always.GetProperty("appium:noReset").GetBoolean());
        Assert.False(always.GetProperty("appium:fullReset").GetBoolean());
    }

    [Theory]
    [InlineData("""{"capabilities":{"alwaysMatch":{"appium:udid":"emulator-9999"}}}""")]
    [InlineData("""{"capabilities":{"alwaysMatch":{"appium:systemPort":8250}}}""")]
    [InlineData("""{"capabilities":{"alwaysMatch":{"appium:automationName":"Espresso"}}}""")]
    [InlineData("""{"capabilities":{"alwaysMatch":{"appium:deviceName":"other_avd"}}}""")]
    [InlineData("""{"capabilities":{"alwaysMatch":{"platformName":"iOS"}}}""")]
    [InlineData("""{"capabilities":{"alwaysMatch":{"appium:app":"/tmp/evil.apk"}}}""")]
    [InlineData("""{"capabilities":{"alwaysMatch":{"appium:avd":"other"}}}""")]
    [InlineData("""{"capabilities":{"alwaysMatch":{"appium:allowInsecure":"adb_shell"}}}""")]
    [InlineData("""{"capabilities":{"alwaysMatch":{"appium:noReset":true,"appium:fullReset":true}}}""")]
    [InlineData("""{"capabilities":{"alwaysMatch":{"appium:newCommandTimeout":5}}}""")]
    [InlineData("""{"capabilities":{"alwaysMatch":{"appium:unknownCustom":true}}}""")]
    [InlineData("""{"capabilities":{"firstMatch":[{"appium:udid":"emulator-9999"}]}}""")]
    public void Client_capability_overrides_and_unsupported_keys_are_rejected(string json)
    {
        var error = AppiumCapabilityValidator.ValidateClientNewSession(json, "emulator-5554", "crosslab_pixel", out var invalidJson);
        Assert.False(invalidJson);
        Assert.NotNull(error);
    }

    [Fact]
    public void Client_echoing_exact_managed_identity_and_allowed_caps_is_accepted()
    {
        const string json = """
            {"capabilities":{"alwaysMatch":{
              "platformName":"Android",
              "appium:automationName":"UiAutomator2",
              "appium:udid":"emulator-5554",
              "appium:deviceName":"crosslab_pixel",
              "appium:platformVersion":"16",
              "appium:newCommandTimeout":120,
              "appium:noReset":true
            }}}
            """;

        var error = AppiumCapabilityValidator.ValidateClientNewSession(json, "emulator-5554", "crosslab_pixel", out var invalidJson);
        Assert.False(invalidJson);
        Assert.Null(error);
    }

    [Fact]
    public void Options_reject_invalid_system_port_range_and_overlap_with_appium_port()
    {
        var inverted = new AppiumOptions { SystemPortRangeStart = 8300, SystemPortRangeEnd = 8200 };
        Assert.False(Validator.TryValidateObject(inverted, new ValidationContext(inverted), [], true));

        var overlap = new AppiumOptions { AppiumPort = 8205, SystemPortRangeStart = 8200, SystemPortRangeEnd = 8210 };
        Assert.False(Validator.TryValidateObject(overlap, new ValidationContext(overlap), [], true));
    }

    // ---- System port allocator ----

    [Fact]
    public async Task Port_allocator_skips_listening_ports_allocates_uniquely_and_releases()
    {
        var env = new FakePortEnv { ListeningPorts = { 8200 } };
        var store = new MemoryPortStore();
        var allocator = new UiAutomator2SystemPortAllocator(env, store, Options.Create(Opts(8200, 8202)), new TimerClock(Now));

        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var c = Guid.NewGuid();

        Assert.Equal(8201, await allocator.TryAllocateAsync(a, default));
        Assert.Equal(8201, await allocator.TryAllocateAsync(a, default)); // idempotent
        Assert.Equal(8202, await allocator.TryAllocateAsync(b, default));
        Assert.Null(await allocator.TryAllocateAsync(c, default)); // exhausted
        Assert.Equal(2, store.Records.Count);

        await allocator.ReleaseAsync(a);
        await allocator.ReleaseAsync(a); // idempotent
        Assert.Equal(8201, await allocator.TryAllocateAsync(c, default));
    }

    [Fact]
    public async Task Port_allocator_concurrent_requests_never_collide()
    {
        var env = new FakePortEnv();
        var store = new MemoryPortStore();
        var allocator = new UiAutomator2SystemPortAllocator(env, store, Options.Create(Opts(8200, 8229)), new TimerClock(Now));

        var allocated = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ =>
            Task.Run(() => allocator.TryAllocateAsync(Guid.NewGuid(), default))));

        var ports = allocated.OfType<int>().ToList();
        Assert.Equal(20, ports.Count);
        Assert.Equal(20, ports.Distinct().Count());
    }

    // ---- Appium session lifecycle ----

    [Fact]
    public async Task Create_duplicate_delete_and_repeated_delete_work_cleanly()
    {
        var h = new SessionHarness();
        var id = Guid.NewGuid();
        var emu = Guid.NewGuid();

        var first = await h.Service.CreateAsync(id, emu, "crosslab_a", "emulator-5554", 36, "secret", default);
        Assert.True(first.Succeeded);
        Assert.Equal("app-1", first.Session!.AppiumSessionId);
        Assert.Equal(8200, first.Session.SystemPort);
        Assert.NotNull(h.Service.FindLive(id));

        // Duplicate create returns the existing session without calling Appium again.
        var dup = await h.Service.CreateAsync(id, emu, "crosslab_a", "emulator-5554", 36, "secret", default);
        Assert.True(dup.Succeeded);
        Assert.Equal(1, h.Client.CreateCalls);

        // Delete blocks commands, calls DELETE, releases port.
        await h.Service.DeleteAsync(id, default);
        Assert.Null(h.Service.FindLive(id));
        Assert.Equal(1, h.Client.DeleteCalls);
        Assert.Equal(0, h.Allocator.HeldCount);

        // Repeated delete is safe and does not call Appium again.
        await h.Service.DeleteAsync(id, default);
        Assert.Equal(1, h.Client.DeleteCalls);
    }

    [Fact]
    public async Task Failed_or_malformed_create_releases_system_port()
    {
        var h = new SessionHarness();
        h.Client.CreateResponse = new AppiumHttpResponse(true, 500, """{"value":{"error":"unknown error","message":"boom"}}""");
        var failed = await h.Service.CreateAsync(Guid.NewGuid(), Guid.NewGuid(), "crosslab_a", "emulator-5554", 36, "secret", default);
        Assert.False(failed.Succeeded);
        Assert.Equal(0, h.Allocator.HeldCount);

        h.Client.CreateResponse = new AppiumHttpResponse(true, 200, """{"value":{"sessionId":"../bad"}}""");
        var malformed = await h.Service.CreateAsync(Guid.NewGuid(), Guid.NewGuid(), "crosslab_a", "emulator-5554", 36, "secret", default);
        Assert.False(malformed.Succeeded);
        Assert.Equal(0, h.Allocator.HeldCount);
    }

    [Fact]
    public async Task Unavailable_appium_server_refuses_session_creation_without_allocating_port()
    {
        var h = new SessionHarness();
        h.Server.IsRunning = false;

        var result = await h.Service.CreateAsync(Guid.NewGuid(), Guid.NewGuid(), "crosslab_a", "emulator-5554", 36, "secret", default);

        Assert.False(result.Succeeded);
        Assert.Equal(AppiumErrorCode.StatusUnreachable, result.Error!.Code);
        Assert.Equal(0, h.Allocator.HeldCount);
    }

    [Fact]
    public async Task Unreachable_appium_during_delete_still_releases_system_port()
    {
        var h = new SessionHarness();
        var id = Guid.NewGuid();
        Assert.True((await h.Service.CreateAsync(id, Guid.NewGuid(), "crosslab_a", "emulator-5554", 36, "secret", default)).Succeeded);

        h.Client.DeleteResponse = new AppiumHttpResponse(false, 0, string.Empty, "connection refused");
        await h.Service.DeleteAsync(id, default);

        Assert.Equal(0, h.Allocator.HeldCount);
        Assert.Null(h.Service.FindLive(id));
    }

    // ---- Supervisor integration & strict cleanup order ----

    [Fact]
    public async Task Supervisor_creates_appium_session_before_ready_and_deletes_before_stopping_emulator()
    {
        var events = new List<string>();
        var opts = Opts(8200, 8210);
        await using var emu = new EmulatorReadinessHarness(settings: opts);
        emu.Processes.StateChanged += (_, e) =>
        {
            if (e.Instance.State == EmulatorProcessState.Running)
            {
                emu.Adb.Devices[EmulatorReadinessHarness.SerialOf(e.Instance)] = FakeDevice.Booted(e.Instance.AvdName);
            }

            if (e.Instance.State == EmulatorProcessState.Stopping)
            {
                events.Add("emulator-stop");
            }
        };

        var discovery = new FakeAndroidDiscovery();
        var caps = new AndroidCapabilities(discovery, Options.Create(opts), NullLogger<AndroidCapabilities>.Instance, emu.Avds);
        await caps.RefreshAsync(default);
        var reservations = new AndroidResourceReservations(emu.Environment);
        var appiumServer = new FakeAppiumServer { IsRunning = true };
        var appiumSessions = new TrackingAppiumSessionService(events);
        var supervisor = new AndroidSessionSupervisor(
            emu.Processes, emu.Readiness, emu.Avds, caps, reservations, Options.Create(opts), emu.Clock,
            NullLogger<AndroidSessionSupervisor>.Instance, appiumSessions, appiumServer);

        var session = new SessionAssignment(
            Guid.NewGuid(), SessionActions.Run, false, "android", string.Empty, "Automated", 2, 2048,
            Now.AddMinutes(30), "runtime-secret", "Android", AvdName: "crosslab_a");

        await supervisor.ReconcileAsync([session], default);
        SessionReport? ready = null;
        for (var i = 0; i < 500; i++)
        {
            var batch = supervisor.TakeReports(20);
            ready = batch.LastOrDefault(r => r.Phase == SessionPhases.Ready);
            if (ready is not null)
            {
                break;
            }

            await Task.Delay(5);
            emu.Clock.Advance(TimeSpan.FromSeconds(1));
        }

        Assert.NotNull(ready);
        Assert.Equal("app-session-1", ready.Android!.AppiumSessionId);
        Assert.Equal("Ready", ready.Android.AppiumState);
        Assert.Equal(8200, ready.SystemPort);

        await supervisor.ReconcileAsync([session with { Action = SessionActions.Remove }], default);
        for (var i = 0; i < 500; i++)
        {
            var batch = supervisor.TakeReports(20);
            if (batch.Any(r => r.Phase == SessionPhases.Removed))
            {
                break;
            }

            await Task.Delay(5);
        }

        Assert.Equal(["appium-create", "appium-delete", "emulator-stop"], events);
        Assert.Empty(reservations.Held);
    }

    [Fact]
    public async Task Supervisor_fails_session_when_appium_server_crashes_after_ready()
    {
        var opts = Opts(8200, 8210);
        await using var emu = new EmulatorReadinessHarness(settings: opts);
        emu.Processes.StateChanged += (_, e) =>
        {
            if (e.Instance.State == EmulatorProcessState.Running)
            {
                emu.Adb.Devices[EmulatorReadinessHarness.SerialOf(e.Instance)] = FakeDevice.Booted(e.Instance.AvdName);
            }
        };

        var caps = new AndroidCapabilities(new FakeAndroidDiscovery(), Options.Create(opts), NullLogger<AndroidCapabilities>.Instance, emu.Avds);
        await caps.RefreshAsync(default);
        var reservations = new AndroidResourceReservations(emu.Environment);
        var appiumServer = new FakeAppiumServer { IsRunning = true };
        var appiumSessions = new TrackingAppiumSessionService([]);
        var supervisor = new AndroidSessionSupervisor(
            emu.Processes, emu.Readiness, emu.Avds, caps, reservations, Options.Create(opts), emu.Clock,
            NullLogger<AndroidSessionSupervisor>.Instance, appiumSessions, appiumServer);

        var session = new SessionAssignment(
            Guid.NewGuid(), SessionActions.Run, false, "android", string.Empty, "Automated", 2, 2048,
            Now.AddMinutes(30), "runtime-secret", "Android", AvdName: "crosslab_a");

        await supervisor.ReconcileAsync([session], default);
        for (var i = 0; i < 500; i++)
        {
            if (supervisor.TakeReports(20).Any(r => r.Phase == SessionPhases.Ready))
            {
                break;
            }

            await Task.Delay(5);
            emu.Clock.Advance(TimeSpan.FromSeconds(1));
        }

        appiumServer.SetState(AppiumServerState.Failed);

        SessionReport? failed = null;
        for (var i = 0; i < 500; i++)
        {
            failed = supervisor.TakeReports(20).LastOrDefault(r => r.Phase == SessionPhases.Failed);
            if (failed is not null)
            {
                break;
            }

            await Task.Delay(5);
            emu.Clock.Advance(TimeSpan.FromSeconds(1));
        }

        Assert.NotNull(failed);
        Assert.Contains("Appium server stopped", failed.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(reservations.Held);
    }

    // ---- Helpers ----

    private static AndroidOptions Opts(int start, int end) => new()
    {
        Enabled = true,
        EmulatorStartupStabilityMs = 0,
        Appium = new AppiumOptions
        {
            Enabled = true,
            AppiumHost = "127.0.0.1",
            AppiumPort = 4723,
            SystemPortRangeStart = start,
            SystemPortRangeEnd = end,
            SessionTimeoutSeconds = 300,
        },
    };

    private sealed class SessionHarness
    {
        public FakeAppiumServer Server { get; } = new() { IsRunning = true };
        public FakeSessionClient Client { get; } = new();
        public UiAutomator2SystemPortAllocator Allocator { get; } = new(
            new FakePortEnv(), new MemoryPortStore(), Options.Create(Opts(8200, 8210)), new TimerClock(Now));
        public AppiumSessionService Service { get; }

        public SessionHarness() => Service = new AppiumSessionService(
            Server, Client, Allocator, Options.Create(Opts(8200, 8210)), NullLogger<AppiumSessionService>.Instance);
    }

    private sealed class FakePortEnv : IAndroidHostEnvironment
    {
        public HashSet<int> ListeningPorts { get; } = [];
        public bool IsWindows => false;
        public bool IsLinux => true;
        public bool IsMacOS => false;
        public string OperatingSystem => "Linux";
        public string Architecture => "X64";
        public int CpuCount => 8;
        public long TotalMemoryMb => 16384;
        public long? GetAvailableDiskMb(string? path) => null;
        public string? GetEnvironmentVariable(string name) => null;
        public bool FileExists(string path) => false;
        public bool DirectoryExists(string path) => false;
        public bool CanOpenReadWrite(string path) => false;
        public IReadOnlyList<string> GetDirectories(string path) => [];
        public IReadOnlyList<string> GetFiles(string path, string searchPattern) => [];
        public Task<bool> ProbeTcpAsync(string host, int port, TimeSpan timeout, CancellationToken cancellationToken) =>
            Task.FromResult(ListeningPorts.Contains(port));
    }

    private sealed class MemoryPortStore : IUiAutomator2PortStore
    {
        public IReadOnlyList<UiAutomator2PortReservation> Records { get; private set; } = [];
        public IReadOnlyList<UiAutomator2PortReservation> Load() => Records;
        public void Save(IReadOnlyList<UiAutomator2PortReservation> reservations) => Records = [.. reservations];
    }

    private sealed class FakeAppiumServer : IAppiumServerService
    {
        private AppiumServerState _state = AppiumServerState.Ready;
        public AppiumServerInstance? Current => new(
            Guid.NewGuid(), 100, Now, "127.0.0.1", 4723, _state, true, Now, Now, null, null, [], [], []);
        public bool IsRunning { get; set; }
        public event EventHandler<AppiumServerState>? StateChanged;
        public void SetState(AppiumServerState state)
        {
            _state = state;
            IsRunning = state == AppiumServerState.Ready;
            StateChanged?.Invoke(this, state);
        }

        public Task<AppiumStartResult> StartAsync(AppiumDiscoveryReport? discovery, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
        public Task<AppiumStopResult> StopAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException();
        public Task<AppiumRecoveryResult?> RecoverOrphanAsync(CancellationToken cancellationToken) =>
            Task.FromResult<AppiumRecoveryResult?>(null);
    }

    private sealed class FakeSessionClient : IAppiumSessionClient
    {
        public int CreateCalls { get; private set; }
        public int DeleteCalls { get; private set; }
        public AppiumHttpResponse CreateResponse { get; set; } = new(true, 200, """{"value":{"sessionId":"app-1","capabilities":{}}}""");
        public AppiumHttpResponse DeleteResponse { get; set; } = new(true, 200, """{"value":null}""");

        public Task<AppiumHttpResponse> CreateSessionAsync(string host, int port, string capabilitiesJson, TimeSpan timeout, CancellationToken cancellationToken)
        {
            CreateCalls++;
            return Task.FromResult(CreateResponse);
        }

        public Task<AppiumHttpResponse> DeleteSessionAsync(string host, int port, string appiumSessionId, TimeSpan timeout, CancellationToken cancellationToken)
        {
            DeleteCalls++;
            return Task.FromResult(DeleteResponse);
        }
    }

    private sealed class TrackingAppiumSessionService(List<string> events) : IAppiumSessionService
    {
        private AppiumManagedSession? _live;
        public Uri ServerUri { get; init; } = new("http://127.0.0.1:4723/");
        public AppiumManagedSession? FindLive(Guid crossLabSessionId) =>
            _live is { } s && s.CrossLabSessionId == crossLabSessionId && s.AcceptingCommands ? s : null;
        public void StopAcceptingCommands(Guid crossLabSessionId)
        {
            if (_live is not null)
            {
                _live = _live with { AcceptingCommands = false };
            }
        }

        public Task<AppiumSessionCreateResult> CreateAsync(
            Guid crossLabSessionId, Guid emulatorInstanceId, string avdName, string adbSerial, int? apiLevel, string runtimeSecret, CancellationToken cancellationToken)
        {
            events.Add("appium-create");
            _live = new AppiumManagedSession(
                crossLabSessionId, emulatorInstanceId, avdName, adbSerial, "app-session-1", 8200, runtimeSecret,
                AppiumManagedSessionState.Ready, AcceptingCommands: true);
            return Task.FromResult(new AppiumSessionCreateResult(_live, null));
        }

        public Task DeleteAsync(Guid crossLabSessionId, CancellationToken cancellationToken)
        {
            if (_live is not null)
            {
                events.Add("appium-delete");
                _live = null;
            }

            return Task.CompletedTask;
        }
    }

    private sealed class FakeAndroidDiscovery : IAndroidHostDiscovery
    {
        public Task<AndroidHostReport> DiscoverAsync(CancellationToken cancellationToken)
        {
            var ok = new CapabilityCheckResult("ok", AndroidCapabilityState.Available, "ok");
            return Task.FromResult(new AndroidHostReport(
                Now, new HostResourceSnapshot("Linux", "X64", 8, 16384, null),
                ok, ok, ok, ok, ok, ok, ok, ok, VirtualizationStatus.Usable, "37.3.10.0", [], [], [], "KVM"));
        }
    }
}
