using System.Collections.Concurrent;
using CrossLab.NodeAgent.Android;
using CrossLab.NodeAgent.Runtime;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CrossLab.UnitTests;

/// <summary>The real emulator services on top of a scripted ADB, fake processes and a clock that tests move.</summary>
internal sealed class EmulatorReadinessHarness : IAsyncDisposable
{
    public static readonly DateTimeOffset Now = new(2026, 12, 20, 15, 0, 0, TimeSpan.Zero);
    public static readonly TimeSpan BootTimeout = TimeSpan.FromSeconds(180);
    public static readonly TimeSpan HealthInterval = TimeSpan.FromSeconds(30);

    public EmulatorReadinessHarness(
        bool hasAdb = true,
        FakeStore? store = null,
        IHostProcessTable? hostProcesses = null,
        AndroidOptions? settings = null,
        bool hasEmulator = true,
        bool resetStartupStability = true)
    {
        Environment = new FakeEnvironment(hasAdb, hasEmulator);
        Store = store ?? new FakeStore();
        settings ??= new AndroidOptions();
        if (resetStartupStability)
        {
            settings.EmulatorStartupStabilityMs = 0;
        }
        var options = Options.Create(settings);
        Settings = options;
        Processes = new EmulatorProcessService(
            Environment, Adb, Avds, Launcher, Store, options, Clock, NullLogger<EmulatorProcessService>.Instance, hostProcesses);
        Readiness = new EmulatorReadinessService(
            Processes, new AndroidDeviceService(Environment, Adb, options), options, Clock, NullLogger<EmulatorReadinessService>.Instance);
    }

    public TimerClock Clock { get; } = new(Now);

    public ScriptedAdb Adb { get; } = new();

    public FakeEnvironment Environment { get; }

    public FakeLauncher Launcher { get; } = new();

    public FakeAvds Avds { get; } = new();

    public FakeStore Store { get; }

    public IOptions<AndroidOptions> Settings { get; }

    public EmulatorProcessService Processes { get; }

    public EmulatorReadinessService Readiness { get; }

    public async Task<EmulatorInstance> StartAsync(string avdName = "crosslab_a", int? port = null)
    {
        var result = await Processes.StartAsync(new EmulatorLaunchOptions(avdName, ConsolePort: port), CancellationToken.None);
        Assert.True(result.Succeeded);
        return result.Instance!;
    }

    /// <summary>Starts an emulator whose Android is fully booted, and waits for it.</summary>
    public async Task<EmulatorInstance> StartReadyAsync(string avdName = "crosslab_a")
    {
        var others = Clock.CountTimers(HealthInterval);
        var instance = await StartAsync(avdName);
        Adb.Devices[SerialOf(instance)] = FakeDevice.Booted(avdName);
        Assert.True((await Readiness.WaitForReadyAsync(instance.InstanceId, CancellationToken.None)).IsReady);
        await Clock.WaitForTimerAsync(HealthInterval, others + 1); // Its own check, not that of an emulator started before.
        return instance;
    }

    public static string SerialOf(EmulatorInstance instance) => $"emulator-{instance.ConsolePort}";

    public EmulatorHealth Health(EmulatorInstance instance) => Readiness.Find(instance.InstanceId)!;

    /// <summary>Lets one periodic check run and waits until the next one is scheduled.</summary>
    public async Task NextCheckAsync(TimeSpan interval)
    {
        await Clock.WaitForTimerAsync(interval);
        Clock.Advance(interval);
        await Clock.WaitForTimerAsync(interval);
    }

    public async ValueTask DisposeAsync()
    {
        await Readiness.DisposeAsync();
        Processes.Dispose();
    }
}

/// <summary>A clock whose timers fire only when a test advances it.</summary>
internal sealed class TimerClock(DateTimeOffset start) : TimeProvider
{
    private readonly Lock _sync = new();
    private readonly List<Entry> _timers = [];
    private DateTimeOffset _now = start;

    public int ActiveTimers
    {
        get
        {
            lock (_sync)
            {
                return _timers.Count;
            }
        }
    }

    public override DateTimeOffset GetUtcNow()
    {
        lock (_sync)
        {
            return _now;
        }
    }

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => GetUtcNow().Ticks;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var entry = new Entry(this, callback, state);
        entry.Change(dueTime, period);
        return entry;
    }

    public void Advance(TimeSpan by)
    {
        List<Entry> due;
        lock (_sync)
        {
            _now += by;
            due = [.. _timers.Where(t => t.DueAt <= _now).OrderBy(t => t.DueAt)];
            due.ForEach(t => _timers.Remove(t));
        }

        due.ForEach(t => t.Fire());
    }

    /// <summary>Timers of this length that are still to fire.</summary>
    public int CountTimers(TimeSpan length)
    {
        lock (_sync)
        {
            return _timers.Count(t => t.Length == length && t.DueAt > _now);
        }
    }

    /// <summary>Waits until the code under test has scheduled this many timers of this length.</summary>
    public async Task WaitForTimerAsync(TimeSpan length, int count = 1)
    {
        for (var attempt = 0; attempt < 2000; attempt++)
        {
            if (CountTimers(length) >= count)
            {
                return;
            }

            await Task.Delay(5);
        }

        Assert.Fail($"Fewer than {count} timers of {length} were scheduled.");
    }

    private sealed class Entry(TimerClock clock, TimerCallback callback, object? state) : ITimer
    {
        public TimeSpan Length { get; private set; }

        public DateTimeOffset DueAt { get; private set; }

        public void Fire() => callback(state);

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (clock._sync)
            {
                clock._timers.Remove(this);
                if (dueTime != Timeout.InfiniteTimeSpan)
                {
                    Length = dueTime;
                    DueAt = clock._now + dueTime;
                    clock._timers.Add(this);
                }
            }

            return true;
        }

        public void Dispose() => Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>What one device answers.</summary>
internal sealed record FakeDevice(
    string AvdName,
    string State = "device",
    string BootCompleted = "",
    bool PackageManager = false,
    bool ActivityService = false,
    bool WindowService = false)
{
    public static FakeDevice Booted(string avdName) => new(avdName, "device", "1", true, true, true);
}

internal sealed class ScriptedAdb : IProcessRunner
{
    public static readonly CommandResult TimedOut = new(IProcessRunner.TimedOutExitCode, string.Empty, "timed out");

    public ConcurrentDictionary<string, FakeDevice> Devices { get; } = new();

    /// <summary>Every ADB command line, without the executable.</summary>
    public ConcurrentQueue<string> Calls { get; } = new();

    /// <summary>Replaces the answer of the commands it returns a result for.</summary>
    public Func<string, CommandResult?> Override { get; set; } = _ => null;

    /// <summary>While set, commands hang until they are cancelled.</summary>
    public volatile bool Hang;

    public async Task<CommandResult> RunAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string>? environment,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Path.GetFileNameWithoutExtension(fileName) != "adb")
        {
            return new CommandResult(1, string.Empty, "not found");
        }

        Assert.Equal(TimeSpan.FromSeconds(10), timeout);
        var line = string.Join(' ', arguments);
        Calls.Enqueue(line);
        if (Hang)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }

        return Override(line) ?? Answer(arguments);
    }

    private CommandResult Answer(IReadOnlyList<string> arguments)
    {
        if (arguments[0] == "devices")
        {
            var lines = Devices.Select(d => $"{d.Key}\t{d.Value.State}\r\n");
            return Ok($"* daemon started successfully\r\nList of devices attached\r\n{string.Concat(lines)}\r\n");
        }

        Assert.Equal("-s", arguments[0]);
        if (!Devices.TryGetValue(arguments[1], out var device))
        {
            return new CommandResult(1, string.Empty, $"adb: device '{arguments[1]}' not found");
        }

        return string.Join(' ', arguments.Skip(2)) switch
        {
            "emu avd name" => Ok($"{device.AvdName}\r\nOK\r\n"),
            "shell getprop sys.boot_completed" => Ok($"{device.BootCompleted}\n"),
            "shell pm path android" when device.PackageManager => Ok("package:/system/framework/framework-res.apk\n"),
            "shell am get-current-user" when device.ActivityService => Ok("0\n"),
            "shell wm size" when device.WindowService => Ok("Physical size: 1080x2400\n"),
            _ => new CommandResult(20, string.Empty, "cmd: Can't find service"),
        };
    }

    private static CommandResult Ok(string output) => new(0, output, string.Empty);
}

internal sealed class FakeLauncher : IEmulatorProcessLauncher
{
    private int _nextPid = 100;

    public List<FakeEmulatorProcess> Started { get; } = [];

    /// <summary>The arguments of every launch, in order.</summary>
    public List<string> Arguments { get; } = [];

    public Func<int, FakeEmulatorProcess> Create { get; set; } = pid => new FakeEmulatorProcess(pid);

    public IEmulatorProcess Start(
        string executablePath, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string> environment, int maxLogLines)
    {
        var process = Create(_nextPid++);
        Arguments.Add(string.Join(' ', arguments));
        Started.Add(process);
        return process;
    }
}

internal sealed class FakeEmulatorProcess(int pid) : IEmulatorProcess
{
    private int? _exitsAfterQueries;
    private bool _hasExited;

    public event EventHandler? Exited;

    /// <summary>Makes the process end, unannounced, after <see cref="HasExited"/> was read this often.</summary>
    public int? ExitsAfterQueries
    {
        init => _exitsAfterQueries = value;
    }

    public int ProcessId => pid;

    public DateTimeOffset? StartTimeUtc => EmulatorReadinessHarness.Now;

    public bool HasExited => _hasExited || (_exitsAfterQueries is not null && _exitsAfterQueries-- <= 0);

    public int? ExitCode { get; private set; }

    public bool Terminated { get; private set; }

    /// <summary>While set, the process ignores termination.</summary>
    public bool Unkillable { get; set; }

    public IReadOnlyList<string> Output { get; init; } = [];

    public IReadOnlyList<string> ReadStdout() => Output;

    public IReadOnlyList<string> ReadStderr() => [];

    public Task WaitForExitAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task TerminateAsync(TimeSpan gracePeriod)
    {
        Terminated = true;
        if (!Unkillable)
        {
            Exit(-1);
        }

        return Task.CompletedTask;
    }

    public void Exit(int code)
    {
        _hasExited = true;
        ExitCode = code;
        Exited?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
    }
}

internal sealed class FakeEnvironment : IAndroidHostEnvironment
{
    private const string SdkRoot = "/home/alice/android-sdk";
    private readonly HashSet<string> _files;

    public FakeEnvironment(bool hasAdb, bool hasEmulator = true)
    {
        _files = [];
        if (hasEmulator)
        {
            _files.Add(Path.Combine(SdkRoot, "emulator", "emulator"));
        }

        if (hasAdb)
        {
            _files.Add(Path.Combine(SdkRoot, "platform-tools", "adb"));
        }
    }

    /// <summary>Ports other programs on the host listen on.</summary>
    public HashSet<int> ListeningPorts { get; } = [];

    public bool IsWindows => false;

    public bool IsLinux => true;

    public bool IsMacOS => false;

    public string OperatingSystem => "Test OS";

    public string Architecture => "X64";

    public int CpuCount => 8;

    public long TotalMemoryMb => 16384;

    public long? GetAvailableDiskMb(string? path) => null;

    public string? GetEnvironmentVariable(string name) => name switch
    {
        "ANDROID_SDK_ROOT" => SdkRoot,
        "HOME" => "/home/alice",
        _ => null,
    };

    public bool FileExists(string path) => _files.Contains(path);

    public bool DirectoryExists(string path) => path == SdkRoot;

    public bool CanOpenReadWrite(string path) => false;

    public IReadOnlyList<string> GetDirectories(string path) => [];

    public IReadOnlyList<string> GetFiles(string path, string searchPattern) => [];

    public Task<bool> ProbeTcpAsync(string host, int port, TimeSpan timeout, CancellationToken cancellationToken) =>
        Task.FromResult(ListeningPorts.Contains(port));
}

internal sealed class FakeAvds : IAvdProfileService
{
    public IReadOnlyList<AvdDeviceProfile> DeviceProfiles => [];

    public List<AvdProfile> Profiles { get; } =
    [
        new AvdProfile("crosslab_a", AvdOwnership.CrossLab, AvdProfileState.Ready),
        new AvdProfile("crosslab_b", AvdOwnership.CrossLab, AvdProfileState.Ready),
    ];

    public AvdInventory GetInventory(CancellationToken cancellationToken) => new(Profiles, []);

    public IReadOnlyList<AndroidSystemImage> GetSystemImages(CancellationToken cancellationToken) => [];

    public IReadOnlyList<AvdDiagnostic> Validate(CreateAvdRequest request, CancellationToken cancellationToken) => [];

    public Task<AvdCreationResult> CreateAsync(CreateAvdRequest request, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
}

internal sealed class FakeStore : IEmulatorProcessStore
{
    public IReadOnlyList<EmulatorProcessRecord> Records { get; set; } = [];

    public IReadOnlyList<EmulatorProcessRecord> Load() => Records;

    public void Save(IReadOnlyList<EmulatorProcessRecord> records) => Records = records;
}
