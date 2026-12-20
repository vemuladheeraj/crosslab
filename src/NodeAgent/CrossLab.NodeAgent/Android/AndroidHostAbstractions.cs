using CrossLab.NodeAgent.Runtime;

namespace CrossLab.NodeAgent.Android;

public interface IProcessRunner
{
    Task<CommandResult> RunAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        CancellationToken cancellationToken);
}

public interface IAndroidHostEnvironment
{
    bool IsWindows { get; }

    bool IsLinux { get; }

    bool IsMacOS { get; }

    string OperatingSystem { get; }

    string Architecture { get; }

    int CpuCount { get; }

    long TotalMemoryMb { get; }

    long? GetAvailableDiskMb(string? path);

    string? GetEnvironmentVariable(string name);

    bool FileExists(string path);

    bool DirectoryExists(string path);

    bool CanOpenReadWrite(string path);

    IReadOnlyList<string> GetDirectories(string path);

    IReadOnlyList<string> GetFiles(string path, string searchPattern);

    Task<bool> ProbeTcpAsync(string host, int port, TimeSpan timeout, CancellationToken cancellationToken);
}

public interface IAndroidHostDiscovery
{
    Task<AndroidHostReport> DiscoverAsync(CancellationToken cancellationToken);
}
