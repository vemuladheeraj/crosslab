using CrossLab.NodeAgent.Android;
using CrossLab.NodeAgent.Runtime;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CrossLab.UnitTests;

public sealed class AndroidHostDiscoveryTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Full_successful_discovery_on_windows_marks_ready_and_emits_no_paths()
    {
        var sdkRoot = Path.Combine("C:", "Users", "alice", "AppData", "Local", "Android", "Sdk");
        var env = CreateWindowsEnvironment(sdkRoot, adbServerReachable: true);
        var runner = new FakeProcessRunner(cmd =>
        {
            if (cmd.Arguments is ["-version"])
            {
                return new CommandResult(0, "Android emulator version 35.2.10.0 (build_id 123456)", string.Empty);
            }

            if (cmd.Arguments is ["-list-avds"])
            {
                return new CommandResult(0, "Pixel_8_API_35\nINFO | extra line\nPixel_7_API_34\n", string.Empty);
            }

            if (cmd.Arguments is ["-accel-check"])
            {
                return new CommandResult(0, "accel:\n0\nWHPX(10.0.26200) is installed and usable.\naccel", string.Empty);
            }

            return new CommandResult(1, string.Empty, "not expected");
        });

        var report = await CreateService(env, runner).DiscoverAsync(CancellationToken.None);

        Assert.Equal(AndroidCapabilityState.Available, report.Sdk.State);
        Assert.Equal(AndroidCapabilityState.Available, report.Adb.State);
        Assert.Equal(AndroidCapabilityState.Available, report.AdbServer.State);
        Assert.Equal(AndroidCapabilityState.Available, report.Emulator.State);
        Assert.Equal("35.2.10.0", report.EmulatorVersion);
        Assert.Equal(AndroidCapabilityState.Available, report.Platforms.State);
        Assert.Equal(["android-35"], report.PlatformIds);
        Assert.Equal(AndroidCapabilityState.Available, report.SystemImages.State);
        Assert.Equal(["android-35;google_apis;x86_64"], report.SystemImageIds);
        Assert.Equal(AndroidCapabilityState.Available, report.Avds.State);
        Assert.Equal(["Pixel_7_API_34", "Pixel_8_API_35"], report.AvdNames);
        Assert.Equal(AndroidCapabilityState.Available, report.Virtualization.State);
        Assert.Equal(VirtualizationStatus.Usable, report.VirtualizationStatus);
        Assert.Equal("WHPX", report.Hypervisor);
        Assert.True(report.IsRuntimeAvailable);
        Assert.True(report.IsReadyForAndroidSessions);

        // Passive TCP check only: never invokes adb executable.
        Assert.DoesNotContain(runner.Calls, c => c.FileName.Contains("adb", StringComparison.OrdinalIgnoreCase));

        var tags = report.ToCapabilityTags();
        Assert.Contains("android:runtime:available", tags);
        Assert.Contains("android:ready", tags);
        Assert.DoesNotContain(tags, t => t.Contains("alice", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(tags, t => t.Contains("AppData", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(tags, t => t.Contains(Path.DirectorySeparatorChar));
    }

    [Fact]
    public async Task Missing_sdk_reports_unavailable_without_throwing()
    {
        var env = new FakeHostEnvironment { IsLinux = true, Architecture = "X64" };
        var runner = new FakeProcessRunner(_ => new CommandResult(1, string.Empty, "not found"));

        var report = await CreateService(env, runner).DiscoverAsync(CancellationToken.None);

        Assert.Equal(AndroidCapabilityState.Unavailable, report.Sdk.State);
        Assert.Equal(AndroidCapabilityState.Unavailable, report.Adb.State);
        Assert.Equal(AndroidCapabilityState.Unavailable, report.Emulator.State);
        Assert.Equal(AndroidCapabilityState.Unavailable, report.Platforms.State);
        Assert.Equal(AndroidCapabilityState.Unavailable, report.SystemImages.State);
        Assert.Equal(AndroidCapabilityState.Unavailable, report.Avds.State);
        Assert.Equal(AndroidCapabilityState.Unavailable, report.AdbServer.State);
        Assert.Equal(AndroidCapabilityState.Unavailable, report.Virtualization.State);
        Assert.False(report.IsRuntimeAvailable);
        Assert.False(report.IsReadyForAndroidSessions);
    }

    [Fact]
    public async Task Missing_adb_marks_runtime_unavailable_even_when_sdk_and_emulator_exist()
    {
        var sdkRoot = Path.Combine("/opt", "android-sdk");
        var env = CreateLinuxEnvironment(sdkRoot, includeAdb: false, includeEmulator: true, includeSystemImages: true);
        var runner = new FakeProcessRunner(cmd => cmd.Arguments switch
        {
            ["-version"] => new CommandResult(0, "Android emulator version 35.1.0", string.Empty),
            ["-list-avds"] => new CommandResult(0, string.Empty, string.Empty),
            ["-accel-check"] => new CommandResult(0, "KVM (version 12) is installed and usable.", string.Empty),
            _ => new CommandResult(1, string.Empty, "not found"),
        });

        var report = await CreateService(env, runner).DiscoverAsync(CancellationToken.None);

        Assert.Equal(AndroidCapabilityState.Available, report.Sdk.State);
        Assert.Equal(AndroidCapabilityState.Unavailable, report.Adb.State);
        Assert.Equal(AndroidCapabilityState.Available, report.Emulator.State);
        Assert.False(report.IsRuntimeAvailable);
        Assert.False(report.IsReadyForAndroidSessions);
    }

    [Fact]
    public async Task Missing_emulator_marks_runtime_unavailable_and_keeps_other_checks()
    {
        var sdkRoot = Path.Combine("/opt", "android-sdk");
        var env = CreateLinuxEnvironment(sdkRoot, includeAdb: true, includeEmulator: false, includeSystemImages: true, kvmExists: true, kvmAccessible: true);
        var runner = new FakeProcessRunner(_ => new CommandResult(1, string.Empty, "not found"));

        var report = await CreateService(env, runner).DiscoverAsync(CancellationToken.None);

        Assert.Equal(AndroidCapabilityState.Available, report.Sdk.State);
        Assert.Equal(AndroidCapabilityState.Available, report.Adb.State);
        Assert.Equal(AndroidCapabilityState.Unavailable, report.Emulator.State);
        Assert.Equal(AndroidCapabilityState.Available, report.SystemImages.State);
        Assert.False(report.IsEmulatorInstalled);
        Assert.False(report.IsRuntimeAvailable);
        // /dev/kvm exists and opens, but usability is NOT assumed without accel-check.
        Assert.Equal(AndroidCapabilityState.Unknown, report.Virtualization.State);
        Assert.Equal(VirtualizationStatus.DetectedUnverified, report.VirtualizationStatus);
    }

    [Fact]
    public async Task No_system_images_blocks_ready_flag()
    {
        var sdkRoot = Path.Combine("/opt", "android-sdk");
        var env = CreateLinuxEnvironment(sdkRoot, includeAdb: true, includeEmulator: true, includeSystemImages: false);
        var runner = new FakeProcessRunner(cmd => cmd.Arguments switch
        {
            ["-version"] => new CommandResult(0, "Android emulator version 35.1.0", string.Empty),
            ["-list-avds"] => new CommandResult(0, string.Empty, string.Empty),
            ["-accel-check"] => new CommandResult(0, "KVM (version 12) is installed and usable.", string.Empty),
            _ => new CommandResult(1, string.Empty, string.Empty),
        });

        var report = await CreateService(env, runner).DiscoverAsync(CancellationToken.None);

        Assert.True(report.IsRuntimeAvailable);
        Assert.Equal(AndroidCapabilityState.Unavailable, report.SystemImages.State);
        Assert.Empty(report.SystemImageIds);
        Assert.False(report.IsReadyForAndroidSessions);
        Assert.DoesNotContain("android:ready", report.ToCapabilityTags());
    }

    [Fact]
    public async Task No_existing_avds_reports_unavailable_without_affecting_readiness()
    {
        var sdkRoot = Path.Combine("/opt", "android-sdk");
        var env = CreateLinuxEnvironment(sdkRoot, includeAdb: true, includeEmulator: true, includeSystemImages: true);
        var runner = new FakeProcessRunner(cmd => cmd.Arguments switch
        {
            ["-version"] => new CommandResult(0, "Android emulator version 35.2.0", string.Empty),
            ["-list-avds"] => new CommandResult(0, string.Empty, string.Empty),
            ["-accel-check"] => new CommandResult(0, "KVM (version 12) is installed and usable.", string.Empty),
            _ => new CommandResult(1, string.Empty, string.Empty),
        });

        var report = await CreateService(env, runner).DiscoverAsync(CancellationToken.None);

        Assert.Equal(AndroidCapabilityState.Unavailable, report.Avds.State);
        Assert.Empty(report.AvdNames);
        Assert.True(report.IsReadyForAndroidSessions);
    }

    [Theory]
    [InlineData("KVM device (/dev/kvm) does not exist or is not accessible.", AndroidCapabilityState.Unavailable, VirtualizationStatus.DetectedNotUsable)]
    [InlineData("CPU does not support VT-x or SVM.", AndroidCapabilityState.Unsupported, VirtualizationStatus.Unsupported)]
    [InlineData("HAXM is not installed.", AndroidCapabilityState.Unavailable, VirtualizationStatus.DetectedNotUsable)]
    public async Task Virtualization_unavailable_or_unsupported_blocks_ready(
        string accelOutput, AndroidCapabilityState expectedState, VirtualizationStatus expectedStatus)
    {
        var sdkRoot = Path.Combine("/opt", "android-sdk");
        var env = CreateLinuxEnvironment(sdkRoot, includeAdb: true, includeEmulator: true, includeSystemImages: true);
        var runner = new FakeProcessRunner(cmd => cmd.Arguments switch
        {
            ["-version"] => new CommandResult(0, "Android emulator version 35.2.0", string.Empty),
            ["-list-avds"] => new CommandResult(0, string.Empty, string.Empty),
            ["-accel-check"] => new CommandResult(1, accelOutput, string.Empty),
            _ => new CommandResult(1, string.Empty, string.Empty),
        });

        var report = await CreateService(env, runner).DiscoverAsync(CancellationToken.None);

        Assert.Equal(expectedState, report.Virtualization.State);
        Assert.Equal(expectedStatus, report.VirtualizationStatus);
        Assert.False(report.IsVirtualizationSupported);
        Assert.False(report.IsReadyForAndroidSessions);
    }

    [Fact]
    public async Task Partial_discovery_failures_preserve_remaining_results()
    {
        var sdkRoot = Path.Combine("/opt", "android-sdk");
        var env = CreateLinuxEnvironment(sdkRoot, includeAdb: true, includeEmulator: true, includeSystemImages: true, kvmExists: true, kvmAccessible: false);
        var runner = new FakeProcessRunner(cmd =>
        {
            if (cmd.Arguments is ["-version"])
            {
                throw new IOException("corrupt emulator binary");
            }

            if (cmd.Arguments is ["-list-avds"])
            {
                throw new InvalidOperationException("list failed");
            }

            if (cmd.Arguments is ["-accel-check"])
            {
                throw new IOException("accel check failed");
            }

            return new CommandResult(1, string.Empty, string.Empty);
        });

        var report = await CreateService(env, runner).DiscoverAsync(CancellationToken.None);

        Assert.Equal(AndroidCapabilityState.Available, report.Sdk.State);
        Assert.Equal(AndroidCapabilityState.Available, report.Adb.State);
        Assert.Equal(AndroidCapabilityState.Available, report.Emulator.State);
        Assert.Null(report.EmulatorVersion);
        Assert.Equal(AndroidCapabilityState.Available, report.Platforms.State);
        Assert.Equal(AndroidCapabilityState.Available, report.SystemImages.State);
        Assert.Equal(AndroidCapabilityState.Unavailable, report.Virtualization.State);
        Assert.Equal(VirtualizationStatus.DetectedNotUsable, report.VirtualizationStatus);
        Assert.False(report.IsReadyForAndroidSessions);
    }

    [Fact]
    public async Task Cancellation_propagates_cleanly()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var env = new FakeHostEnvironment { IsLinux = true };
        var runner = new FakeProcessRunner(_ => new CommandResult(0, string.Empty, string.Empty));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CreateService(env, runner).DiscoverAsync(cts.Token));
    }

    [Theory]
    [InlineData(null, "127.0.0.1", 5037)]
    [InlineData("", "127.0.0.1", 5037)]
    [InlineData("tcp:127.0.0.1:5040", "127.0.0.1", 5040)]
    [InlineData("tcp:5041", "127.0.0.1", 5041)]
    [InlineData("127.0.0.1:5038", "127.0.0.1", 5038)]
    public void Adb_socket_parsing_supports_default_and_custom_sockets(string? raw, string expectedHost, int expectedPort)
    {
        var (host, port) = AndroidHostDiscoveryService.ParseAdbSocket(raw);
        Assert.Equal(expectedHost, host);
        Assert.Equal(expectedPort, port);
    }

    [Fact]
    public async Task Android_capabilities_respects_disabled_option()
    {
        var env = new FakeHostEnvironment { IsLinux = true };
        var runner = new FakeProcessRunner(_ => throw new InvalidOperationException("should not run"));
        var options = Options.Create(new AndroidOptions { Enabled = false });
        var service = CreateService(env, runner, options);
        var holder = new AndroidCapabilities(service, options, NullLogger<AndroidCapabilities>.Instance);

        await holder.RefreshAsync(CancellationToken.None);

        Assert.Null(holder.CurrentReport);
        Assert.Empty(holder.CurrentTags);
        Assert.Empty(runner.Calls);
    }

    private static AndroidHostDiscoveryService CreateService(
        IAndroidHostEnvironment env, IProcessRunner runner, IOptions<AndroidOptions>? options = null) =>
        new(env, runner, options ?? Options.Create(new AndroidOptions()), new ManualTimeProvider(Now));

    private static FakeHostEnvironment CreateWindowsEnvironment(string sdkRoot, bool adbServerReachable)
    {
        var env = new FakeHostEnvironment
        {
            IsWindows = true,
            OperatingSystem = "Microsoft Windows 11",
            Architecture = "X64",
            TcpReachable = adbServerReachable,
        };
        env.Env["ANDROID_SDK_ROOT"] = sdkRoot;
        env.Directories.Add(sdkRoot);
        env.Files.Add(Path.Combine(sdkRoot, "platform-tools", "adb.exe"));
        env.Files.Add(Path.Combine(sdkRoot, "emulator", "emulator.exe"));
        var platforms = Path.Combine(sdkRoot, "platforms");
        env.AddChildDirs(platforms, Path.Combine(platforms, "android-35"));
        var imagesRoot = Path.Combine(sdkRoot, "system-images");
        var apiDir = Path.Combine(imagesRoot, "android-35");
        var tagDir = Path.Combine(apiDir, "google_apis");
        var abiDir = Path.Combine(tagDir, "x86_64");
        env.AddChildDirs(imagesRoot, apiDir);
        env.AddChildDirs(apiDir, tagDir);
        env.AddChildDirs(tagDir, abiDir);
        return env;
    }

    private static FakeHostEnvironment CreateLinuxEnvironment(
        string sdkRoot,
        bool includeAdb,
        bool includeEmulator,
        bool includeSystemImages,
        bool kvmExists = false,
        bool kvmAccessible = false)
    {
        var env = new FakeHostEnvironment
        {
            IsLinux = true,
            OperatingSystem = "Ubuntu 24.04",
            Architecture = "X64",
        };
        env.Env["ANDROID_HOME"] = sdkRoot;
        env.Directories.Add(sdkRoot);
        if (includeAdb)
        {
            env.Files.Add(Path.Combine(sdkRoot, "platform-tools", "adb"));
        }

        if (includeEmulator)
        {
            env.Files.Add(Path.Combine(sdkRoot, "emulator", "emulator"));
        }

        var platforms = Path.Combine(sdkRoot, "platforms");
        env.AddChildDirs(platforms, Path.Combine(platforms, "android-35"));

        if (includeSystemImages)
        {
            var imagesRoot = Path.Combine(sdkRoot, "system-images");
            var apiDir = Path.Combine(imagesRoot, "android-35");
            var tagDir = Path.Combine(apiDir, "google_apis");
            var abiDir = Path.Combine(tagDir, "x86_64");
            env.AddChildDirs(imagesRoot, apiDir);
            env.AddChildDirs(apiDir, tagDir);
            env.AddChildDirs(tagDir, abiDir);
        }

        if (kvmExists)
        {
            env.Files.Add("/dev/kvm");
            if (kvmAccessible)
            {
                env.ReadWriteFiles.Add("/dev/kvm");
            }
        }

        return env;
    }

    private sealed record ProcessCall(string FileName, IReadOnlyList<string> Arguments);

    private sealed class FakeProcessRunner(Func<ProcessCall, CommandResult> handler) : IProcessRunner
    {
        public List<ProcessCall> Calls { get; } = [];

        public Task<CommandResult> RunAsync(
            string fileName,
            IReadOnlyList<string> arguments,
            IReadOnlyDictionary<string, string>? environment,
            TimeSpan timeout,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var call = new ProcessCall(fileName, arguments);
            Calls.Add(call);
            return Task.FromResult(handler(call));
        }
    }

    private sealed class FakeHostEnvironment : IAndroidHostEnvironment
    {
        public bool IsWindows { get; set; }
        public bool IsLinux { get; set; }
        public bool IsMacOS { get; set; }
        public string OperatingSystem { get; set; } = "Linux";
        public string Architecture { get; set; } = "X64";
        public int CpuCount { get; set; } = 8;
        public long TotalMemoryMb { get; set; } = 16384;
        public long? AvailableDiskMb { get; set; } = 50000;
        public bool TcpReachable { get; set; }
        public Dictionary<string, string?> Env { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> Directories { get; } = new(StringComparer.Ordinal);
        public HashSet<string> Files { get; } = new(StringComparer.Ordinal);
        public HashSet<string> ReadWriteFiles { get; } = new(StringComparer.Ordinal);
        private readonly Dictionary<string, List<string>> _childDirs = new(StringComparer.Ordinal);
        private readonly Dictionary<string, List<string>> _childFiles = new(StringComparer.Ordinal);

        public void AddChildDirs(string parent, params string[] children)
        {
            Directories.Add(parent);
            if (!_childDirs.TryGetValue(parent, out var list))
            {
                _childDirs[parent] = list = [];
            }

            foreach (var child in children)
            {
                Directories.Add(child);
                list.Add(child);
            }
        }

        public long? GetAvailableDiskMb(string? path) => AvailableDiskMb;
        public string? GetEnvironmentVariable(string name) => Env.GetValueOrDefault(name);
        public bool FileExists(string path) => Files.Contains(path);
        public bool DirectoryExists(string path) => Directories.Contains(path);
        public bool CanOpenReadWrite(string path) => ReadWriteFiles.Contains(path);
        public IReadOnlyList<string> GetDirectories(string path) => _childDirs.GetValueOrDefault(path) ?? [];
        public IReadOnlyList<string> GetFiles(string path, string searchPattern) => _childFiles.GetValueOrDefault(path) ?? [];
        public Task<bool> ProbeTcpAsync(string host, int port, TimeSpan timeout, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(TcpReachable);
        }
    }
}
