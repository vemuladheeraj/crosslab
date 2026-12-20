using System.ComponentModel.DataAnnotations;
using CrossLab.NodeAgent.Android;
using CrossLab.NodeAgent.Runtime;

namespace CrossLab.UnitTests;

public sealed class EmulatorReadinessServiceTests : IAsyncDisposable
{
    private static readonly TimeSpan Poll = EmulatorReadinessService.BootPollInterval;
    private static readonly TimeSpan Interval = EmulatorReadinessHarness.HealthInterval;

    private readonly EmulatorReadinessHarness _h = new();

    public ValueTask DisposeAsync() => _h.DisposeAsync();

    [Fact]
    public async Task Emulator_goes_through_every_boot_stage_before_it_is_ready()
    {
        var instance = await _h.StartAsync();
        Assert.Equal(EmulatorLifecycleState.Starting, _h.Health(instance).State);
        var waiting = WaitAsync(instance);

        // The process runs, but ADB does not know the device.
        await AssertProblemAsync(instance, EmulatorLifecycleState.WaitingForDevice, AndroidDeviceState.NotRegistered, EmulatorReadinessCode.DeviceNotRegistered);
        Assert.Equal(EmulatorProcessState.Running, _h.Processes.Find(instance.InstanceId)!.State);

        var device = new FakeDevice("crosslab_a", "offline");
        await StepAsync(instance, device, EmulatorLifecycleState.WaitingForDevice, AndroidDeviceState.Offline, EmulatorReadinessCode.DeviceOffline);
        await StepAsync(instance, device with { State = "unauthorized" }, EmulatorLifecycleState.WaitingForDevice, AndroidDeviceState.Unauthorized, EmulatorReadinessCode.DeviceUnauthorized);

        // The property is empty first, then 0.
        device = device with { State = "device" };
        await StepAsync(instance, device, EmulatorLifecycleState.Booting, AndroidDeviceState.Online, EmulatorReadinessCode.BootIncomplete);
        device = device with { BootCompleted = "0" };
        await StepAsync(instance, device, EmulatorLifecycleState.Booting, AndroidDeviceState.Online, EmulatorReadinessCode.BootIncomplete);

        // sys.boot_completed alone is not enough.
        device = device with { BootCompleted = "1" };
        await StepAsync(instance, device, EmulatorLifecycleState.Booting, AndroidDeviceState.Online, EmulatorReadinessCode.PackageManagerUnavailable);
        device = device with { PackageManager = true };
        await StepAsync(instance, device, EmulatorLifecycleState.Booting, AndroidDeviceState.Online, EmulatorReadinessCode.SystemServiceUnavailable);
        Assert.Contains("activity", _h.Health(instance).Diagnostics[^1].Message, StringComparison.Ordinal);
        device = device with { ActivityService = true };
        await StepAsync(instance, device, EmulatorLifecycleState.Booting, AndroidDeviceState.Online, EmulatorReadinessCode.SystemServiceUnavailable);
        Assert.Contains("window", _h.Health(instance).Diagnostics[^1].Message, StringComparison.Ordinal);
        Assert.False(waiting.IsCompleted);

        _h.Adb.Devices["emulator-5554"] = device with { WindowService = true };
        _h.Clock.Advance(Poll);
        var result = await waiting;

        Assert.True(result.IsReady);
        Assert.Empty(result.Diagnostics);
        Assert.Equal("emulator-5554", result.Health!.AdbSerial);
        Assert.Equal(_h.Clock.GetUtcNow(), result.Health.ReadyAt);
    }

    [Fact]
    public async Task Device_lost_during_boot_is_waited_for_again()
    {
        var instance = await _h.StartAsync();
        _h.Adb.Devices["emulator-5554"] = new FakeDevice("crosslab_a");
        var waiting = WaitAsync(instance);
        await _h.Clock.WaitForTimerAsync(Poll);

        _h.Adb.Devices.Clear();
        await _h.NextCheckAsync(Poll);
        Assert.Equal((EmulatorLifecycleState.WaitingForDevice, AndroidDeviceState.Disconnected), StateOf(instance));

        _h.Adb.Devices["emulator-5554"] = FakeDevice.Booted("crosslab_a");
        _h.Clock.Advance(Poll);
        Assert.True((await waiting).IsReady);
    }

    [Fact]
    public async Task Boot_timeout_is_terminal_and_leaves_the_process_alone()
    {
        var instance = await _h.StartAsync();
        _h.Adb.Devices["emulator-5554"] = new FakeDevice("crosslab_a");
        var waiting = WaitAsync(instance);
        await _h.Clock.WaitForTimerAsync(Poll);

        _h.Clock.Advance(EmulatorReadinessHarness.BootTimeout);
        var result = await waiting;

        Assert.False(result.IsReady);
        Assert.Equal(EmulatorLifecycleState.TimedOut, result.Health!.State);
        var diagnostic = result.Diagnostics[^1];
        Assert.Equal(EmulatorReadinessCode.BootTimedOut, diagnostic.Code);
        Assert.Equal(EmulatorLifecycleState.TimedOut, diagnostic.State);
        Assert.Equal("emulator-5554", diagnostic.AdbSerial);
        Assert.False(diagnostic.IsTransient);
        Assert.Contains("180 seconds", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("still booting", diagnostic.Message, StringComparison.Ordinal);
        Assert.False(_h.Launcher.Started[0].Terminated);
        Assert.Equal(0, _h.Clock.ActiveTimers);

        // It can still be stopped.
        await _h.Processes.StopAsync(instance.InstanceId, CancellationToken.None);
        Assert.Equal(EmulatorLifecycleState.Stopped, _h.Health(instance).State);
    }

    [Fact]
    public async Task Boot_timeout_interrupts_a_hanging_adb_command()
    {
        var instance = await _h.StartAsync();
        _h.Adb.Hang = true;
        var waiting = WaitAsync(instance);
        await _h.Clock.WaitForTimerAsync(EmulatorReadinessHarness.BootTimeout);

        _h.Clock.Advance(EmulatorReadinessHarness.BootTimeout);

        Assert.Equal(EmulatorLifecycleState.TimedOut, (await waiting).Health!.State);
    }

    [Theory]
    [InlineData("devices", AndroidDeviceState.CommandFailed)]
    [InlineData("-s emulator-5554 shell pm path android", AndroidDeviceState.Online)]
    public async Task An_adb_command_timeout_is_transient(string command, AndroidDeviceState expected)
    {
        var instance = await _h.StartAsync();
        _h.Adb.Devices["emulator-5554"] = FakeDevice.Booted("crosslab_a");
        _h.Adb.Override = line => line == command ? ScriptedAdb.TimedOut : null;
        var waiting = WaitAsync(instance);

        await _h.Clock.WaitForTimerAsync(Poll);
        var health = _h.Health(instance);
        Assert.Equal(expected, health.DeviceState);
        Assert.Equal(EmulatorReadinessCode.AdbCommandTimedOut, health.Diagnostics[^1].Code);
        Assert.True(health.Diagnostics[^1].IsTransient);

        _h.Adb.Override = _ => null;
        _h.Clock.Advance(Poll);
        Assert.True((await waiting).IsReady);
    }

    [Fact]
    public async Task Cancellation_stops_waiting_without_touching_the_emulator_and_can_be_resumed()
    {
        var instance = await _h.StartAsync();
        _h.Adb.Hang = true;
        using var cancellation = new CancellationTokenSource();
        var waiting = _h.Readiness.WaitForReadyAsync(instance.InstanceId, cancellation.Token);
        await _h.Clock.WaitForTimerAsync(EmulatorReadinessHarness.BootTimeout);

        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);

        Assert.False(_h.Launcher.Started[0].Terminated);
        Assert.Equal(0, _h.Clock.ActiveTimers);

        _h.Adb.Hang = false;
        _h.Adb.Devices["emulator-5554"] = FakeDevice.Booted("crosslab_a");
        Assert.True((await WaitAsync(instance)).IsReady);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(0)]
    public async Task Process_exit_during_boot_fails_at_once(int exitCode)
    {
        var instance = await _h.StartAsync();
        _h.Adb.Hang = true;
        var waiting = WaitAsync(instance);
        await _h.Clock.WaitForTimerAsync(EmulatorReadinessHarness.BootTimeout);

        _h.Launcher.Started[0].Exit(exitCode);
        var result = await waiting;

        Assert.Equal(EmulatorLifecycleState.Failed, result.Health!.State);
        Assert.Equal(EmulatorReadinessCode.ProcessExited, result.Diagnostics[^1].Code);
        Assert.False(result.Diagnostics[^1].IsTransient);
    }

    [Fact]
    public async Task Process_exit_at_the_end_of_startup_is_not_missed()
    {
        _h.Launcher.Create = pid => new FakeEmulatorProcess(pid) { ExitsAfterQueries = 1 };

        var result = await _h.Processes.StartAsync(new EmulatorLaunchOptions("crosslab_a"), CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.NotEmpty(result.Diagnostics);
        Assert.Equal(EmulatorLifecycleState.Failed, _h.Health(result.Instance!).State);
    }

    [Fact]
    public async Task Stopping_during_boot_ends_the_wait()
    {
        var instance = await _h.StartAsync();
        var waiting = WaitAsync(instance);
        await _h.Clock.WaitForTimerAsync(Poll);

        await _h.Processes.StopAsync(instance.InstanceId, CancellationToken.None);
        var result = await waiting;

        Assert.False(result.IsReady);
        Assert.Equal(EmulatorLifecycleState.Stopped, _h.Health(instance).State);
        Assert.Equal(EmulatorReadinessCode.Stopped, result.Diagnostics[^1].Code);
    }

    [Fact]
    public async Task Missing_adb_fails_immediately()
    {
        await using var h = new EmulatorReadinessHarness(hasAdb: false);
        var instance = await h.StartAsync();

        var result = await h.Readiness.WaitForReadyAsync(instance.InstanceId, CancellationToken.None);

        Assert.Equal(EmulatorLifecycleState.Failed, result.Health!.State);
        Assert.Equal(EmulatorReadinessCode.AdbNotFound, Assert.Single(result.Diagnostics).Code);
    }

    [Fact]
    public async Task Unknown_instance_is_refused()
    {
        var result = await _h.Readiness.WaitForReadyAsync(Guid.NewGuid(), CancellationToken.None);

        Assert.Null(result.Health);
        Assert.Equal(EmulatorReadinessCode.InstanceNotFound, Assert.Single(result.Diagnostics).Code);
    }

    [Fact]
    public async Task Concurrent_waits_share_one_monitor()
    {
        var instance = await _h.StartAsync();
        _h.Adb.Devices["emulator-5554"] = FakeDevice.Booted("crosslab_a");

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => WaitAsync(instance)));

        Assert.All(results, r => Assert.True(r.IsReady));
        await _h.Clock.WaitForTimerAsync(Interval);
        Assert.Equal(1, _h.Clock.ActiveTimers);
        Assert.Single(_h.Adb.Calls, c => c == "devices");
    }

    [Fact]
    public async Task A_healthy_check_costs_one_adb_command()
    {
        var instance = await _h.StartReadyAsync();
        _h.Adb.Calls.Clear();

        await _h.NextCheckAsync(Interval);

        Assert.Equal("devices", Assert.Single(_h.Adb.Calls));
        Assert.Equal(EmulatorLifecycleState.Ready, _h.Health(instance).State);
        Assert.Equal(_h.Clock.GetUtcNow(), _h.Health(instance).LastCheckedAt);
    }

    [Fact]
    public async Task Disconnected_device_is_unhealthy_until_android_is_ready_again()
    {
        var instance = await _h.StartReadyAsync();

        _h.Adb.Devices.Clear();
        await _h.NextCheckAsync(Interval);
        Assert.Equal((EmulatorLifecycleState.Unhealthy, AndroidDeviceState.Disconnected), StateOf(instance));
        Assert.Equal(EmulatorReadinessCode.DeviceDisconnected, _h.Health(instance).Diagnostics[^1].Code);
        Assert.Equal(EmulatorProcessState.Running, _h.Processes.Find(instance.InstanceId)!.State);

        // Back in ADB, but Android is rebooting.
        _h.Adb.Devices["emulator-5554"] = new FakeDevice("crosslab_a");
        await _h.NextCheckAsync(Interval);
        Assert.Equal((EmulatorLifecycleState.Unhealthy, AndroidDeviceState.Online), StateOf(instance));

        _h.Adb.Devices["emulator-5554"] = FakeDevice.Booted("crosslab_a");
        await _h.NextCheckAsync(Interval);
        Assert.Equal(EmulatorLifecycleState.Ready, _h.Health(instance).State);
        Assert.Single(_h.Launcher.Started);
    }

    [Fact]
    public async Task Only_repeated_adb_failures_make_an_emulator_unhealthy()
    {
        var instance = await _h.StartReadyAsync();
        _h.Adb.Override = _ => new CommandResult(1, string.Empty, "cannot connect to daemon");

        await _h.NextCheckAsync(Interval);
        await _h.NextCheckAsync(Interval);
        Assert.Equal(EmulatorLifecycleState.Ready, _h.Health(instance).State);

        // A success in between starts the count again.
        _h.Adb.Override = _ => null;
        await _h.NextCheckAsync(Interval);
        _h.Adb.Override = _ => new CommandResult(1, string.Empty, "cannot connect to daemon");
        await _h.NextCheckAsync(Interval);
        await _h.NextCheckAsync(Interval);
        Assert.Equal(EmulatorLifecycleState.Ready, _h.Health(instance).State);

        await _h.NextCheckAsync(Interval);
        Assert.Equal((EmulatorLifecycleState.Unhealthy, AndroidDeviceState.CommandFailed), StateOf(instance));
        Assert.Equal(EmulatorReadinessCode.AdbCommandFailed, _h.Health(instance).Diagnostics[^1].Code);
    }

    [Fact]
    public async Task Crash_after_ready_fails_and_ends_monitoring()
    {
        var instance = await _h.StartReadyAsync();

        _h.Launcher.Started[0].Exit(139);

        await _h.Readiness.MonitorOf(instance.InstanceId).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(EmulatorLifecycleState.Failed, _h.Health(instance).State);
        Assert.Contains("139", _h.Health(instance).Diagnostics[^1].Message, StringComparison.Ordinal);
        Assert.Equal(0, _h.Clock.ActiveTimers);
        Assert.Single(_h.Launcher.Started);
    }

    [Fact]
    public async Task Stopping_an_emulator_ends_only_its_own_monitoring()
    {
        var first = await _h.StartReadyAsync("crosslab_a");
        var second = await _h.StartReadyAsync("crosslab_b");
        Assert.Equal((5554, 5556), (first.ConsolePort, second.ConsolePort));

        _h.Adb.Devices.TryRemove("emulator-5556", out _);
        _h.Clock.Advance(Interval);
        await WaitUntilAsync(() => _h.Health(second).State == EmulatorLifecycleState.Unhealthy);
        await WaitUntilAsync(() => _h.Clock.ActiveTimers == 2);
        Assert.Equal(EmulatorLifecycleState.Ready, _h.Health(first).State);

        await _h.Processes.StopAsync(first.InstanceId, CancellationToken.None);
        await _h.Readiness.MonitorOf(first.InstanceId).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(EmulatorLifecycleState.Stopped, _h.Health(first).State);
        Assert.Equal(1, _h.Clock.ActiveTimers);
        Assert.False(_h.Readiness.MonitorOf(second.InstanceId).IsCompleted);
        Assert.False(_h.Launcher.Started[1].Terminated);
    }

    [Fact]
    public async Task An_external_emulator_is_never_mistaken_for_a_managed_one()
    {
        _h.Environment.ListeningPorts.UnionWith([5554, 5555]);
        _h.Adb.Devices["emulator-5554"] = FakeDevice.Booted("crosslab_a");
        var instance = await _h.StartAsync();
        Assert.Equal(5556, instance.ConsolePort);

        var waiting = WaitAsync(instance);
        await _h.Clock.WaitForTimerAsync(Poll);

        Assert.Equal((EmulatorLifecycleState.WaitingForDevice, AndroidDeviceState.NotRegistered), StateOf(instance));
        Assert.DoesNotContain(_h.Adb.Calls, c => c.Contains("emulator-5554", StringComparison.Ordinal));

        // Something else took our serial: a different AVD answers.
        _h.Adb.Devices["emulator-5556"] = FakeDevice.Booted("My_Pixel");
        _h.Clock.Advance(Poll);
        var result = await waiting;
        Assert.Equal(EmulatorLifecycleState.Failed, result.Health!.State);
        Assert.Equal(EmulatorReadinessCode.DeviceMismatch, result.Diagnostics[^1].Code);
        Assert.DoesNotContain(_h.Adb.Calls, c => c.Contains("shell", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_port_that_is_in_use_is_refused()
    {
        _h.Environment.ListeningPorts.Add(5561);

        var result = await _h.Processes.StartAsync(new EmulatorLaunchOptions("crosslab_a", ConsolePort: 5560), CancellationToken.None);

        Assert.Equal(EmulatorErrorCode.PortInUse, Assert.Single(result.Diagnostics).Code);
        Assert.Empty(_h.Launcher.Started);
    }

    [Fact]
    public async Task Disposal_ends_waits_and_monitors_without_stopping_emulators()
    {
        var ready = await _h.StartReadyAsync("crosslab_a");
        var booting = await _h.StartAsync("crosslab_b");
        var waiting = WaitAsync(booting);
        await _h.Clock.WaitForTimerAsync(Poll);

        await _h.Readiness.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));

        Assert.False((await waiting).IsReady);
        Assert.True(_h.Readiness.MonitorOf(ready.InstanceId).IsCompletedSuccessfully);
        Assert.Equal(0, _h.Clock.ActiveTimers);
        Assert.All(_h.Launcher.Started, p => Assert.False(p.Terminated));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => WaitAsync(ready));
        await _h.Readiness.DisposeAsync();
    }

    [Fact]
    public async Task Diagnostics_do_not_reveal_host_paths()
    {
        var instance = await _h.StartAsync();
        _h.Adb.Override = _ => new CommandResult(1, string.Empty, "cannot read /home/alice/.android/adbkey or /home/alice/android-sdk/x");
        var waiting = WaitAsync(instance);
        await _h.Clock.WaitForTimerAsync(Poll);

        var diagnostic = _h.Health(instance).Diagnostics[^1];
        Assert.Equal("cannot read <home>/.android/adbkey or <sdk>/x", diagnostic.Detail);
        Assert.Equal(EmulatorReadinessHarness.Now, diagnostic.At);

        await _h.Readiness.DisposeAsync();
        await waiting;
    }

    [Theory]
    [InlineData(EmulatorLifecycleState.Starting, EmulatorLifecycleState.Ready, false)]
    [InlineData(EmulatorLifecycleState.WaitingForDevice, EmulatorLifecycleState.Ready, false)]
    [InlineData(EmulatorLifecycleState.Booting, EmulatorLifecycleState.Ready, true)]
    [InlineData(EmulatorLifecycleState.Booting, EmulatorLifecycleState.Unhealthy, false)]
    [InlineData(EmulatorLifecycleState.Ready, EmulatorLifecycleState.TimedOut, false)]
    [InlineData(EmulatorLifecycleState.Unhealthy, EmulatorLifecycleState.Ready, true)]
    [InlineData(EmulatorLifecycleState.Stopping, EmulatorLifecycleState.Ready, false)]
    [InlineData(EmulatorLifecycleState.Failed, EmulatorLifecycleState.Ready, false)]
    [InlineData(EmulatorLifecycleState.TimedOut, EmulatorLifecycleState.Booting, false)]
    public void Lifecycle_allows_only_defined_moves(EmulatorLifecycleState from, EmulatorLifecycleState to, bool allowed) =>
        Assert.Equal(allowed, EmulatorLifecycle.CanMove(from, to));

    [Fact]
    public void Stopped_is_final() =>
        Assert.All(Enum.GetValues<EmulatorLifecycleState>(), s => Assert.False(EmulatorLifecycle.CanMove(EmulatorLifecycleState.Stopped, s)));

    [Theory]
    [InlineData(180, 10, 30, true)]
    [InlineData(29, 10, 30, false)]
    [InlineData(901, 10, 30, false)]
    [InlineData(180, 0, 30, false)]
    [InlineData(180, 61, 30, false)]
    [InlineData(180, 10, 4, false)]
    [InlineData(180, 10, 301, false)]
    public void Timeout_settings_are_validated(int boot, int adb, int health, bool valid)
    {
        var options = new AndroidOptions
        {
            EmulatorBootTimeoutSeconds = boot,
            AdbCommandTimeoutSeconds = adb,
            HealthCheckIntervalSeconds = health,
        };

        Assert.Equal(valid, Validator.TryValidateObject(options, new ValidationContext(options), null, validateAllProperties: true));
    }

    private Task<EmulatorReadinessResult> WaitAsync(EmulatorInstance instance) =>
        _h.Readiness.WaitForReadyAsync(instance.InstanceId, CancellationToken.None);

    private (EmulatorLifecycleState, AndroidDeviceState) StateOf(EmulatorInstance instance) =>
        (_h.Health(instance).State, _h.Health(instance).DeviceState);

    private async Task StepAsync(
        EmulatorInstance instance, FakeDevice device, EmulatorLifecycleState state, AndroidDeviceState deviceState, EmulatorReadinessCode code)
    {
        _h.Adb.Devices[EmulatorReadinessHarness.SerialOf(instance)] = device;
        _h.Clock.Advance(Poll);
        await AssertProblemAsync(instance, state, deviceState, code);
    }

    private async Task AssertProblemAsync(
        EmulatorInstance instance, EmulatorLifecycleState state, AndroidDeviceState deviceState, EmulatorReadinessCode code)
    {
        await _h.Clock.WaitForTimerAsync(Poll);
        var health = _h.Health(instance);
        Assert.Equal((state, deviceState, code), (health.State, health.DeviceState, health.Diagnostics[^1].Code));
        Assert.True(health.Diagnostics[^1].IsTransient);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 2000 && !condition(); attempt++)
        {
            await Task.Delay(5);
        }

        Assert.True(condition());
    }
}
