using System.ComponentModel;
using CrossLab.NodeAgent.Android;
using CrossLab.NodeAgent.Runtime;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CrossLab.UnitTests;

public sealed class EmulatorProcessServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 15, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Successful_launch_tracks_managed_avd_process_and_env()
    {
        var env = CreateEnvironment(isWindows: false);
        var avds = new FakeAvdService(new AvdProfile("crosslab_pixel8", AvdOwnership.CrossLab, AvdProfileState.Ready));
        var launcher = new FakeLauncher();
        var store = new MemoryProcessStore();
        using var service = CreateService(env, avds, launcher, store);

        var result = await service.StartAsync(
            new EmulatorLaunchOptions(
                "crosslab_pixel8",
                DisplayMode: EmulatorDisplayMode.Headless,
                ConsolePort: 5554,
                CpuCores: 4,
                MemoryMb: 4096,
                ScreenWidth: 1080,
                ScreenHeight: 2400,
                ScreenDensity: 420,
                GraphicsMode: EmulatorGraphicsMode.SwiftShaderIndirect,
                SnapshotMode: EmulatorSnapshotMode.NoSnapshot,
                Network: new EmulatorNetworkConfig(Delay: "lte", Speed: "full", HttpProxy: "http://127.0.0.1:8888", DnsServer: "1.1.1.1"),
                AdditionalArgs: ["-no-boot-anim"]),
            CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Empty(result.Diagnostics);
        var instance = result.Instance!;
        Assert.Equal(EmulatorProcessState.Running, instance.State);
        Assert.Equal(AvdOwnership.CrossLab, instance.AvdOwnership);
        Assert.Equal(EmulatorProcessOwnership.CrossLabLaunched, instance.ProcessOwnership);
        Assert.Equal(4242, instance.ProcessId);
        Assert.Equal(5554, instance.ConsolePort);

        var call = Assert.Single(launcher.Calls);
        Assert.Contains("-avd", call.Arguments);
        Assert.Contains("crosslab_pixel8", call.Arguments);
        Assert.Contains("-port", call.Arguments);
        Assert.Contains("5554", call.Arguments);
        Assert.Contains("-no-window", call.Arguments);
        Assert.Contains("-no-audio", call.Arguments);
        Assert.Contains("-cores", call.Arguments);
        Assert.Contains("4", call.Arguments);
        Assert.Contains("-memory", call.Arguments);
        Assert.Contains("4096", call.Arguments);
        Assert.Contains("-skin", call.Arguments);
        Assert.Contains("1080x2400", call.Arguments);
        Assert.Contains("-dpi-device", call.Arguments);
        Assert.Contains("420", call.Arguments);
        Assert.Contains("swiftshader_indirect", call.Arguments);
        Assert.Contains("-no-snapshot", call.Arguments);
        Assert.Contains("-no-boot-anim", call.Arguments);
        Assert.Equal("/opt/android-sdk", call.Environment["ANDROID_SDK_ROOT"]);
        Assert.Equal("/home/dev/.android/avd", call.Environment["ANDROID_AVD_HOME"]);
        Assert.Single(store.Records);
    }

    [Fact]
    public async Task User_owned_avd_launched_by_crosslab_can_be_stopped_without_touching_external_processes()
    {
        var env = CreateEnvironment(isWindows: true);
        var avds = new FakeAvdService(new AvdProfile("My_Pixel", AvdOwnership.User, AvdProfileState.Ready));
        var launcher = new FakeLauncher();
        var store = new MemoryProcessStore();
        using var service = CreateService(env, avds, launcher, store);

        var started = await service.StartAsync(new EmulatorLaunchOptions("My_Pixel", DisplayMode: EmulatorDisplayMode.Visible), CancellationToken.None);
        Assert.True(started.Succeeded);
        Assert.Equal(AvdOwnership.User, started.Instance!.AvdOwnership);
        Assert.Equal(EmulatorProcessOwnership.CrossLabLaunched, started.Instance.ProcessOwnership);
        Assert.DoesNotContain("-no-window", Assert.Single(launcher.Calls).Arguments);

        var stopped = await service.StopAsync(started.Instance.InstanceId, CancellationToken.None);
        Assert.True(stopped.Stopped);
        Assert.Equal(EmulatorProcessState.Stopped, stopped.Instance!.State);
        Assert.True(launcher.LastProcess!.Terminated);
        Assert.Empty(store.Records);
    }

    [Fact]
    public async Task Stop_refuses_unknown_external_and_mismatched_pid_start_time()
    {
        var env = CreateEnvironment(isWindows: false);
        var avds = new FakeAvdService(
            new AvdProfile("User_Avd", AvdOwnership.User, AvdProfileState.Ready),
            new AvdProfile("Other_Avd", AvdOwnership.User, AvdProfileState.Ready));
        var externalId = Guid.NewGuid();
        var store = new MemoryProcessStore();
        store.Records.Add(new EmulatorProcessRecord(
            externalId, "User_Avd", AvdOwnership.User, EmulatorProcessOwnership.CrossLabLaunched, 9999, Now.AddMinutes(-10), 5554, Now.AddMinutes(-10)));
        var launcher = new FakeLauncher();
        using var service = CreateService(env, avds, launcher, store);

        var unknown = await service.StopAsync(Guid.NewGuid(), CancellationToken.None);
        Assert.False(unknown.Stopped);
        Assert.Equal(EmulatorErrorCode.NotFound, Assert.Single(unknown.Diagnostics).Code);

        // Persisted record from before restart has no live process handle -> treated as external.
        var external = await service.StopAsync(externalId, CancellationToken.None);
        Assert.False(external.Stopped);
        Assert.Equal(EmulatorErrorCode.ExternalProcessNotOwned, Assert.Single(external.Diagnostics).Code);

        // Until recovery has dealt with the old process, its AVD may still be in use.
        var blocked = await service.StartAsync(new EmulatorLaunchOptions("User_Avd"), CancellationToken.None);
        Assert.Equal(EmulatorErrorCode.AlreadyRunning, Assert.Single(blocked.Diagnostics).Code);

        // Launch a process whose start time drifts/changes (simulating PID reuse).
        var started = await service.StartAsync(new EmulatorLaunchOptions("Other_Avd"), CancellationToken.None);
        Assert.True(started.Succeeded);
        launcher.LastProcess!.StartTimeUtc = Now.AddHours(3);

        var mismatched = await service.StopAsync(started.Instance!.InstanceId, CancellationToken.None);
        Assert.False(mismatched.Stopped);
        Assert.Equal(EmulatorErrorCode.OwnershipMismatch, Assert.Single(mismatched.Diagnostics).Code);
        Assert.False(launcher.LastProcess.Terminated);
    }

    [Fact]
    public async Task Missing_emulator_executable_fails_cleanly()
    {
        var env = CreateEnvironment(isWindows: false, includeEmulator: false);
        var avds = new FakeAvdService(new AvdProfile("crosslab_pixel8", AvdOwnership.CrossLab, AvdProfileState.Ready));
        using var service = CreateService(env, avds, new FakeLauncher(), new MemoryProcessStore());

        var result = await service.StartAsync(new EmulatorLaunchOptions("crosslab_pixel8"), CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(EmulatorErrorCode.EmulatorNotFound, Assert.Single(result.Diagnostics).Code);
    }

    [Theory]
    [InlineData(false, AvdProfileState.Ready, EmulatorErrorCode.AvdNotFound)]
    [InlineData(true, AvdProfileState.SystemImageMissing, EmulatorErrorCode.AvdNotReady)]
    [InlineData(true, AvdProfileState.Invalid, EmulatorErrorCode.AvdNotReady)]
    public async Task Invalid_or_missing_avd_is_rejected_before_launch(
        bool exists, AvdProfileState state, EmulatorErrorCode expected)
    {
        var env = CreateEnvironment(isWindows: false);
        var avds = exists
            ? new FakeAvdService(new AvdProfile("crosslab_pixel8", AvdOwnership.CrossLab, state, Problem: "bad avd"))
            : new FakeAvdService();
        var launcher = new FakeLauncher();
        using var service = CreateService(env, avds, launcher, new MemoryProcessStore());

        var result = await service.StartAsync(new EmulatorLaunchOptions("crosslab_pixel8"), CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(expected, Assert.Single(result.Diagnostics).Code);
        Assert.Empty(launcher.Calls);
    }

    [Fact]
    public async Task Duplicate_launch_of_same_avd_is_prevented()
    {
        var env = CreateEnvironment(isWindows: false);
        var avds = new FakeAvdService(new AvdProfile("crosslab_pixel8", AvdOwnership.CrossLab, AvdProfileState.Ready));
        var launcher = new FakeLauncher();
        using var service = CreateService(env, avds, launcher, new MemoryProcessStore());

        var first = await service.StartAsync(new EmulatorLaunchOptions("crosslab_pixel8"), CancellationToken.None);
        var second = await service.StartAsync(new EmulatorLaunchOptions("crosslab_pixel8"), CancellationToken.None);

        Assert.True(first.Succeeded);
        Assert.False(second.Succeeded);
        Assert.Equal(EmulatorErrorCode.AlreadyRunning, Assert.Single(second.Diagnostics).Code);
        Assert.Single(launcher.Calls);
    }

    [Fact]
    public async Task Early_process_exit_reports_failure_with_redacted_diagnostics()
    {
        var env = CreateEnvironment(isWindows: true);
        var avds = new FakeAvdService(new AvdProfile("crosslab_pixel8", AvdOwnership.CrossLab, AvdProfileState.Ready));
        var launcher = new FakeLauncher
        {
            ProcessFactory = () => new FakeProcess(4242, Now)
            {
                HasExited = true,
                ExitCode = 1,
                Stderr = { @"ERROR: cannot open C:/Users/alice/AppData/Local/Android/Sdk/missing" },
            },
        };
        using var service = CreateService(env, avds, launcher, new MemoryProcessStore());

        var result = await service.StartAsync(new EmulatorLaunchOptions("crosslab_pixel8"), CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(EmulatorProcessState.Failed, result.Instance!.State);
        var diag = Assert.Single(result.Diagnostics);
        Assert.Equal(EmulatorErrorCode.ProcessExitedEarly, diag.Code);
        Assert.Contains("<sdk>", diag.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("alice", diag.Detail, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Unexpected_runtime_exit_marks_crashed_and_removes_active_record()
    {
        var env = CreateEnvironment(isWindows: false);
        var avds = new FakeAvdService(new AvdProfile("crosslab_pixel8", AvdOwnership.CrossLab, AvdProfileState.Ready));
        var launcher = new FakeLauncher();
        var store = new MemoryProcessStore();
        using var service = CreateService(env, avds, launcher, store);

        var started = await service.StartAsync(new EmulatorLaunchOptions("crosslab_pixel8"), CancellationToken.None);
        Assert.True(started.Succeeded);

        launcher.LastProcess!.SimulateExit(exitCode: 139);

        var snapshot = service.Find(started.Instance!.InstanceId)!;
        Assert.Equal(EmulatorProcessState.Crashed, snapshot.State);
        Assert.Equal(139, snapshot.ExitCode);
        Assert.Empty(store.Records);
    }

    [Fact]
    public async Task Startup_cancellation_terminates_only_the_launched_process()
    {
        var env = CreateEnvironment(isWindows: false);
        var avds = new FakeAvdService(new AvdProfile("crosslab_pixel8", AvdOwnership.CrossLab, AvdProfileState.Ready));
        var launcher = new FakeLauncher();
        var store = new MemoryProcessStore();
        var options = new AndroidOptions { EmulatorStartupStabilityMs = 5000, EmulatorStartupTimeoutSeconds = 30 };
        using var service = CreateService(env, avds, launcher, store, options);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.StartAsync(new EmulatorLaunchOptions("crosslab_pixel8"), cts.Token));

        Assert.True(launcher.LastProcess!.Terminated);
        Assert.Empty(store.Records);
    }

    [Fact]
    public async Task Launcher_failure_returns_process_start_failed()
    {
        var env = CreateEnvironment(isWindows: false);
        var avds = new FakeAvdService(new AvdProfile("crosslab_pixel8", AvdOwnership.CrossLab, AvdProfileState.Ready));
        var launcher = new FakeLauncher { StartException = new Win32Exception("Access denied") };
        using var service = CreateService(env, avds, launcher, new MemoryProcessStore());

        var result = await service.StartAsync(new EmulatorLaunchOptions("crosslab_pixel8"), CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(EmulatorErrorCode.ProcessStartFailed, Assert.Single(result.Diagnostics).Code);
    }

    [Fact]
    public void Argument_builder_rejects_invalid_resources_ports_and_dangerous_additional_args()
    {
        var env = CreateEnvironment(isWindows: false);
        var bad = new EmulatorLaunchOptions(
            AvdName: "crosslab_pixel8",
            ConsolePort: 5555,
            CpuCores: 99,
            MemoryMb: 128,
            ScreenWidth: 1080,
            ScreenHeight: null,
            ScreenDensity: 50,
            Network: new EmulatorNetworkConfig(Delay: "warp", HttpProxy: "ftp://bad", DnsServer: "not-an-ip"),
            AdditionalArgs: ["-grpc", "8554", "-wipe-data", "-qemu"]);

        var (args, errors) = EmulatorArgumentBuilder.ValidateAndBuild(bad, env);

        Assert.Empty(args);
        Assert.True(errors.Count >= 9);
        Assert.Contains(errors, e => e.Code == EmulatorErrorCode.UnsupportedOption && e.Message.Contains("-grpc", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Code == EmulatorErrorCode.UnsupportedOption && e.Message.Contains("-wipe-data", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Code == EmulatorErrorCode.UnsupportedOption && e.Message.Contains("-qemu", StringComparison.Ordinal));
    }

    private static EmulatorProcessService CreateService(
        IAndroidHostEnvironment env,
        IAvdProfileService avds,
        IEmulatorProcessLauncher launcher,
        IEmulatorProcessStore store,
        AndroidOptions? options = null) =>
        new(
            env,
            new FakeRunner(),
            avds,
            launcher,
            store,
            Options.Create(options ?? new AndroidOptions { EmulatorStartupStabilityMs = 0 }),
            new ManualTimeProvider(Now),
            NullLogger<EmulatorProcessService>.Instance);

    private static FakeHostEnvironment CreateEnvironment(bool isWindows, bool includeEmulator = true)
    {
        var sdkRoot = isWindows ? @"C:\Users\alice\AppData\Local\Android\Sdk" : "/opt/android-sdk";
        var avdHome = isWindows ? @"C:\Users\alice\.android\avd" : "/home/dev/.android/avd";
        var env = new FakeHostEnvironment { IsWindows = isWindows, IsLinux = !isWindows };
        env.Variables["ANDROID_SDK_ROOT"] = sdkRoot;
        env.Variables["ANDROID_AVD_HOME"] = avdHome;
        env.Variables[isWindows ? "USERPROFILE" : "HOME"] = isWindows ? @"C:\Users\alice" : "/home/dev";
        env.Directories.Add(sdkRoot);
        if (includeEmulator)
        {
            env.Files.Add(Path.Combine(sdkRoot, "emulator", isWindows ? "emulator.exe" : "emulator"));
        }

        return env;
    }

    private sealed class FakeRunner : IProcessRunner
    {
        public Task<CommandResult> RunAsync(
            string fileName,
            IReadOnlyList<string> arguments,
            IReadOnlyDictionary<string, string>? environment,
            TimeSpan timeout,
            CancellationToken cancellationToken) =>
            Task.FromResult(new CommandResult(1, string.Empty, "not found"));
    }

    private sealed class FakeAvdService(params AvdProfile[] profiles) : IAvdProfileService
    {
        public IReadOnlyList<AvdDeviceProfile> DeviceProfiles => [];
        public AvdInventory GetInventory(CancellationToken cancellationToken) => new(profiles, []);
        public IReadOnlyList<AndroidSystemImage> GetSystemImages(CancellationToken cancellationToken) => [];
        public IReadOnlyList<AvdDiagnostic> Validate(CreateAvdRequest request, CancellationToken cancellationToken) => [];
        public Task<AvdCreationResult> CreateAsync(CreateAvdRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(new AvdCreationResult(null, []));
    }

    private sealed record LaunchCall(string Executable, IReadOnlyList<string> Arguments, IReadOnlyDictionary<string, string> Environment);

    private sealed class FakeLauncher : IEmulatorProcessLauncher
    {
        public List<LaunchCall> Calls { get; } = [];
        public FakeProcess? LastProcess { get; private set; }
        public Func<FakeProcess> ProcessFactory { get; set; } = () => new FakeProcess(4242, Now);
        public Exception? StartException { get; set; }

        public IEmulatorProcess Start(
            string executablePath,
            IReadOnlyList<string> arguments,
            IReadOnlyDictionary<string, string> environment,
            int maxLogLines)
        {
            Calls.Add(new LaunchCall(executablePath, arguments, environment));
            if (StartException is not null)
            {
                throw StartException;
            }

            LastProcess = ProcessFactory();
            return LastProcess;
        }
    }

    private sealed class FakeProcess(int pid, DateTimeOffset startTime) : IEmulatorProcess
    {
        public int ProcessId { get; } = pid;
        public DateTimeOffset? StartTimeUtc { get; set; } = startTime;
        public bool HasExited { get; set; }
        public int? ExitCode { get; set; }
        public bool Terminated { get; private set; }
        public List<string> Stdout { get; } = [];
        public List<string> Stderr { get; } = [];
        public event EventHandler? Exited;

        public IReadOnlyList<string> ReadStdout() => Stdout;
        public IReadOnlyList<string> ReadStderr() => Stderr;
        public Task WaitForExitAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task TerminateAsync(TimeSpan gracePeriod)
        {
            Terminated = true;
            HasExited = true;
            ExitCode ??= 0;
            return Task.CompletedTask;
        }

        public void SimulateExit(int exitCode)
        {
            HasExited = true;
            ExitCode = exitCode;
            Exited?.Invoke(this, EventArgs.Empty);
        }

        public void Dispose()
        {
        }
    }

    private sealed class MemoryProcessStore : IEmulatorProcessStore
    {
        public List<EmulatorProcessRecord> Records { get; } = [];
        public IReadOnlyList<EmulatorProcessRecord> Load() => [.. Records];
        public void Save(IReadOnlyList<EmulatorProcessRecord> records)
        {
            Records.Clear();
            Records.AddRange(records);
        }
    }

    private sealed class FakeHostEnvironment : IAndroidHostEnvironment
    {
        public bool IsWindows { get; set; }
        public bool IsLinux { get; set; } = true;
        public bool IsMacOS { get; set; }
        public string OperatingSystem => "Test OS";
        public string Architecture => "X64";
        public int CpuCount => 8;
        public long TotalMemoryMb => 16384;
        public Dictionary<string, string?> Variables { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> Directories { get; } = new(StringComparer.Ordinal);
        public HashSet<string> Files { get; } = new(StringComparer.Ordinal);

        public long? GetAvailableDiskMb(string? path) => 50000;
        public string? GetEnvironmentVariable(string name) => Variables.GetValueOrDefault(name);
        public bool FileExists(string path) => Files.Contains(path);
        public bool DirectoryExists(string path) => Directories.Contains(path);
        public bool CanOpenReadWrite(string path) => false;
        public IReadOnlyList<string> GetDirectories(string path) => [];
        public IReadOnlyList<string> GetFiles(string path, string searchPattern) => [];
        public Task<bool> ProbeTcpAsync(string host, int port, TimeSpan timeout, CancellationToken cancellationToken) => Task.FromResult(false);
    }
}
