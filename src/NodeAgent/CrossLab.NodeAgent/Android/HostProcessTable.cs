using System.ComponentModel;
using System.Diagnostics;

namespace CrossLab.NodeAgent.Android;

/// <summary>A process on this machine that the agent did not necessarily start.</summary>
public interface IHostProcess : IDisposable
{
    string Name { get; }

    DateTimeOffset? StartTimeUtc { get; }

    /// <returns>False if the process was still running after the grace period.</returns>
    Task<bool> KillTreeAsync(TimeSpan gracePeriod);
}

/// <summary>Used only to recover emulators recorded by an earlier run of this agent.</summary>
public interface IHostProcessTable
{
    /// <returns>Null if no process has this id.</returns>
    IHostProcess? Find(int processId);
}

public sealed class HostProcessTable : IHostProcessTable
{
    public IHostProcess? Find(int processId)
    {
        try
        {
            return new HostProcess(Process.GetProcessById(processId));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    private sealed class HostProcess(Process process) : IHostProcess
    {
        public string Name => Read(() => process.ProcessName) ?? string.Empty;

        public DateTimeOffset? StartTimeUtc =>
            Read<DateTimeOffset?>(() => new DateTimeOffset(process.StartTime.ToUniversalTime(), TimeSpan.Zero));

        public async Task<bool> KillTreeAsync(TimeSpan gracePeriod)
        {
            try
            {
                process.Kill(entireProcessTree: true);
                using var grace = new CancellationTokenSource(gracePeriod);
                await process.WaitForExitAsync(grace.Token).ConfigureAwait(false);
                return true;
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or AggregateException or OperationCanceledException)
            {
                return Read(() => (bool?)process.HasExited) == true;
            }
        }

        public void Dispose() => process.Dispose();

        /// <summary>Another user's process, or one that just exited, refuses to be read.</summary>
        private static T? Read<T>(Func<T> read)
        {
            try
            {
                return read();
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
            {
                return default;
            }
        }
    }
}
