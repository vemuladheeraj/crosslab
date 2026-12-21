using System.ComponentModel;
using System.Diagnostics;
using System.Net.NetworkInformation;

namespace CrossLab.Cli.Setup;

internal sealed record ProcessResult(int ExitCode, string Output, string Error)
{
    public bool Succeeded => ExitCode == 0;
}

/// <summary>What setup needs from the computer it runs on, so that tests can replace it.</summary>
internal interface IMachine
{
    /// <summary>Runs a program without a shell. Exit code -1 means that it is not installed.</summary>
    /// <param name="line">Receives each line of output as it appears, for long commands.</param>
    Task<ProcessResult> RunAsync(string program, IReadOnlyList<string> arguments, string? directory, Action<string>? line, CancellationToken cancellationToken);

    /// <summary>Runs a person's own command in this terminal, with additional variables. -1 means that it does not exist.</summary>
    Task<int> RunHereAsync(string program, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string> variables, CancellationToken cancellationToken);

    bool IsPortFree(int port);

    /// <summary>Null if it cannot be determined.</summary>
    long? FreeDiskMb(string path);
}

internal sealed class LocalMachine : IMachine
{
    public async Task<ProcessResult> RunAsync(
        string program, IReadOnlyList<string> arguments, string? directory, Action<string>? line, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(program)
        {
            WorkingDirectory = directory ?? string.Empty,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = start };
        try
        {
            process.Start();
        }
        catch (Win32Exception)
        {
            return new ProcessResult(-1, string.Empty, $"{program} is not installed or not on the PATH.");
        }

        process.StandardInput.Close();
        var output = ReadAsync(process.StandardOutput, line);
        var error = ReadAsync(process.StandardError, line);
        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        return new ProcessResult(process.ExitCode, await output.ConfigureAwait(false), await error.ConfigureAwait(false));
    }

    public async Task<int> RunHereAsync(
        string program, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string> variables, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(FindProgram(program)) { UseShellExecute = false };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        foreach (var (name, value) in variables)
        {
            start.Environment[name] = value;
        }

        using var process = new Process { StartInfo = start };
        try
        {
            process.Start();
        }
        catch (Win32Exception)
        {
            return -1;
        }

        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        return process.ExitCode;
    }

    private static readonly string[] ProgramExtensions = [".exe", ".cmd", ".bat"];

    /// <summary>Windows finds only .exe files by itself, but npm and mvn are .cmd files.</summary>
    private static string FindProgram(string program)
    {
        if (!OperatingSystem.IsWindows() || Path.HasExtension(program) || program.Contains(Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            return program;
        }

        var folders = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        return folders.SelectMany(f => ProgramExtensions.Select(e => Path.Combine(f.Trim('"'), program + e))).FirstOrDefault(File.Exists) ?? program;
    }

    private static async Task<string> ReadAsync(StreamReader reader, Action<string>? line)
    {
        var all = new System.Text.StringBuilder();
        while (await reader.ReadLineAsync().ConfigureAwait(false) is { } text)
        {
            all.AppendLine(text);
            line?.Invoke(text);
        }

        return all.ToString();
    }

    public bool IsPortFree(int port)
    {
        // Asking for the listeners works without the rights that listening on port 80 needs on Linux.
        if (IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(e => e.Port == port))
        {
            return false;
        }

        if (port < 1024)
        {
            return true;
        }

        // Windows reserves port ranges, for example for Hyper-V. Nothing listens there, yet nobody may.
        try
        {
            using var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, port);
            probe.Start();
            return true;
        }
        catch (System.Net.Sockets.SocketException)
        {
            return false;
        }
    }

    public long? FreeDiskMb(string path)
    {
        try
        {
            var full = Path.GetFullPath(path);
            var drive = DriveInfo.GetDrives()
                .Where(d => full.StartsWith(d.RootDirectory.FullName, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                .MaxBy(d => d.RootDirectory.FullName.Length);
            return drive is null ? null : drive.AvailableFreeSpace / 1024 / 1024;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
