using System.ComponentModel;
using System.Globalization;
using CrossLab.NodeAgent.Runtime;
using Microsoft.Extensions.Options;

namespace CrossLab.NodeAgent.Android;

/// <summary>The outcome of asking ADB about one emulator.</summary>
/// <param name="Problem">Null if everything that was checked is fine.</param>
public sealed record AndroidDeviceCheck(
    AndroidDeviceState DeviceState,
    EmulatorReadinessCode? Problem = null,
    string Message = "",
    string? Detail = null,
    bool IsTransient = true)
{
    public bool Passed => Problem is null;
}

/// <summary>Read-only ADB queries. Every device command names its serial, so no other device is ever addressed.</summary>
public interface IAndroidDeviceService
{
    /// <summary>Whether ADB lists the device as online. One ADB command.</summary>
    Task<AndroidDeviceCheck> CheckOnlineAsync(string serial, CancellationToken cancellationToken);

    /// <summary>Whether the device is online, runs the expected AVD, and Android accepts commands.</summary>
    Task<AndroidDeviceCheck> CheckReadyAsync(string serial, string avdName, CancellationToken cancellationToken);
}

public sealed class AndroidDeviceService : IAndroidDeviceService
{
    private readonly IAndroidHostEnvironment _environment;
    private readonly IProcessRunner _runner;
    private readonly AndroidSdkLocator _locator;
    private readonly AndroidPathRedactor _redactor;
    private readonly TimeSpan _commandTimeout;

    public AndroidDeviceService(IAndroidHostEnvironment environment, IProcessRunner runner, IOptions<AndroidOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _environment = environment;
        _runner = runner;
        _locator = new AndroidSdkLocator(environment, runner, options.Value);
        _redactor = new AndroidPathRedactor(_locator, environment);
        _commandTimeout = TimeSpan.FromSeconds(Math.Clamp(options.Value.AdbCommandTimeoutSeconds, 1, 60));
    }

    public async Task<AndroidDeviceCheck> CheckOnlineAsync(string serial, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serial);
        return await ResolveAdbAsync(cancellationToken).ConfigureAwait(false) is { } adb
            ? await CheckOnlineAsync(adb, serial, cancellationToken).ConfigureAwait(false)
            : AdbNotFound();
    }

    public async Task<AndroidDeviceCheck> CheckReadyAsync(string serial, string avdName, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serial);
        ArgumentException.ThrowIfNullOrWhiteSpace(avdName);
        if (await ResolveAdbAsync(cancellationToken).ConfigureAwait(false) is not { } adb)
        {
            return AdbNotFound();
        }

        var online = await CheckOnlineAsync(adb, serial, cancellationToken).ConfigureAwait(false);
        if (!online.Passed)
        {
            return online;
        }

        return await CheckIdentityAsync(adb, serial, avdName, cancellationToken).ConfigureAwait(false)
            ?? await CheckShellAsync(
                adb, serial, ["getprop", "sys.boot_completed"], output => output == "1",
                EmulatorReadinessCode.BootIncomplete, "Android is still booting.", cancellationToken).ConfigureAwait(false)
            ?? await CheckShellAsync(
                adb, serial, ["pm", "path", "android"], output => output.StartsWith("package:", StringComparison.Ordinal),
                EmulatorReadinessCode.PackageManagerUnavailable, "The package manager is not responding.", cancellationToken).ConfigureAwait(false)

            // Both need an answer from the service itself, not just its registration.
            ?? await CheckShellAsync(
                adb, serial, ["am", "get-current-user"],
                output => int.TryParse(output, NumberStyles.None, CultureInfo.InvariantCulture, out _),
                EmulatorReadinessCode.SystemServiceUnavailable, "The activity service is not responding.", cancellationToken).ConfigureAwait(false)
            ?? await CheckShellAsync(
                adb, serial, ["wm", "size"], output => output.Contains("size:", StringComparison.Ordinal),
                EmulatorReadinessCode.SystemServiceUnavailable, "The window service is not responding.", cancellationToken).ConfigureAwait(false)
            ?? online;
    }

    private static AndroidDeviceCheck AdbNotFound() => new(
        AndroidDeviceState.CommandFailed, EmulatorReadinessCode.AdbNotFound,
        "ADB was not found. Install the SDK 'platform-tools' package.", IsTransient: false);

    private async Task<AndroidDeviceCheck> CheckOnlineAsync(string adb, string serial, CancellationToken cancellationToken)
    {
        var result = await RunAsync(adb, ["devices"], cancellationToken).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            return CommandFailure(result, AndroidDeviceState.CommandFailed);
        }

        return FindState(result.Output, serial) switch
        {
            null => new AndroidDeviceCheck(
                AndroidDeviceState.NotRegistered, EmulatorReadinessCode.DeviceNotRegistered, "ADB does not list the emulator."),
            "device" => new AndroidDeviceCheck(AndroidDeviceState.Online),
            "unauthorized" => new AndroidDeviceCheck(
                AndroidDeviceState.Unauthorized, EmulatorReadinessCode.DeviceUnauthorized,
                "The emulator has not authorized this host's ADB key."),

            // Also "authorizing", "connecting" and similar short-lived states: listed, but not usable.
            _ => new AndroidDeviceCheck(
                AndroidDeviceState.Offline, EmulatorReadinessCode.DeviceOffline, "ADB lists the emulator as offline."),
        };
    }

    /// <returns>Null if the emulator behind the serial runs the expected AVD.</returns>
    private async Task<AndroidDeviceCheck?> CheckIdentityAsync(
        string adb, string serial, string avdName, CancellationToken cancellationToken)
    {
        var result = await RunAsync(adb, ["-s", serial, "emu", "avd", "name"], cancellationToken).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            return CommandFailure(result, AndroidDeviceState.Online);
        }

        // The console answers with the name and then "OK", or with "KO: reason".
        var lines = Lines(result.Output);
        if (lines.Length == 0 || lines[0] == "OK" || lines[0].StartsWith("KO", StringComparison.Ordinal))
        {
            return Waiting(EmulatorReadinessCode.AdbCommandFailed, "The emulator did not report its AVD name.", result);
        }

        var comparison = _environment.IsWindows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return string.Equals(lines[0], avdName, comparison)
            ? null
            : new AndroidDeviceCheck(
                AndroidDeviceState.Online, EmulatorReadinessCode.DeviceMismatch,
                $"{serial} belongs to an emulator that CrossLab did not launch.", IsTransient: false);
    }

    /// <returns>Null if the output is as expected.</returns>
    private async Task<AndroidDeviceCheck?> CheckShellAsync(
        string adb,
        string serial,
        string[] command,
        Func<string, bool> isExpected,
        EmulatorReadinessCode code,
        string message,
        CancellationToken cancellationToken)
    {
        var result = await RunAsync(adb, ["-s", serial, "shell", .. command], cancellationToken).ConfigureAwait(false);
        if (result.ExitCode is IProcessRunner.TimedOutExitCode or IProcessRunner.NotStartedExitCode)
        {
            return CommandFailure(result, AndroidDeviceState.Online);
        }

        return result.Succeeded && isExpected(result.Output.Trim()) ? null : Waiting(code, message, result);
    }

    private Task<string?> ResolveAdbAsync(CancellationToken cancellationToken) =>
        _locator.ResolveExecutableAsync(_locator.ResolveSdkRoot(), "platform-tools", "adb", _commandTimeout, cancellationToken);

    private async Task<CommandResult> RunAsync(string adb, string[] arguments, CancellationToken cancellationToken)
    {
        try
        {
            return await _runner.RunAsync(adb, arguments, _commandTimeout, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or Win32Exception)
        {
            return new CommandResult(IProcessRunner.NotStartedExitCode, string.Empty, ex.Message);
        }
    }

    private AndroidDeviceCheck CommandFailure(CommandResult result, AndroidDeviceState state) =>
        result.ExitCode == IProcessRunner.TimedOutExitCode
            ? new AndroidDeviceCheck(state, EmulatorReadinessCode.AdbCommandTimedOut, "An ADB command timed out.")
            : new AndroidDeviceCheck(state, EmulatorReadinessCode.AdbCommandFailed, "An ADB command failed.", Detail(result));

    private AndroidDeviceCheck Waiting(EmulatorReadinessCode code, string message, CommandResult result) =>
        new(AndroidDeviceState.Online, code, message, Detail(result));

    private string? Detail(CommandResult result) =>
        _redactor.Redact(string.IsNullOrWhiteSpace(result.Error) ? result.Output : result.Error);

    private static string? FindState(string output, string serial) =>
        Lines(output)
            .Select(line => line.Split(['\t', ' '], 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .FirstOrDefault(parts => parts.Length == 2 && parts[0] == serial)?[1];

    private static string[] Lines(string output) =>
        output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
