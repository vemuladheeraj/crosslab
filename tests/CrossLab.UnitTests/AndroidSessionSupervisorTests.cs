using System.Diagnostics;
using CrossLab.Contracts.Sessions;
using CrossLab.NodeAgent.Android;
using CrossLab.NodeAgent.Sessions;
using Microsoft.Extensions.Logging.Abstractions;

namespace CrossLab.UnitTests;

/// <summary>Sessions on top of the real process, readiness and reservation services. Only the host is fake.</summary>
public sealed class AndroidSessionSupervisorTests : IAsyncDisposable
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

    [Fact]
    public async Task Session_starts_an_emulator_and_removal_stops_it()
    {
        var n = NewNode();
        BootWhenLaunched(n);
        var session = Assign();

        await n.Supervisor.ReconcileAsync([session], default);
        var ready = await ReportAsync(n, session, SessionPhases.Ready);

        var emulator = Assert.Single(n.H.Processes.List());
        Assert.Equal(new AndroidSessionInfo("crosslab_a", emulator.InstanceId, "emulator-5554"), ready.Android);
        Assert.Contains("-read-only", n.H.Launcher.Arguments[0], StringComparison.Ordinal);
        Assert.Equal(new AndroidReservation(session.SessionId, "crosslab_a", 2, 2048), Assert.Single(n.Reservations.Held));
        Assert.Contains(_reports, r => r.Phase == SessionPhases.Starting && r.Android?.AdbSerial == "emulator-5554");

        // Reconciling again changes nothing.
        await n.Supervisor.ReconcileAsync([session], default);
        Assert.Single(n.H.Launcher.Started);

        await RemoveAsync(n, session);
        Assert.True(n.H.Launcher.Started[0].Terminated);
        Assert.Empty(n.Reservations.Held);
        Assert.False(n.Supervisor.HasSessions);
        Assert.Empty(n.H.Store.Records);

        // The control plane repeats a removal until it has seen the report.
        await n.Supervisor.ReconcileAsync([session with { Action = SessionActions.Remove }], default);
        await ReportAsync(n, session, SessionPhases.Removed, count: 2);
    }

    [Theory]
    [InlineData("missing", "not found")]
    [InlineData("personal", "not created by CrossLab")]
    [InlineData("broken", "cannot be started")]
    [InlineData(null, "not found")]
    public async Task Unusable_avds_are_refused_before_anything_starts(string? avd, string reason)
    {
        var n = NewNode();
        n.H.Avds.Profiles.Add(new AvdProfile("personal", AvdOwnership.User, AvdProfileState.Ready));
        n.H.Avds.Profiles.Add(new AvdProfile("broken", AvdOwnership.CrossLab, AvdProfileState.Invalid));
        var session = Assign(avd);

        await n.Supervisor.ReconcileAsync([session], default);

        Assert.Contains(reason, (await ReportAsync(n, session, SessionPhases.Failed)).Message, StringComparison.Ordinal);
        Assert.Empty(n.H.Launcher.Started);
        Assert.Empty(n.Reservations.Held);
    }

    [Fact]
    public async Task Personal_avds_can_be_allowed_by_the_operator()
    {
        var n = NewNode(settings: new AndroidOptions { AllowUserAvdSessions = true });
        n.H.Avds.Profiles.Add(new AvdProfile("Personal", AvdOwnership.User, AvdProfileState.Ready));
        BootWhenLaunched(n);

        // The control plane knows the name in lower case only.
        var session = Assign("personal");
        await n.Supervisor.ReconcileAsync([session], default);

        Assert.Equal("Personal", (await ReportAsync(n, session, SessionPhases.Ready)).Android!.AvdName);
    }

    [Fact]
    public async Task Node_that_is_not_ready_for_android_refuses_the_session()
    {
        var n = NewNode(virtualization: AndroidCapabilityState.Unavailable);
        var session = Assign();

        await n.Supervisor.ReconcileAsync([session], default);

        Assert.Contains("not ready", (await ReportAsync(n, session, SessionPhases.Failed)).Message, StringComparison.Ordinal);
        Assert.Empty(n.H.Launcher.Started);
    }

    [Fact]
    public async Task Concurrent_sessions_get_their_own_emulator_and_stop_only_that_one()
    {
        var n = NewNode();
        BootWhenLaunched(n);
        var (a, b) = (Assign("crosslab_a"), Assign("crosslab_b"));

        await n.Supervisor.ReconcileAsync([a, b], default);
        var readyA = (await ReportAsync(n, a, SessionPhases.Ready)).Android!;
        var readyB = (await ReportAsync(n, b, SessionPhases.Ready)).Android!;
        Assert.NotEqual(readyA.AdbSerial, readyB.AdbSerial);
        Assert.NotEqual(readyA.EmulatorInstanceId, readyB.EmulatorInstanceId);

        await n.Supervisor.ReconcileAsync([a with { Action = SessionActions.Remove }, b], default);
        await ReportAsync(n, a, SessionPhases.Removed);

        Assert.Equal(EmulatorProcessState.Stopped, n.H.Processes.Find(readyA.EmulatorInstanceId!.Value)!.State);
        Assert.Equal(EmulatorProcessState.Running, n.H.Processes.Find(readyB.EmulatorInstanceId!.Value)!.State);
        Assert.Equal(b.SessionId, Assert.Single(n.Reservations.Held).SessionId);
    }

    [Fact]
    public async Task Two_sessions_cannot_share_an_avd()
    {
        var n = NewNode();
        var a = await StartReadyAsync(n);
        var b = Assign();

        await n.Supervisor.ReconcileAsync([a, b], default);

        Assert.Contains("already reserved", (await ReportAsync(n, b, SessionPhases.Failed)).Message, StringComparison.Ordinal);
        Assert.False(Assert.Single(n.H.Launcher.Started).Terminated);
    }

    [Fact]
    public async Task Failed_launch_releases_everything_and_hides_host_paths()
    {
        var n = NewNode();
        n.H.Launcher.Create = pid =>
        {
            var process = new FakeEmulatorProcess(pid) { Output = ["PANIC: cannot open /srv/alice/avd/crosslab_a.avd/lock"] };
            process.Exit(1);
            return process;
        };
        var session = Assign();

        await n.Supervisor.ReconcileAsync([session], default);

        var failed = await ReportAsync(n, session, SessionPhases.Failed);
        Assert.Contains("did not start", failed.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("alice", failed.Message, StringComparison.Ordinal);
        Assert.Empty(n.Reservations.Held);

        await RemoveAsync(n, session);
        var log = _reports[^1].ContainerLog;
        Assert.Contains("PANIC", log, StringComparison.Ordinal);
        Assert.DoesNotContain("alice", log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Boot_timeout_fails_the_session_and_stops_the_emulator()
    {
        var n = NewNode();
        var session = Assign();

        await n.Supervisor.ReconcileAsync([session], default);

        Assert.Contains("did not become ready", (await ReportAsync(n, session, SessionPhases.Failed)).Message, StringComparison.Ordinal);
        Assert.True(n.H.Launcher.Started[0].Terminated);
        Assert.Empty(n.Reservations.Held);
    }

    [Fact]
    public async Task Cancelling_a_booting_session_stops_its_emulator()
    {
        var n = NewNode();
        var session = Assign();
        await n.Supervisor.ReconcileAsync([session], default);
        await n.H.Clock.WaitForTimerAsync(EmulatorReadinessService.BootPollInterval);

        await RemoveAsync(n, session);

        Assert.True(n.H.Launcher.Started[0].Terminated);
        Assert.DoesNotContain(_reports, r => r.Phase == SessionPhases.Failed);
        Assert.Empty(n.Reservations.Held);
    }

    [Fact]
    public async Task Crash_of_a_ready_emulator_fails_the_session()
    {
        var n = NewNode();
        var session = await StartReadyAsync(n);

        n.H.Launcher.Started[0].Exit(139);

        Assert.Contains("stopped unexpectedly", (await ReportAsync(n, session, SessionPhases.Failed)).Message, StringComparison.Ordinal);
        Assert.Empty(n.Reservations.Held);
        Assert.Single(n.H.Launcher.Started);
    }

    [Fact]
    public async Task Device_that_stays_unreachable_fails_the_session()
    {
        var n = NewNode();
        var session = await StartReadyAsync(n);

        n.H.Adb.Devices.Clear();

        Assert.Contains("stayed unreachable", (await ReportAsync(n, session, SessionPhases.Failed)).Message, StringComparison.Ordinal);
        Assert.True(n.H.Launcher.Started[0].Terminated);
    }

    [Fact]
    public async Task Device_that_comes_back_in_time_keeps_its_session()
    {
        var n = NewNode(settings: new AndroidOptions { UnhealthySessionTimeoutSeconds = 3600 });
        await StartReadyAsync(n);
        var instance = n.H.Processes.List()[0];

        n.H.Adb.Devices.Clear();
        await DriveAsync(n, () => n.H.Health(instance).State == EmulatorLifecycleState.Unhealthy);
        n.H.Adb.Devices["emulator-5554"] = FakeDevice.Booted("crosslab_a");
        await DriveAsync(n, () => n.H.Health(instance).State == EmulatorLifecycleState.Ready);

        Collect(n);
        Assert.DoesNotContain(_reports, r => r.Phase == SessionPhases.Failed);
        Assert.False(n.H.Launcher.Started[0].Terminated);
    }

    [Fact]
    public async Task Emulator_that_will_not_stop_keeps_its_reservation_until_a_retry_succeeds()
    {
        var n = NewNode();
        var session = await StartReadyAsync(n);
        n.H.Launcher.Started[0].Unkillable = true;
        var remove = session with { Action = SessionActions.Remove };

        await n.Supervisor.ReconcileAsync([remove], default);
        await n.Supervisor.WaitForRemovalsAsync();
        Collect(n);
        Assert.DoesNotContain(_reports, r => r.Phase == SessionPhases.Removed);
        Assert.Single(n.Reservations.Held);
        Assert.Single(n.H.Store.Records);

        n.H.Launcher.Started[0].Unkillable = false;
        await n.Supervisor.ReconcileAsync([remove], default);
        await ReportAsync(n, session, SessionPhases.Removed);
        Assert.Empty(n.Reservations.Held);
        Assert.Empty(n.H.Store.Records);
    }

    [Fact]
    public async Task Sessions_the_control_plane_forgot_are_removed()
    {
        var n = NewNode();
        await StartReadyAsync(n);

        await n.Supervisor.ReconcileAsync([], default);
        await DriveAsync(n, () => !n.Supervisor.HasSessions);

        Assert.True(n.H.Launcher.Started[0].Terminated);
        Assert.Empty(n.Reservations.Held);
    }

    [Fact]
    public async Task Shutdown_stops_every_emulator_and_refuses_new_sessions()
    {
        var n = NewNode();
        BootWhenLaunched(n);
        var (a, b) = (Assign("crosslab_a"), Assign("crosslab_b"));
        await n.Supervisor.ReconcileAsync([a, b], default);
        await ReportAsync(n, a, SessionPhases.Ready);
        await ReportAsync(n, b, SessionPhases.Ready);

        await n.Supervisor.ShutdownAsync(default);
        Assert.All(n.H.Launcher.Started, p => Assert.True(p.Terminated));
        Assert.Empty(n.Reservations.Held);

        await n.Supervisor.ReconcileAsync([Assign()], default);
        Assert.False(n.Supervisor.HasSessions);
        Assert.Equal(2, n.H.Launcher.Started.Count);
    }

    [Fact]
    public async Task Restart_stops_the_old_emulator_and_fails_its_session()
    {
        var store = new FakeStore { Records = [Record()] };
        var old = new FakeHostProcess("qemu-system-x86_64", EmulatorReadinessHarness.Now);
        var n = NewNode(store, new FakeProcessTable(old));
        var session = Assign() with { Provisioned = true };

        await n.Supervisor.ReconcileAsync([session], default);

        Assert.Contains("restarted", (await ReportAsync(n, session, SessionPhases.Failed)).Message, StringComparison.Ordinal);
        Assert.True(old.Killed);
        Assert.Empty(store.Records);
        Assert.Empty(n.H.Launcher.Started);
        await RemoveAsync(n, session);
    }

    [Theory]
    [InlineData("emulator", 60)]
    [InlineData("notepad", 0)]
    [InlineData("emulator", null)]
    public async Task Recovery_never_stops_a_process_it_cannot_prove_to_be_ours(string name, int? startedLaterSeconds)
    {
        var store = new FakeStore { Records = [Record()] };
        DateTimeOffset? started = startedLaterSeconds is { } s ? EmulatorReadinessHarness.Now.AddSeconds(s) : null;
        var other = new FakeHostProcess(name, started);
        var n = NewNode(store, new FakeProcessTable(other));

        var result = Assert.Single(await n.H.Processes.RecoverOrphansAsync(default));

        Assert.Equal(EmulatorRecoveryOutcome.OwnershipUnverified, result.Outcome);
        Assert.False(other.Killed);
        Assert.Empty(store.Records);
        Assert.Empty(await n.H.Processes.RecoverOrphansAsync(default));
    }

    [Fact]
    public async Task Old_emulator_that_survives_blocks_its_avd_until_a_retry_succeeds()
    {
        var store = new FakeStore { Records = [Record()] };
        var old = new FakeHostProcess("emulator", EmulatorReadinessHarness.Now) { Unkillable = true };
        var n = NewNode(store, new FakeProcessTable(old));

        await n.Supervisor.RecoverAsync(default);
        Assert.Single(store.Records);
        var start = await n.H.Processes.StartAsync(new EmulatorLaunchOptions("crosslab_a"), default);
        Assert.Equal(EmulatorErrorCode.AlreadyRunning, start.Diagnostics[0].Code);

        old.Unkillable = false;
        await n.Supervisor.RecoverAsync(default);
        Assert.Empty(store.Records);
        await n.H.StartAsync();
    }

    [Fact]
    public async Task Recovery_tolerates_a_process_that_is_already_gone()
    {
        var n = NewNode(new FakeStore { Records = [Record()] }, new FakeProcessTable(null));
        Assert.Equal(EmulatorRecoveryOutcome.AlreadyExited, Assert.Single(await n.H.Processes.RecoverOrphansAsync(default)).Outcome);
    }

    [Fact]
    public async Task Host_process_table_finds_and_stops_a_real_process()
    {
        using var real = OperatingSystem.IsWindows()
            ? Process.Start(new ProcessStartInfo("ping", ["-n", "60", "127.0.0.1"]) { RedirectStandardOutput = true })!
            : Process.Start(new ProcessStartInfo("sleep", ["60"]))!;
        try
        {
            using var found = new HostProcessTable().Find(real.Id)!;
            Assert.Equal(real.ProcessName, found.Name);
            Assert.Equal(real.StartTime.ToUniversalTime(), found.StartTimeUtc!.Value.UtcDateTime);

            Assert.True(await found.KillTreeAsync(TimeSpan.FromSeconds(10)));
            Assert.True(real.WaitForExit(10_000));
        }
        finally
        {
            if (!real.HasExited)
            {
                real.Kill();
            }
        }
    }

    [Fact]
    public async Task Capabilities_offer_only_usable_crosslab_avds()
    {
        var n = NewNode();
        n.H.Avds.Profiles.Add(new AvdProfile("personal", AvdOwnership.User, AvdProfileState.Ready));
        n.H.Avds.Profiles.Add(new AvdProfile("broken", AvdOwnership.CrossLab, AvdProfileState.Invalid));
        await n.Capabilities.RefreshAsync(default);

        Assert.Equal(
            ["android:avd:crosslab_a", "android:avd:crosslab_b"],
            n.Capabilities.CurrentTags.Where(t => t.StartsWith("android:avd:", StringComparison.Ordinal)));
    }

    [Fact]
    public void Reservations_respect_host_limits_and_can_be_released_twice()
    {
        // The fake host has 8 cores and 16 GB.
        var reservations = new AndroidResourceReservations(new FakeEnvironment(true));
        var first = new AndroidReservation(Guid.NewGuid(), "a", 6, 8192);
        Assert.Null(reservations.TryReserve(first));
        Assert.NotNull(reservations.TryReserve(first));
        Assert.Contains("reserved", reservations.TryReserve(new(Guid.NewGuid(), "A", 1, 1024)), StringComparison.Ordinal);
        Assert.Contains("CPU", reservations.TryReserve(new(Guid.NewGuid(), "b", 3, 1024)), StringComparison.Ordinal);
        Assert.Contains("memory", reservations.TryReserve(new(Guid.NewGuid(), "b", 1, 9000)), StringComparison.Ordinal);
        Assert.Contains("positive", reservations.TryReserve(new(Guid.NewGuid(), "b", 0, 1024)), StringComparison.Ordinal);

        reservations.Release(first.SessionId);
        reservations.Release(first.SessionId);
        Assert.Null(reservations.TryReserve(new(Guid.NewGuid(), "a", 8, 16384)));
    }

    [Fact]
    public async Task Concurrent_reservations_of_one_avd_have_one_winner()
    {
        var reservations = new AndroidResourceReservations(new FakeEnvironment(true));
        var results = await Task.WhenAll(Enumerable.Range(0, 50).Select(_ =>
            Task.Run(() => reservations.TryReserve(new(Guid.NewGuid(), "a", 1, 1024)))));
        Assert.Single(results, r => r is null);
    }

    [Theory]
    [InlineData(@"error: C:\Users\alice smith\sdk\x failed", "error: <path>")]
    [InlineData("open '/home/alice/.android/avd' failed", "open '<path>' failed")]
    [InlineData(@"\\server\alice\share", "<path>")]
    [InlineData("gRPC at 127.0.0.1:8554, 3/4 done", "gRPC at 127.0.0.1:8554, 3/4 done")]
    public void Host_paths_are_removed_from_logs(string text, string expected) =>
        Assert.Equal(expected, AndroidLogRedactor.Redact(text));

    private static EmulatorProcessRecord Record() => new(
        Guid.NewGuid(), "crosslab_a", AvdOwnership.CrossLab, EmulatorProcessOwnership.CrossLabLaunched,
        FakeProcessTable.ProcessId, EmulatorReadinessHarness.Now, 5554, EmulatorReadinessHarness.Now);

    private static SessionAssignment Assign(string? avd = "crosslab_a") => new(
        Guid.NewGuid(), SessionActions.Run, false, "android", string.Empty, "Automated", 2, 2048,
        EmulatorReadinessHarness.Now.AddMinutes(30), null, "Android", AvdName: avd);

    private Node NewNode(
        FakeStore? store = null,
        IHostProcessTable? table = null,
        AndroidOptions? settings = null,
        AndroidCapabilityState virtualization = AndroidCapabilityState.Available)
    {
        var h = new EmulatorReadinessHarness(store: store, hostProcesses: table, settings: settings);
        _harnesses.Add(h);
        var capabilities = new AndroidCapabilities(
            new FakeDiscovery(virtualization), h.Settings, NullLogger<AndroidCapabilities>.Instance, h.Avds);
        var reservations = new AndroidResourceReservations(h.Environment);
        return new Node(h, capabilities, reservations, new AndroidSessionSupervisor(
            h.Processes, h.Readiness, h.Avds, capabilities, reservations, h.Settings, h.Clock,
            NullLogger<AndroidSessionSupervisor>.Instance));
    }

    /// <summary>Every launched emulator shows up booted, under the port and AVD it was launched with.</summary>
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

    private async Task<SessionReport> ReportAsync(Node n, SessionAssignment session, string phase, int count = 1)
    {
        List<SessionReport> Matching() => [.. _reports.Where(r => r.SessionId == session.SessionId && r.Phase == phase)];
        await DriveAsync(n, () =>
        {
            Collect(n);
            return Matching().Count >= count;
        });
        return Matching()[^1];
    }

    /// <summary>Lets time pass, one second per step, until the condition holds.</summary>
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

    private sealed class FakeDiscovery(AndroidCapabilityState virtualization) : IAndroidHostDiscovery
    {
        public Task<AndroidHostReport> DiscoverAsync(CancellationToken cancellationToken)
        {
            var ok = new CapabilityCheckResult("ok", AndroidCapabilityState.Available, "ok");
            return Task.FromResult(new AndroidHostReport(
                EmulatorReadinessHarness.Now, new HostResourceSnapshot("Test OS", "X64", 8, 16384, null),
                ok, ok, ok, ok, ok, ok, ok, new CapabilityCheckResult("virtualization", virtualization, "test"),
                VirtualizationStatus.Usable, "35", [], [], [], null));
        }
    }

    private sealed class FakeHostProcess(string name, DateTimeOffset? started) : IHostProcess
    {
        public string Name => name;

        public DateTimeOffset? StartTimeUtc => started;

        public bool Killed { get; private set; }

        public bool Unkillable { get; set; }

        public Task<bool> KillTreeAsync(TimeSpan gracePeriod)
        {
            Killed = !Unkillable;
            return Task.FromResult(Killed);
        }

        public void Dispose()
        {
        }
    }

    private sealed class FakeProcessTable(FakeHostProcess? process) : IHostProcessTable
    {
        public const int ProcessId = 42;

        public IHostProcess? Find(int processId) => processId == ProcessId ? process : null;
    }
}
