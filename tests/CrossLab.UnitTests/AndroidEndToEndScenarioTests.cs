using CrossLab.Contracts.Sessions;
using CrossLab.NodeAgent.Android;
using CrossLab.NodeAgent.Runtime;
using CrossLab.NodeAgent.Sessions;
using Microsoft.Extensions.Logging.Abstractions;

namespace CrossLab.UnitTests;

/// <summary>
/// Dedicated end-to-end scenario suite covering Phase 4.2.5 Scenarios A–E and reliability cases across
/// discovery, AVD inventory, process startup, readiness checks, health monitoring, reservations, and cleanup.
/// Only OS processes, files, and ADB CLI responses are faked; all CrossLab Android services are real.
/// </summary>
public sealed class AndroidEndToEndScenarioTests : IAsyncDisposable
{
    private readonly List<EmulatorReadinessHarness> _harnesses = [];
    private readonly List<SessionReport> _reports = [];

    public async ValueTask DisposeAsync()
    {
        foreach (var harness in _harnesses)
        {
            await harness.DisposeAsync();
        }
    }

    // ---- Scenario A: Successful lifecycle ----

    [Fact]
    public async Task ScenarioA_Full_lifecycle_from_discovery_to_cleanup()
    {
        var n = NewNode();
        BootWhenLaunched(n);

        // 1. Discover host capabilities and AVD inventory.
        await n.Capabilities.RefreshAsync(default);
        Assert.True(n.Capabilities.CurrentReport!.IsReadyForAndroidSessions);
        Assert.Contains("android:ready", n.Capabilities.CurrentTags);
        Assert.Contains("android:avd:crosslab_a", n.Capabilities.CurrentTags);
        var profile = Assert.Single(n.H.Avds.Profiles, p => p.Name == "crosslab_a");
        Assert.Equal(AvdProfileState.Ready, profile.State);

        // 2. Create session, launch emulator, wait for Ready, verify associations.
        var session = Assign("crosslab_a");
        await n.Supervisor.ReconcileAsync([session], default);
        var ready = await ReportAsync(n, session, SessionPhases.Ready);

        var instance = Assert.Single(n.H.Processes.List());
        Assert.Equal(instance.InstanceId, ready.Android!.EmulatorInstanceId);
        Assert.Equal("emulator-5554", ready.Android.AdbSerial);
        Assert.Equal("crosslab_a", ready.Android.AvdName);
        Assert.Equal(EmulatorLifecycleState.Ready, n.H.Health(instance).State);
        Assert.Single(n.Reservations.Held);
        Assert.Single(n.H.Store.Records);

        // 3. Stop session and confirm process termination, reservation release, and store cleanup.
        await RemoveAsync(n, session);
        Assert.True(n.H.Launcher.Started[0].Terminated);
        Assert.Equal(EmulatorProcessState.Stopped, n.H.Processes.Find(instance.InstanceId)!.State);
        Assert.Empty(n.Reservations.Held);
        Assert.Empty(n.H.Store.Records);
        Assert.False(n.Supervisor.HasSessions);
    }

    // ---- Scenario B: Startup failures ----

    [Fact]
    public async Task ScenarioB_Missing_sdk_fails_startup_safely()
    {
        var n = NewNode(hasSdk: false);
        var session = Assign();

        await n.Supervisor.ReconcileAsync([session], default);

        var failed = await ReportAsync(n, session, SessionPhases.Failed);
        Assert.Contains("not ready", failed.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(n.H.Launcher.Started);
        Assert.Empty(n.Reservations.Held);
    }

    [Fact]
    public async Task ScenarioB_Missing_emulator_executable_fails_start_and_releases_reservation()
    {
        // Discovery initially reported ready, then emulator binary disappeared before launch.
        var n = NewNode(hasEmulator: false, discoveryHasEmulator: true);
        var session = Assign();

        await n.Supervisor.ReconcileAsync([session], default);

        var failed = await ReportAsync(n, session, SessionPhases.Failed);
        Assert.Contains("did not start", failed.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("not found", failed.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(n.H.Launcher.Started);
        Assert.Empty(n.Reservations.Held);
    }

    [Fact]
    public async Task ScenarioB_Invalid_avd_is_refused_before_launch()
    {
        var n = NewNode();
        n.H.Avds.Profiles.Add(new AvdProfile("crosslab_corrupt", AvdOwnership.CrossLab, AvdProfileState.Invalid));
        var session = Assign("crosslab_corrupt");

        await n.Supervisor.ReconcileAsync([session], default);

        var failed = await ReportAsync(n, session, SessionPhases.Failed);
        Assert.Contains("cannot be started", failed.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(n.H.Launcher.Started);
        Assert.Empty(n.Reservations.Held);
    }

    [Fact]
    public async Task ScenarioB_Emulator_launch_exception_fails_and_releases_reservation()
    {
        var n = NewNode();
        n.H.Launcher.Create = _ => throw new InvalidOperationException("Failed to spawn /home/dev/sdk/emulator/emulator");
        var session = Assign();

        await n.Supervisor.ReconcileAsync([session], default);

        var failed = await ReportAsync(n, session, SessionPhases.Failed);
        Assert.Contains("did not start", failed.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("/home/dev", failed.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(n.Reservations.Held);
    }

    [Fact]
    public async Task ScenarioB_Startup_timeout_stops_process_and_releases_reservation()
    {
        var n = NewNode(
            settings: new AndroidOptions { EmulatorStartupTimeoutSeconds = 5, EmulatorStartupStabilityMs = 10_000 },
            resetStartupStability: false);
        var session = Assign();

        await n.Supervisor.ReconcileAsync([session], default);

        // The real wall-clock startup timeout is 5s. Busy CI machines need far longer to report it.
        var failed = await WaitWallClockReportAsync(n, session, SessionPhases.Failed, TimeSpan.FromSeconds(60));
        Assert.Contains("did not start", failed.Message, StringComparison.OrdinalIgnoreCase);
        Assert.True(n.H.Launcher.Started[0].Terminated);
        Assert.Empty(n.Reservations.Held);
    }

    [Fact]
    public async Task ScenarioB_Adb_unavailable_fails_session_immediately_and_cleans_up()
    {
        // Discovery initially reported ready, then ADB disappeared before readiness checks ran.
        var n = NewNode(hasAdb: false, discoveryHasAdb: true);
        var session = Assign();

        await n.Supervisor.ReconcileAsync([session], default);

        var failed = await ReportAsync(n, session, SessionPhases.Failed);
        Assert.Contains("ADB was not found", failed.Message, StringComparison.OrdinalIgnoreCase);
        Assert.True(n.H.Launcher.Started[0].Terminated);
        Assert.Empty(n.Reservations.Held);
    }

    [Fact]
    public async Task ScenarioB_Device_never_appears_in_adb_times_out_and_cleans_up()
    {
        var n = NewNode();
        var session = Assign();

        await n.Supervisor.ReconcileAsync([session], default);

        var failed = await ReportAsync(n, session, SessionPhases.Failed);
        Assert.Contains("did not become ready", failed.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ADB does not list the emulator", failed.Message, StringComparison.OrdinalIgnoreCase);
        Assert.True(n.H.Launcher.Started[0].Terminated);
        Assert.Empty(n.Reservations.Held);
    }

    // ---- Scenario C: Boot failures ----

    [Fact]
    public async Task ScenarioC_Device_remains_offline_times_out_with_diagnostic()
    {
        var n = NewNode();
        n.H.Adb.Devices["emulator-5554"] = new FakeDevice("crosslab_a", State: "offline");
        var session = Assign();

        await n.Supervisor.ReconcileAsync([session], default);

        var failed = await ReportAsync(n, session, SessionPhases.Failed);
        Assert.Contains("offline", failed.Message, StringComparison.OrdinalIgnoreCase);
        Assert.True(n.H.Launcher.Started[0].Terminated);
        Assert.Empty(n.Reservations.Held);
    }

    [Fact]
    public async Task ScenarioC_Boot_never_completes_times_out_with_diagnostic()
    {
        var n = NewNode();
        n.H.Adb.Devices["emulator-5554"] = new FakeDevice("crosslab_a", State: "device", BootCompleted: "0");
        var session = Assign();

        await n.Supervisor.ReconcileAsync([session], default);

        var failed = await ReportAsync(n, session, SessionPhases.Failed);
        Assert.Contains("still booting", failed.Message, StringComparison.OrdinalIgnoreCase);
        Assert.True(n.H.Launcher.Started[0].Terminated);
        Assert.Empty(n.Reservations.Held);
    }

    [Fact]
    public async Task ScenarioC_Package_manager_unavailable_times_out_with_diagnostic()
    {
        var n = NewNode();
        n.H.Adb.Devices["emulator-5554"] = new FakeDevice("crosslab_a", State: "device", BootCompleted: "1", PackageManager: false);
        var session = Assign();

        await n.Supervisor.ReconcileAsync([session], default);

        var failed = await ReportAsync(n, session, SessionPhases.Failed);
        Assert.Contains("package manager", failed.Message, StringComparison.OrdinalIgnoreCase);
        Assert.True(n.H.Launcher.Started[0].Terminated);
        Assert.Empty(n.Reservations.Held);
    }

    [Fact]
    public async Task ScenarioC_Required_system_service_unavailable_times_out_with_diagnostic()
    {
        var n = NewNode();
        n.H.Adb.Devices["emulator-5554"] = new FakeDevice(
            "crosslab_a", State: "device", BootCompleted: "1", PackageManager: true, ActivityService: true, WindowService: false);
        var session = Assign();

        await n.Supervisor.ReconcileAsync([session], default);

        var failed = await ReportAsync(n, session, SessionPhases.Failed);
        Assert.Contains("window service", failed.Message, StringComparison.OrdinalIgnoreCase);
        Assert.True(n.H.Launcher.Started[0].Terminated);
        Assert.Empty(n.Reservations.Held);
    }

    [Fact]
    public async Task ScenarioC_Emulator_exits_during_boot_fails_session_and_cleans_up()
    {
        var n = NewNode();
        n.H.Adb.Devices["emulator-5554"] = new FakeDevice("crosslab_a", State: "device", BootCompleted: "0");
        var session = Assign();

        await n.Supervisor.ReconcileAsync([session], default);
        await n.H.Clock.WaitForTimerAsync(EmulatorReadinessService.BootPollInterval);

        n.H.Launcher.Started[0].Exit(134);

        var failed = await ReportAsync(n, session, SessionPhases.Failed);
        Assert.Contains("exited unexpectedly", failed.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(n.Reservations.Held);
        Assert.Empty(n.H.Store.Records);
    }

    // ---- Scenario D: Runtime failures ----

    [Fact]
    public async Task ScenarioD_Crash_after_ready_fails_session_and_releases_reservation()
    {
        var n = NewNode();
        var session = await StartReadyAsync(n);

        n.H.Launcher.Started[0].Exit(139);

        var failed = await ReportAsync(n, session, SessionPhases.Failed);
        Assert.Contains("exited unexpectedly", failed.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(n.Reservations.Held);
        Assert.Empty(n.H.Store.Records);
    }

    [Fact]
    public async Task ScenarioD_Adb_disconnect_after_ready_transitions_unhealthy_then_fails_and_cleans_up()
    {
        var n = NewNode();
        var session = await StartReadyAsync(n);
        var instance = n.H.Processes.List()[0];

        n.H.Adb.Devices.Clear();
        await DriveAsync(n, () => n.H.Health(instance).State == EmulatorLifecycleState.Unhealthy);

        var failed = await ReportAsync(n, session, SessionPhases.Failed);
        Assert.Contains("stayed unreachable", failed.Message, StringComparison.OrdinalIgnoreCase);
        Assert.True(n.H.Launcher.Started[0].Terminated);
        Assert.Empty(n.Reservations.Held);
    }

    [Fact]
    public async Task ScenarioD_Device_mismatch_during_monitoring_fails_session_and_cleans_up()
    {
        var n = NewNode();
        var session = await StartReadyAsync(n);
        var instance = n.H.Processes.List()[0];

        // Force recovery cycle (Unhealthy -> Ready full check) where a different AVD answers on our serial.
        n.H.Adb.Devices.Clear();
        await DriveAsync(n, () => n.H.Health(instance).State == EmulatorLifecycleState.Unhealthy);
        n.H.Adb.Devices["emulator-5554"] = FakeDevice.Booted("someone_elses_avd");

        var failed = await ReportAsync(n, session, SessionPhases.Failed);
        Assert.Contains("identity verification", failed.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("did not launch", failed.Message, StringComparison.OrdinalIgnoreCase);
        Assert.True(n.H.Launcher.Started[0].Terminated);
        Assert.Empty(n.Reservations.Held);
    }

    // ---- Scenario E: Cleanup, recovery, and reliability ----

    [Fact]
    public async Task ScenarioE_Sequential_and_repeated_start_stop_reuse_avd_and_port_cleanly()
    {
        var n = NewNode();
        BootWhenLaunched(n);

        for (var i = 0; i < 3; i++)
        {
            var session = Assign("crosslab_a");
            await n.Supervisor.ReconcileAsync([session], default);
            var ready = await ReportAsync(n, session, SessionPhases.Ready);
            Assert.Equal("emulator-5554", ready.Android!.AdbSerial);

            await RemoveAsync(n, session);
            Assert.True(n.H.Launcher.Started[i].Terminated);
            Assert.Empty(n.Reservations.Held);
            Assert.Empty(n.H.Store.Records);
        }

        Assert.Equal(3, n.H.Launcher.Started.Count);
    }

    [Fact]
    public async Task ScenarioE_Resource_exhaustion_refuses_excess_session_without_affecting_active_one()
    {
        var n = NewNode(); // fake host: 8 cores, 16384 MB RAM
        BootWhenLaunched(n);
        var big = Assign("crosslab_a", cpu: 6, memoryMb: 12288);
        await n.Supervisor.ReconcileAsync([big], default);
        await ReportAsync(n, big, SessionPhases.Ready);

        var tooBig = Assign("crosslab_b", cpu: 4, memoryMb: 2048);
        await n.Supervisor.ReconcileAsync([big, tooBig], default);

        var failed = await ReportAsync(n, tooBig, SessionPhases.Failed);
        Assert.Contains("Not enough CPU", failed.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(n.H.Launcher.Started[0].Terminated);
        Assert.Single(n.Reservations.Held);
    }

    [Fact]
    public async Task ScenarioE_Restart_with_stale_provisioned_session_reconciles_safely()
    {
        var store = new FakeStore { Records = [Record(pid: 42)] };
        var oldOwned = new FakeHostProcess("qemu-system-x86_64", EmulatorReadinessHarness.Now);
        var n = NewNode(store, new FakeProcessTable(42, oldOwned));
        var stale = Assign() with { Provisioned = true };

        await n.Supervisor.ReconcileAsync([stale], default);

        var failed = await ReportAsync(n, stale, SessionPhases.Failed);
        Assert.Contains("restarted", failed.Message, StringComparison.OrdinalIgnoreCase);
        Assert.True(oldOwned.Killed);
        Assert.Empty(store.Records);

        await RemoveAsync(n, stale);
        Assert.False(n.Supervisor.HasSessions);
    }

    [Fact]
    public async Task ScenarioE_Unknown_external_emulator_is_never_touched_by_recovery_or_sessions()
    {
        var externalProcess = new FakeHostProcess("qemu-system-x86_64", EmulatorReadinessHarness.Now.AddHours(-2));
        var store = new FakeStore { Records = [Record(pid: 99)] };
        var n = NewNode(store, new FakeProcessTable(99, externalProcess));
        BootWhenLaunched(n);

        // Port 5554 occupied by external emulator -> CrossLab must skip it and pick 5556.
        n.H.Environment.ListeningPorts.Add(5554);

        var session = Assign("crosslab_a");
        await n.Supervisor.ReconcileAsync([session], default);
        var ready = await ReportAsync(n, session, SessionPhases.Ready);

        Assert.Equal("emulator-5556", ready.Android!.AdbSerial);
        Assert.False(externalProcess.Killed);

        await RemoveAsync(n, session);
        Assert.False(externalProcess.Killed);
        Assert.True(n.H.Launcher.Started[0].Terminated);
    }

    [Fact]
    public async Task ScenarioE_Agent_shutdown_stops_all_active_emulators_and_releases_reservations()
    {
        var n = NewNode();
        BootWhenLaunched(n);
        var a = Assign("crosslab_a");
        var b = Assign("crosslab_b");
        await n.Supervisor.ReconcileAsync([a, b], default);
        await ReportAsync(n, a, SessionPhases.Ready);
        await ReportAsync(n, b, SessionPhases.Ready);

        await n.Supervisor.ShutdownAsync(default);

        Assert.Equal(2, n.H.Launcher.Started.Count);
        Assert.All(n.H.Launcher.Started, p => Assert.True(p.Terminated));
        Assert.Empty(n.Reservations.Held);
        Assert.Empty(n.H.Store.Records);
    }

    [Fact]
    public async Task ScenarioA_Initial_refresh_completion_signals_after_first_discovery()
    {
        var n = NewNode();
        Assert.False(n.Capabilities.InitialRefreshCompleted.IsCompleted);

        await n.Capabilities.RefreshAsync(default);

        Assert.True(n.Capabilities.InitialRefreshCompleted.IsCompletedSuccessfully);
    }

    // ---- Helpers ----

    private static EmulatorProcessRecord Record(int pid) => new(
        Guid.NewGuid(), "crosslab_a", AvdOwnership.CrossLab, EmulatorProcessOwnership.CrossLabLaunched,
        pid, EmulatorReadinessHarness.Now, 5554, EmulatorReadinessHarness.Now);

    private static SessionAssignment Assign(string avd = "crosslab_a", double cpu = 2, int memoryMb = 2048) => new(
        Guid.NewGuid(), SessionActions.Run, false, "android", string.Empty, "Automated", cpu, memoryMb,
        EmulatorReadinessHarness.Now.AddMinutes(30), null, "Android", AvdName: avd);

    private Node NewNode(
        FakeStore? store = null,
        IHostProcessTable? table = null,
        AndroidOptions? settings = null,
        bool hasSdk = true,
        bool hasEmulator = true,
        bool hasAdb = true,
        bool? discoveryHasEmulator = null,
        bool? discoveryHasAdb = null,
        bool resetStartupStability = true)
    {
        var h = new EmulatorReadinessHarness(
            hasAdb: hasAdb,
            store: store,
            hostProcesses: table,
            settings: settings,
            hasEmulator: hasEmulator,
            resetStartupStability: resetStartupStability);
        _harnesses.Add(h);

        var discovery = new FakeDiscovery(hasSdk, discoveryHasEmulator ?? hasEmulator, discoveryHasAdb ?? hasAdb);
        var capabilities = new AndroidCapabilities(discovery, h.Settings, NullLogger<AndroidCapabilities>.Instance, h.Avds);
        var reservations = new AndroidResourceReservations(h.Environment);
        return new Node(h, capabilities, reservations, new AndroidSessionSupervisor(
            h.Processes, h.Readiness, h.Avds, capabilities, reservations, h.Settings, h.Clock,
            NullLogger<AndroidSessionSupervisor>.Instance));
    }

    private static void BootWhenLaunched(Node n) =>
        n.H.Processes.StateChanged += (_, e) =>
        {
            if (e.Instance.State == EmulatorProcessState.Running)
            {
                n.H.Adb.Devices[EmulatorReadinessHarness.SerialOf(e.Instance)] = FakeDevice.Booted(e.Instance.AvdName);
            }
        };

    private async Task<SessionAssignment> StartReadyAsync(Node n)
    {
        BootWhenLaunched(n);
        var session = Assign();
        await n.Supervisor.ReconcileAsync([session], default);
        await ReportAsync(n, session, SessionPhases.Ready);
        return session;
    }

    private async Task RemoveAsync(Node n, SessionAssignment session)
    {
        await n.Supervisor.ReconcileAsync([session with { Action = SessionActions.Remove }], default);
        await ReportAsync(n, session, SessionPhases.Removed);
    }

    private void Collect(Node n) => _reports.AddRange(n.Supervisor.TakeReports(100));

    private async Task<SessionReport> ReportAsync(Node n, SessionAssignment session, string phase)
    {
        List<SessionReport> Matching() => [.. _reports.Where(r => r.SessionId == session.SessionId && r.Phase == phase)];
        await DriveAsync(n, () =>
        {
            Collect(n);
            return Matching().Count >= 1;
        });
        return Matching()[^1];
    }

    private async Task<SessionReport> WaitWallClockReportAsync(Node n, SessionAssignment session, string phase, TimeSpan timeout)
    {
        var started = DateTimeOffset.UtcNow;
        while (DateTimeOffset.UtcNow - started < timeout)
        {
            Collect(n);
            var match = _reports.LastOrDefault(r => r.SessionId == session.SessionId && r.Phase == phase);
            if (match is not null)
            {
                return match;
            }

            await Task.Delay(50);
        }

        Assert.Fail($"Timed out waiting for {phase} report after {timeout.TotalSeconds}s.");
        return null!;
    }

    private static async Task DriveAsync(Node n, Func<bool> condition)
    {
        for (var i = 0; i < 2000; i++)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(2);
            n.H.Clock.Advance(AndroidSessionSupervisor.WatchInterval);
        }

        Assert.Fail("The expected state was not reached.");
    }

    private sealed record Node(
        EmulatorReadinessHarness H,
        AndroidCapabilities Capabilities,
        AndroidResourceReservations Reservations,
        AndroidSessionSupervisor Supervisor);

    private sealed class FakeDiscovery(bool hasSdk, bool hasEmulator, bool hasAdb) : IAndroidHostDiscovery
    {
        public Task<AndroidHostReport> DiscoverAsync(CancellationToken cancellationToken)
        {
            var ok = new CapabilityCheckResult("ok", AndroidCapabilityState.Available, "ok");
            var missing = new CapabilityCheckResult("missing", AndroidCapabilityState.Unavailable, "missing");
            return Task.FromResult(new AndroidHostReport(
                EmulatorReadinessHarness.Now,
                new HostResourceSnapshot("Test OS", "X64", 8, 16384, null),
                hasSdk ? ok : missing,
                hasAdb ? ok : missing,
                ok,
                hasEmulator ? ok : missing,
                hasSdk ? ok : missing,
                hasSdk ? ok : missing,
                ok,
                ok,
                VirtualizationStatus.Usable,
                hasEmulator ? "37.3.10.0" : null,
                hasSdk ? ["android-36"] : [],
                hasSdk ? ["android-36;android-tv;x86_64"] : [],
                ["crosslab_a", "crosslab_b"],
                "WHPX"));
        }
    }

    private sealed class FakeHostProcess(string name, DateTimeOffset? started) : IHostProcess
    {
        public string Name => name;

        public DateTimeOffset? StartTimeUtc => started;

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

    private sealed class FakeProcessTable(int expectedPid, FakeHostProcess process) : IHostProcessTable
    {
        public IHostProcess? Find(int processId) => processId == expectedPid ? process : null;
    }
}
