using CrossLab.NodeAgent.Runtime;

namespace CrossLab.NodeAgent.Android;

public interface IProcessRunner
{
    /// <summary>Reported as <see cref="CommandResult.ExitCode"/> when the executable could not be started.</summary>
    const int NotStartedExitCode = -1;

    /// <summary>Reported as <see cref="CommandResult.ExitCode"/> when the process was killed after its timeout.</summary>
    const int TimedOutExitCode = -2;

    /// <param name="environment">Extra variables for the child process, added to the inherited ones.</param>
    Task<CommandResult> RunAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string>? environment,
        TimeSpan timeout,
        CancellationToken cancellationToken);

    Task<CommandResult> RunAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        CancellationToken cancellationToken) =>
        RunAsync(fileName, arguments, null, timeout, cancellationToken);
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
