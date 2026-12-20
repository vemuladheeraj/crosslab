using System.ComponentModel;
using System.Diagnostics;

namespace CrossLab.NodeAgent.Android;

/// <summary>Long-running emulator process handle (distinct from run-to-exit <see cref="IProcessRunner"/>).</summary>
public interface IEmulatorProcess : IDisposable
{
    int ProcessId { get; }

    DateTimeOffset? StartTimeUtc { get; }

    bool HasExited { get; }

    int? ExitCode { get; }

    event EventHandler? Exited;

    IReadOnlyList<string> ReadStdout();

    IReadOnlyList<string> ReadStderr();

    Task WaitForExitAsync(CancellationToken cancellationToken);

    Task TerminateAsync(TimeSpan gracePeriod);
}

public interface IEmulatorProcessLauncher
{
    /// <summary>Starts the emulator executable directly (no shell) with <c>ArgumentList</c>.</summary>
    IEmulatorProcess Start(
        string executablePath,
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string> environment,
        int maxLogLines);
}

/// <summary>Persists metadata of CrossLab-launched emulator processes so PID reuse is never mistaken for ownership.</summary>
public interface IEmulatorProcessStore
{
    IReadOnlyList<EmulatorProcessRecord> Load();

    void Save(IReadOnlyList<EmulatorProcessRecord> records);
}

internal sealed class EmulatorLogBuffer(int maxLines)
{
    private const int MaxLineLength = 512;
    private readonly Lock _sync = new();
    private readonly Queue<string> _lines = new();
    private readonly int _maxLines = Math.Max(1, maxLines);

    public void Add(string? line)
    {
        if (string.IsNullOrEmpty(line))
        {
            return;
        }

        var clipped = line.Length <= MaxLineLength ? line : line[..MaxLineLength];
        lock (_sync)
        {
            if (_lines.Count >= _maxLines)
            {
                _lines.Dequeue();
            }

            _lines.Enqueue(clipped);
        }
    }

    public IReadOnlyList<string> Snapshot()
    {
        lock (_sync)
        {
            return [.. _lines];
        }
    }
}

public sealed class EmulatorProcessLauncher : IEmulatorProcessLauncher
{
    public IEmulatorProcess Start(
        string executablePath,
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string> environment,
        int maxLogLines)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(environment);

        var start = new ProcessStartInfo(executablePath)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in arguments)
        {
            start.ArgumentList.Add(arg);
        }

        foreach (var (name, value) in environment)
        {
            start.Environment[name] = value;
        }

        var process = Process.Start(start)
            ?? throw new InvalidOperationException("Could not start the Android emulator process.");

        // Never block waiting on stdin.
        process.StandardInput.Close();
        return new RealEmulatorProcess(process, maxLogLines);
    }

    private sealed class RealEmulatorProcess : IEmulatorProcess
    {
        private readonly Process _process;
        private readonly EmulatorLogBuffer _stdout;
        private readonly EmulatorLogBuffer _stderr;

        public RealEmulatorProcess(Process process, int maxLogLines)
        {
            _process = process;
            _stdout = new EmulatorLogBuffer(maxLogLines);
            _stderr = new EmulatorLogBuffer(maxLogLines);
            _process.EnableRaisingEvents = true;
            _process.OutputDataReceived += (_, e) => _stdout.Add(e.Data);
            _process.ErrorDataReceived += (_, e) => _stderr.Add(e.Data);
            _process.Exited += (_, _) => Exited?.Invoke(this, EventArgs.Empty);
            _process.BeginOutputReadLine();
            _process.BeginErrorReadLine();

            ProcessId = _process.Id;
            StartTimeUtc = TryReadStartTimeUtc(_process);
        }

        public int ProcessId { get; }

        public DateTimeOffset? StartTimeUtc { get; }

        public bool HasExited
        {
            get
            {
                try
                {
                    return _process.HasExited;
                }
                catch (InvalidOperationException)
                {
                    return true;
                }
            }
        }

        public int? ExitCode
        {
            get
            {
                try
                {
                    return _process.HasExited ? _process.ExitCode : null;
                }
                catch (InvalidOperationException)
                {
                    return null;
                }
            }
        }

        public event EventHandler? Exited;

        public IReadOnlyList<string> ReadStdout() => _stdout.Snapshot();

        public IReadOnlyList<string> ReadStderr() => _stderr.Snapshot();

        public Task WaitForExitAsync(CancellationToken cancellationToken) => _process.WaitForExitAsync(cancellationToken);

        public async Task TerminateAsync(TimeSpan gracePeriod)
        {
            try
            {
                if (!_process.HasExited)
                {
                    _process.Kill(entireProcessTree: true);
                }

                using var grace = new CancellationTokenSource(gracePeriod);
                await _process.WaitForExitAsync(grace.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or AggregateException or OperationCanceledException)
            {
                // Process already exited or did not terminate within the grace period.
            }
        }

        public void Dispose() => _process.Dispose();

        private static DateTimeOffset? TryReadStartTimeUtc(Process process)
        {
            try
            {
                return new DateTimeOffset(process.StartTime.ToUniversalTime(), TimeSpan.Zero);
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
            {
                return null;
            }
        }
    }
}
