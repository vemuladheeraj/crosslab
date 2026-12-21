using System.Globalization;
using System.Runtime.InteropServices;
using CrossLab.NodeAgent.State;

namespace CrossLab.NodeAgent.Host;

/// <summary>Current load of the whole machine. A value that cannot be read is null and simply not reported.</summary>
public sealed partial class HostUsage(AgentStateStore state)
{
    private (long Idle, long Total)? _lastCpu;

    /// <summary>Processor load since the previous call, so the first call has no answer.</summary>
    public double? CpuPercent()
    {
        var now = ReadCpuTimes();
        var last = _lastCpu;
        _lastCpu = now;
        return now is { } b && last is { } a && b.Total > a.Total
            ? Math.Round(Math.Clamp(100.0 * (1 - ((double)(b.Idle - a.Idle) / (b.Total - a.Total))), 0, 100), 1)
            : null;
    }

    public static long? MemoryUsedMb()
    {
        if (OperatingSystem.IsWindows())
        {
            var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
            return GlobalMemoryStatusEx(ref status) ? (long)((status.TotalPhysical - status.AvailablePhysical) / (1024 * 1024)) : null;
        }

        return OperatingSystem.IsLinux() ? ParseMemoryUsedMb(ReadLines("/proc/meminfo")) : null;
    }

    /// <summary>Free space where the agent keeps its state, which is also where recordings are written.</summary>
    public long? DiskFreeMb()
    {
        try
        {
            // Linux answers only for a path that exists, and a new node has no state yet.
            var directory = new FileInfo(Path.GetFullPath(state.FilePath)).Directory;
            while (directory is { Exists: false, Parent: { } parent })
            {
                directory = parent;
            }

            return directory is null ? null : new DriveInfo(directory.FullName).AvailableFreeSpace / (1024 * 1024);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    internal static (long Idle, long Total)? ParseCpuTimes(IEnumerable<string> procStat)
    {
        var fields = procStat.FirstOrDefault(l => l.StartsWith("cpu ", StringComparison.Ordinal))?
            .Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1)
            .Select(f => long.TryParse(f, NumberStyles.None, CultureInfo.InvariantCulture, out var v) ? v : 0).ToList();

        // user nice system idle iowait irq softirq steal; guest time is already part of user time.
        return fields is { Count: >= 5 } ? (fields[3] + fields[4], fields.Take(8).Sum()) : null;
    }

    internal static long? ParseMemoryUsedMb(IEnumerable<string> memInfo)
    {
        var values = memInfo.Select(l => l.Split([':', ' '], StringSplitOptions.RemoveEmptyEntries))
            .Where(p => p.Length >= 2 && p[0] is "MemTotal" or "MemAvailable")
            .ToDictionary(p => p[0], p => long.Parse(p[1], CultureInfo.InvariantCulture));
        return values.TryGetValue("MemTotal", out var total) && values.TryGetValue("MemAvailable", out var available)
            ? (total - available) / 1024
            : null;
    }

    private static (long Idle, long Total)? ReadCpuTimes()
    {
        if (OperatingSystem.IsWindows())
        {
            // Kernel time includes idle time.
            return GetSystemTimes(out var idle, out var kernel, out var user) ? (idle, kernel + user) : null;
        }

        return OperatingSystem.IsLinux() ? ParseCpuTimes(ReadLines("/proc/stat")) : null;
    }

    private static string[] ReadLines(string path)
    {
        try
        {
            return File.ReadAllLines(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetSystemTimes(out long idle, out long kernel, out long user);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalMemoryStatusEx(ref MemoryStatus status);

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhysical;
        public ulong AvailablePhysical;
        public ulong TotalPageFile;
        public ulong AvailablePageFile;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }
}
