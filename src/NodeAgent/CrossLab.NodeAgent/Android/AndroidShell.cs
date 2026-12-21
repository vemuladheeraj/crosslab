using System.ComponentModel;
using System.Diagnostics;

namespace CrossLab.NodeAgent.Android;

/// <summary>
/// One open <c>adb shell</c>. Starting ADB for every touch would add its start-up time to each of them.
/// Not safe for concurrent use.
/// </summary>
internal sealed class AndroidShell(string adb, string serial) : IAsyncDisposable
{
    private const string Marker = "crosslab-done";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(12);
    private Process? _process;

    /// <returns>The output, or null if the device did not answer. The next call starts a new shell.</returns>
    public async Task<string?> RunAsync(string command, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);
        try
        {
            _process ??= AdbProcess.Start(adb, ["-s", serial, "shell"], redirectInput: true);
            await _process.StandardInput.WriteAsync($"{command}; echo {Marker}\n".AsMemory(), timeout.Token).ConfigureAwait(false);
            await _process.StandardInput.FlushAsync(timeout.Token).ConfigureAwait(false);
            var output = new List<string>();
            while (await _process.StandardOutput.ReadLineAsync(timeout.Token).ConfigureAwait(false) is { } line)
            {
                if (line.TrimEnd().EndsWith(Marker, StringComparison.Ordinal))
                {
                    return string.Join('\n', output);
                }

                if (output.Count < 200)
                {
                    output.Add(line);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or Win32Exception
            || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
        }

        await DisposeAsync().ConfigureAwait(false);
        return null;
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _process, null) is { } process)
        {
            await AdbProcess.StopAsync(process).ConfigureAwait(false);
        }
    }
}

internal static class AdbProcess
{
    public static Process Start(string adb, IEnumerable<string> arguments, bool redirectInput = false)
    {
        var start = new ProcessStartInfo(adb)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = redirectInput,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        var process = Process.Start(start) ?? throw new InvalidOperationException("ADB did not start.");

        // An error pipe that nobody reads would block ADB once it is full.
        process.ErrorDataReceived += static (_, _) => { };
        process.BeginErrorReadLine();
        return process;
    }

    public static async Task StopAsync(Process process)
    {
        try
        {
            process.Kill();
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or TimeoutException or NotSupportedException)
        {
        }
        finally
        {
            process.Dispose();
        }
    }
}
