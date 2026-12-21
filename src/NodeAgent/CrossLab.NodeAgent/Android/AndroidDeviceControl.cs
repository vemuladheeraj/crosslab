using System.ComponentModel;
using System.Globalization;
using System.Text.RegularExpressions;
using CrossLab.Contracts.Sessions;
using CrossLab.NodeAgent.Runtime;
using Microsoft.Extensions.Options;

namespace CrossLab.NodeAgent.Android;

public interface IAndroidDeviceControl
{
    /// <summary>Makes a freshly started test image draw apps, so live views, screenshots and recordings show them.</summary>
    Task PrepareAsync(string adbSerial, CancellationToken cancellationToken);

    Task<AndroidDeviceInfoDto?> GetInfoAsync(string adbSerial, CancellationToken cancellationToken);

    Task<AndroidDeviceSettingsResultDto> ApplyAsync(string adbSerial, AndroidDeviceSettingsRequest request, CancellationToken cancellationToken);

    /// <returns>The screen's element tree as XML.</returns>
    Task<string?> GetUiHierarchyAsync(Guid sessionId, string adbSerial, CancellationToken cancellationToken);
}

/// <summary>Device state that testers inspect or simulate. Every command is fixed here; clients only supply checked values.</summary>
public sealed partial class AndroidDeviceControl(
    IAndroidHostEnvironment environment,
    IProcessRunner runner,
    IAppiumSessionService appiumSessions,
    IHttpClientFactory clients,
    IOptions<AndroidOptions> options) : IAndroidDeviceControl
{
    private const int MaxHierarchyCharacters = 4 * 1024 * 1024;
    private const string HierarchyPath = "/data/local/tmp/crosslab_ui.xml";

    private const string InfoCommand = """
        echo "model=$(getprop ro.product.model)"; echo "version=$(getprop ro.build.version.release)";
        echo "api=$(getprop ro.build.version.sdk)"; echo "abi=$(getprop ro.product.cpu.abi)";
        echo "traits=$(getprop ro.build.characteristics)"; echo "zone=$(getprop persist.sys.timezone)";
        echo "locale=$(getprop persist.sys.locale)"; echo "defaultLocale=$(getprop ro.product.locale)";
        echo "density=$(wm density | tail -n 1)"; echo "airplane=$(settings get global airplane_mode_on)";
        echo "battery=$(dumpsys battery | grep -m 1 ' level:')";
        echo "focus=$(dumpsys activity activities 2>/dev/null | grep -m 1 -i topResumedActivity)";
        echo "display=$(dumpsys window displays 2>/dev/null | grep -m 1 -o 'cur=[0-9]*x[0-9]*')";
        echo "rotation=$(dumpsys window displays 2>/dev/null | grep -m 1 -o 'ROTATION_[0-9]*')";
        pm list packages -3
        """;

    private readonly AndroidSdkLocator _locator = new(environment, runner, options.Value);
    private readonly TimeSpan _timeout = TimeSpan.FromSeconds(Math.Clamp(options.Value.AdbCommandTimeoutSeconds, 1, 60));

    public async Task PrepareAsync(string adbSerial, CancellationToken cancellationToken)
    {
        if (options.Value.DrawAppsOnTestImages)
        {
            // Automated Test Device images ship with app drawing off. On other images this is already the default.
            await AdbAsync(adbSerial, cancellationToken, "shell", "setprop", "debug.hwui.drawing_enabled", "1").ConfigureAwait(false);
        }
    }

    public async Task<AndroidDeviceInfoDto?> GetInfoAsync(string adbSerial, CancellationToken cancellationToken)
    {
        var result = await AdbAsync(adbSerial, cancellationToken, "shell", InfoCommand.ReplaceLineEndings(" ")).ConfigureAwait(false);
        return result.Output.Contains("model=", StringComparison.Ordinal) ? ParseInfo(result.Output) : null;
    }

    internal static AndroidDeviceInfoDto ParseInfo(string output)
    {
        var lines = output.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        string? Value(string key) =>
            lines.FirstOrDefault(l => l.StartsWith(key + "=", StringComparison.Ordinal)) is { } line
            && line[(key.Length + 1)..].Trim() is { Length: > 0 } value ? value : null;
        int Number(string key) => Value(key) is { } value && TrailingNumber().Match(value) is { Success: true } match
            ? int.Parse(match.Value, CultureInfo.InvariantCulture) : 0;

        var size = DisplaySize().Match(Value("display") ?? string.Empty);
        return new AndroidDeviceInfoDto(
            Value("model"),
            Value("version"),
            Value("api"),
            Value("abi"),
            size.Success ? int.Parse(size.Groups[1].Value, CultureInfo.InvariantCulture) : 0,
            size.Success ? int.Parse(size.Groups[2].Value, CultureInfo.InvariantCulture) : 0,
            Number("density"),
            Number("rotation") / 90,
            (Value("traits") ?? string.Empty).Split(',').Contains("tv", StringComparer.Ordinal),
            Value("airplane") == "1",
            Value("zone"),
            Value("locale") ?? Value("defaultLocale"),
            Value("battery") is null ? null : Number("battery"),
            Component().Match(Value("focus") ?? string.Empty) is { Success: true } focus ? focus.Value : null,
            [.. lines.Where(l => l.StartsWith("package:", StringComparison.Ordinal)).Select(l => l["package:".Length..]).Order(StringComparer.Ordinal)]);
    }

    public async Task<AndroidDeviceSettingsResultDto> ApplyAsync(
        string adbSerial, AndroidDeviceSettingsRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (AndroidDeviceSettings.Validate(request) is { } problem)
        {
            return new AndroidDeviceSettingsResultDto(false, problem);
        }

        if (request.Rotation is { } rotation
            && !(await AdbAsync(adbSerial, cancellationToken, "shell", AndroidInput.RotationCommand(rotation)).ConfigureAwait(false)).Succeeded)
        {
            return Failed("rotation");
        }

        if (request.NetworkProfile is { } network
            && !await SetNetworkAsync(adbSerial, NetworkProfiles.Find(network), cancellationToken).ConfigureAwait(false))
        {
            return Failed("network profile");
        }

        if (request is { Latitude: { } latitude, Longitude: { } longitude }
            && !await ConsoleAsync(
                adbSerial, cancellationToken, "geo", "fix", Coordinate(longitude), Coordinate(latitude)).ConfigureAwait(false))
        {
            return Failed("location");
        }

        if (request.TimeZone is { } zone)
        {
            await AdbAsync(adbSerial, cancellationToken, "shell", "cmd", "alarm", "set-timezone", zone).ConfigureAwait(false);

            // Android answers an unknown zone with success and falls back to UTC.
            var current = await AdbAsync(adbSerial, cancellationToken, "shell", "getprop", "persist.sys.timezone").ConfigureAwait(false);
            if (current.Output.Trim() != zone)
            {
                return Failed("time zone");
            }
        }

        if (request is { Locale: { } locale, PackageName: { } package })
        {
            var set = await AdbAsync(
                adbSerial, cancellationToken, "shell", "cmd", "locale", "set-app-locales", package, "--locales", locale).ConfigureAwait(false);
            var current = await AdbAsync(
                adbSerial, cancellationToken, "shell", "cmd", "locale", "get-app-locales", package).ConfigureAwait(false);
            if (!set.Succeeded || !current.Output.Contains($"[{locale}]", StringComparison.OrdinalIgnoreCase))
            {
                return Failed("app language");
            }
        }

        return new AndroidDeviceSettingsResultDto(true, "Device updated.");
    }

    public async Task<string?> GetUiHierarchyAsync(Guid sessionId, string adbSerial, CancellationToken cancellationToken)
    {
        // Only one client may use Android's automation service. While an Appium session holds it, ask Appium.
        if (appiumSessions.FindLive(sessionId) is { } live)
        {
            try
            {
                using var http = clients.CreateClient("appium-evidence");
                using var response = await http.GetAsync(
                    new Uri(appiumSessions.ServerUri, $"session/{Uri.EscapeDataString(live.AppiumSessionId)}/source"), cancellationToken).ConfigureAwait(false);
                using var body = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
                return response.IsSuccessStatusCode ? Bounded(body.RootElement.GetProperty("value").GetString()) : null;
            }
            catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException or KeyNotFoundException
                || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
            {
                return null;
            }
        }

        var dump = await AdbAsync(
            adbSerial, cancellationToken, "shell",
            $"uiautomator dump {HierarchyPath} >/dev/null 2>&1 && cat {HierarchyPath}; rm -f {HierarchyPath}").ConfigureAwait(false);
        return dump.Output.Contains("<hierarchy", StringComparison.Ordinal) ? Bounded(dump.Output) : null;
    }

    private static string? Bounded(string? xml) => xml is { Length: <= MaxHierarchyCharacters } ? xml : null;

    private async Task<bool> SetNetworkAsync(string serial, NetworkProfile? profile, CancellationToken cancellationToken)
    {
        var offline = profile is { Offline: true };
        var airplane = await AdbAsync(
            serial, cancellationToken, "shell", "cmd", "connectivity", "airplane-mode", offline ? "enable" : "disable").ConfigureAwait(false);
        if (!airplane.Succeeded || offline)
        {
            return airplane.Succeeded;
        }

        return await ConsoleAsync(serial, cancellationToken, "network", "speed", profile?.EmulatorSpeed ?? "full").ConfigureAwait(false)
            && await ConsoleAsync(
                serial, cancellationToken, "network", "delay",
                profile?.LatencyMs.ToString(CultureInfo.InvariantCulture) ?? "none").ConfigureAwait(false);
    }

    /// <summary>Sends one emulator console command through ADB. The console itself is never reachable from outside.</summary>
    private async Task<bool> ConsoleAsync(string serial, CancellationToken cancellationToken, params string[] command)
    {
        var result = await AdbAsync(serial, cancellationToken, ["emu", .. command]).ConfigureAwait(false);
        return result.Succeeded && !result.Output.Contains("KO", StringComparison.Ordinal);
    }

    private async Task<CommandResult> AdbAsync(string serial, CancellationToken cancellationToken, params string[] arguments)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serial);
        if (await _locator.ResolveExecutableAsync(
                _locator.ResolveSdkRoot(), "platform-tools", "adb", _timeout, cancellationToken).ConfigureAwait(false) is not { } adb)
        {
            return new CommandResult(IProcessRunner.NotStartedExitCode, string.Empty, "ADB was not found.");
        }

        try
        {
            return await runner.RunAsync(adb, ["-s", serial, .. arguments], _timeout, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or Win32Exception)
        {
            return new CommandResult(IProcessRunner.NotStartedExitCode, string.Empty, ex.Message);
        }
    }

    private static AndroidDeviceSettingsResultDto Failed(string setting) =>
        new(false, $"The emulator did not accept the {setting}. This Android version may not support it.");

    private static string Coordinate(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);

    [GeneratedRegex(@"cur=(\d{1,5})x(\d{1,5})")]
    internal static partial Regex DisplaySize();

    [GeneratedRegex(@"\d{1,6}\z")]
    private static partial Regex TrailingNumber();

    [GeneratedRegex(@"[A-Za-z][\w.]*/[\w.$]+")]
    private static partial Regex Component();
}
