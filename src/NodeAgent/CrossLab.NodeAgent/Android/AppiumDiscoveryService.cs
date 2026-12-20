using System.ComponentModel;
using System.Text.Json;
using System.Text.RegularExpressions;
using CrossLab.NodeAgent.Runtime;
using Microsoft.Extensions.Options;

namespace CrossLab.NodeAgent.Android;

/// <summary>
/// Discovers Node.js, npm, Appium, and the UiAutomator2 driver without installing or upgrading anything.
/// Launches JS entrypoints directly through <c>node</c> so no shell or <c>.cmd</c>/<c>.ps1</c> wrapper is ever invoked.
/// </summary>
public sealed partial class AppiumDiscoveryService(
    IAndroidHostEnvironment environment,
    IProcessRunner runner,
    IOptions<AndroidOptions> androidOptions,
    TimeProvider clock) : IAppiumDiscoveryService
{
    private const string UiAutomator2DriverName = "uiautomator2";

    private readonly AndroidOptions _android = androidOptions.Value;

    public async Task<AppiumDiscoveryReport> DiscoverAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var options = _android.Appium;
        var now = clock.GetUtcNow();
        if (!_android.Enabled || !options.Enabled)
        {
            var disabled = new CapabilityCheckResult("appium", AndroidCapabilityState.Unavailable, "Appium management is disabled.");
            return new AppiumDiscoveryReport(
                now,
                Enabled: false,
                disabled,
                null,
                disabled,
                disabled,
                null,
                new AppiumDriverInfo(UiAutomator2DriverName, disabled),
                null);
        }

        if (!environment.IsWindows && !environment.IsLinux)
        {
            var unsupported = new CapabilityCheckResult(
                "appium", AndroidCapabilityState.Unsupported, "Appium management is currently supported on Windows and Linux hosts only.");
            return new AppiumDiscoveryReport(
                now,
                Enabled: true,
                unsupported,
                null,
                unsupported,
                unsupported,
                null,
                new AppiumDriverInfo(UiAutomator2DriverName, unsupported),
                null);
        }

        var timeout = TimeSpan.FromSeconds(Math.Clamp(options.CommandTimeoutSeconds, 1, 120));

        // 1. Node.js
        var nodePath = await FindOnPathAsync("node", timeout, cancellationToken).ConfigureAwait(false);
        string? nodeVersion = null;
        CapabilityCheckResult nodeCheck;
        if (nodePath is null)
        {
            nodeCheck = new CapabilityCheckResult("node", AndroidCapabilityState.Unavailable, "Node.js executable was not found on PATH.");
        }
        else
        {
            var nodeRes = await RunSafeAsync(nodePath, ["--version"], timeout, cancellationToken).ConfigureAwait(false);
            if (!nodeRes.Succeeded)
            {
                nodeCheck = new CapabilityCheckResult(
                    "node", AndroidCapabilityState.Unavailable, "Node.js executable failed to report its version.", Redact(nodeRes));
            }
            else
            {
                nodeVersion = ParseVersion(nodeRes.Output);
                nodeCheck = new CapabilityCheckResult(
                    "node",
                    AndroidCapabilityState.Available,
                    nodeVersion is not null ? $"Node.js {nodeVersion} detected." : "Node.js executable detected.");
            }
        }

        // 2. npm (presence only; never runs .cmd/.ps1 wrappers through a shell)
        var npmPath = await FindOnPathAsync("npm", timeout, cancellationToken).ConfigureAwait(false);
        var npmCheck = npmPath is not null
            ? new CapabilityCheckResult("npm", AndroidCapabilityState.Available, "npm executable detected.")
            : new CapabilityCheckResult("npm", AndroidCapabilityState.Unavailable, "npm executable was not found on PATH.");

        // 3. Appium executable / entrypoint
        var (appiumCheck, launchTarget) = await ResolveAppiumTargetAsync(options, nodePath, timeout, cancellationToken)
            .ConfigureAwait(false);

        string? appiumVersion = null;
        if (launchTarget is not null && appiumCheck.State == AndroidCapabilityState.Available)
        {
            var verRes = await RunSafeAsync(
                launchTarget.FileName, [.. launchTarget.PrefixArguments, "--version"], timeout, cancellationToken)
                .ConfigureAwait(false);
            if (!verRes.Succeeded)
            {
                appiumCheck = new CapabilityCheckResult(
                    "appium",
                    AndroidCapabilityState.Unavailable,
                    "Appium executable did not respond to --version.",
                    Redact(verRes));
                launchTarget = null;
            }
            else
            {
                appiumVersion = ParseVersion(verRes.Output);
                appiumCheck = new CapabilityCheckResult(
                    "appium",
                    AndroidCapabilityState.Available,
                    appiumVersion is not null ? $"Appium {appiumVersion} detected." : "Appium detected.");
            }
        }

        // 4. UiAutomator2 driver
        var driverInfo = launchTarget is not null
            ? await InspectUiAutomator2Async(launchTarget, appiumVersion, timeout, cancellationToken).ConfigureAwait(false)
            : new AppiumDriverInfo(
                UiAutomator2DriverName,
                new CapabilityCheckResult(UiAutomator2DriverName, AndroidCapabilityState.Unavailable, "Appium is unavailable."));

        return new AppiumDiscoveryReport(
            now,
            Enabled: true,
            nodeCheck,
            nodeVersion,
            npmCheck,
            appiumCheck,
            appiumVersion,
            driverInfo,
            launchTarget);
    }

    private async Task<(CapabilityCheckResult Check, AppiumLaunchTarget? Target)> ResolveAppiumTargetAsync(
        AppiumOptions options,
        string? nodePath,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        // Explicit path never falls back silently when missing or invalid.
        if (!string.IsNullOrWhiteSpace(options.AppiumExecutablePath))
        {
            var configured = options.AppiumExecutablePath.Trim();
            if (!environment.FileExists(configured))
            {
                return (
                    new CapabilityCheckResult("appium", AndroidCapabilityState.Unavailable, "Configured AppiumExecutablePath was not found."),
                    null);
            }

            return BuildLaunchTarget(configured, nodePath, "configured");
        }

        // Auto-discovery via PATH first, then standard npm global install locations.
        var pathCandidates = await FindAllOnPathAsync("appium", timeout, cancellationToken).ConfigureAwait(false);
        foreach (var candidate in pathCandidates)
        {
            var (check, target) = BuildLaunchTarget(candidate, nodePath, "path");
            if (target is not null)
            {
                return (check, target);
            }
        }

        foreach (var candidate in StandardGlobalEntrypoints())
        {
            if (environment.FileExists(candidate))
            {
                var (check, target) = BuildLaunchTarget(candidate, nodePath, "npm-global");
                if (target is not null)
                {
                    return (check, target);
                }
            }
        }

        return (
            new CapabilityCheckResult("appium", AndroidCapabilityState.Unavailable, "Appium executable was not found."),
            null);
    }

    private (CapabilityCheckResult Check, AppiumLaunchTarget? Target) BuildLaunchTarget(
        string candidatePath, string? nodePath, string sourceKind)
    {
        var ext = Path.GetExtension(candidatePath);
        if (ext.Equals(".js", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".mjs", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".cjs", StringComparison.OrdinalIgnoreCase))
        {
            return nodePath is null
                ? (new CapabilityCheckResult("appium", AndroidCapabilityState.Unavailable, "Node.js is required to launch the Appium JavaScript entrypoint."), null)
                : (new CapabilityCheckResult("appium", AndroidCapabilityState.Available, "Appium entrypoint resolved."), new AppiumLaunchTarget(nodePath, [candidatePath], sourceKind));
        }

        // On Windows, npm installs .cmd/.ps1 shims alongside node_modules/appium/index.js.
        // Resolve the underlying JS entrypoint so we never invoke a shell wrapper.
        if (environment.IsWindows
            && (ext.Equals(".cmd", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".bat", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".ps1", StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrEmpty(ext)))
        {
            var dir = Path.GetDirectoryName(candidatePath);
            if (dir is not null)
            {
                foreach (var relative in new[]
                {
                    Path.Combine("node_modules", "appium", "index.js"),
                    Path.Combine("node_modules", "appium", "build", "lib", "main.js"),
                })
                {
                    var entry = Path.Combine(dir, relative);
                    if (environment.FileExists(entry))
                    {
                        return nodePath is null
                            ? (new CapabilityCheckResult("appium", AndroidCapabilityState.Unavailable, "Node.js is required to launch Appium."), null)
                            : (new CapabilityCheckResult("appium", AndroidCapabilityState.Available, "Appium entrypoint resolved."), new AppiumLaunchTarget(nodePath, [entry], sourceKind));
                    }
                }
            }

            if (ext.Equals(".exe", StringComparison.OrdinalIgnoreCase))
            {
                return (new CapabilityCheckResult("appium", AndroidCapabilityState.Available, "Appium executable resolved."), new AppiumLaunchTarget(candidatePath, [], sourceKind));
            }

            return (
                new CapabilityCheckResult("appium", AndroidCapabilityState.Unavailable, "Appium wrapper script could not be resolved to a JavaScript entrypoint."),
                null);
        }

        if (environment.IsWindows && ext.Equals(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return (new CapabilityCheckResult("appium", AndroidCapabilityState.Available, "Appium executable resolved."), new AppiumLaunchTarget(candidatePath, [], sourceKind));
        }

        // Linux: execute binary or shebang script directly without a shell.
        if (environment.IsLinux)
        {
            return (new CapabilityCheckResult("appium", AndroidCapabilityState.Available, "Appium executable resolved."), new AppiumLaunchTarget(candidatePath, [], sourceKind));
        }

        return (new CapabilityCheckResult("appium", AndroidCapabilityState.Unsupported, "Unsupported Appium executable format for this platform."), null);
    }

    private async Task<AppiumDriverInfo> InspectUiAutomator2Async(
        AppiumLaunchTarget launchTarget, string? appiumVersion, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var result = await RunSafeAsync(
            launchTarget.FileName,
            [.. launchTarget.PrefixArguments, "driver", "list", "--installed", "--json"],
            timeout,
            cancellationToken).ConfigureAwait(false);

        if (!result.Succeeded)
        {
            return new AppiumDriverInfo(
                UiAutomator2DriverName,
                new CapabilityCheckResult(
                    UiAutomator2DriverName, AndroidCapabilityState.Unknown, "Failed to query installed Appium drivers.", Redact(result)));
        }

        var json = ExtractJsonObject(result.Output);
        if (json is null)
        {
            return new AppiumDriverInfo(
                UiAutomator2DriverName,
                new CapabilityCheckResult(
                    UiAutomator2DriverName, AndroidCapabilityState.Unknown, "Appium driver list returned unexpected output.", Redact(result)));
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty(UiAutomator2DriverName, out var entry)
                || entry.ValueKind != JsonValueKind.Object)
            {
                return new AppiumDriverInfo(
                    UiAutomator2DriverName,
                    new CapabilityCheckResult(
                        UiAutomator2DriverName,
                        AndroidCapabilityState.Unavailable,
                        "Appium UiAutomator2 driver is not installed. Run: appium driver install uiautomator2"));
            }

            if (entry.TryGetProperty("installed", out var installedProp) && installedProp.ValueKind == JsonValueKind.False)
            {
                return new AppiumDriverInfo(
                    UiAutomator2DriverName,
                    new CapabilityCheckResult(
                        UiAutomator2DriverName, AndroidCapabilityState.Unavailable, "Appium UiAutomator2 driver is not installed."));
            }

            var driverVersion = entry.TryGetProperty("version", out var vProp) && vProp.ValueKind == JsonValueKind.String
                ? vProp.GetString()
                : null;
            var compatRange = entry.TryGetProperty("appiumVersion", out var cProp) && cProp.ValueKind == JsonValueKind.String
                ? cProp.GetString()
                : null;

            var compatible = AppiumVersionMatcher.IsCompatible(appiumVersion, compatRange);
            if (compatible is false)
            {
                return new AppiumDriverInfo(
                    UiAutomator2DriverName,
                    new CapabilityCheckResult(
                        UiAutomator2DriverName,
                        AndroidCapabilityState.Unsupported,
                        $"UiAutomator2 driver {driverVersion ?? "unknown"} requires Appium '{compatRange}', but found {appiumVersion ?? "unknown"}."),
                    driverVersion,
                    compatRange,
                    IsCompatible: false);
            }

            var summary = driverVersion is not null
                ? $"UiAutomator2 driver {driverVersion} is installed."
                : "UiAutomator2 driver is installed.";
            return new AppiumDriverInfo(
                UiAutomator2DriverName,
                new CapabilityCheckResult(UiAutomator2DriverName, AndroidCapabilityState.Available, summary),
                driverVersion,
                compatRange,
                compatible);
        }
        catch (JsonException ex)
        {
            return new AppiumDriverInfo(
                UiAutomator2DriverName,
                new CapabilityCheckResult(
                    UiAutomator2DriverName, AndroidCapabilityState.Unknown, "Failed to parse Appium driver list JSON.", AndroidLogRedactor.Redact(ex.Message)));
        }
    }

    private IEnumerable<string> StandardGlobalEntrypoints()
    {
        if (environment.IsWindows)
        {
            var appData = environment.GetEnvironmentVariable("APPDATA");
            if (!string.IsNullOrWhiteSpace(appData))
            {
                yield return Path.Combine(appData, "npm", "node_modules", "appium", "index.js");
                yield return Path.Combine(appData, "npm", "node_modules", "appium", "build", "lib", "main.js");
            }
        }
        else if (environment.IsLinux)
        {
            yield return "/usr/local/bin/appium";
            yield return "/usr/bin/appium";
        }
    }

    private async Task<string?> FindOnPathAsync(string baseName, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var matches = await FindAllOnPathAsync(baseName, timeout, cancellationToken).ConfigureAwait(false);
        return matches.Count > 0 ? matches[0] : null;
    }

    private async Task<IReadOnlyList<string>> FindAllOnPathAsync(string baseName, TimeSpan timeout, CancellationToken cancellationToken)
    {
        try
        {
            var lookupTool = environment.IsWindows ? "where" : "which";
            var result = await runner.RunAsync(lookupTool, [baseName], timeout, cancellationToken).ConfigureAwait(false);
            if (!result.Succeeded)
            {
                return [];
            }

            return result.Output
                .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .ToList();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or Win32Exception)
        {
            return [];
        }
    }

    private async Task<CommandResult> RunSafeAsync(
        string fileName, string[] arguments, TimeSpan timeout, CancellationToken cancellationToken)
    {
        try
        {
            return await runner.RunAsync(fileName, arguments, timeout, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or Win32Exception or UnauthorizedAccessException)
        {
            return new CommandResult(IProcessRunner.NotStartedExitCode, string.Empty, ex.Message);
        }
    }

    private static string? ExtractJsonObject(string output)
    {
        var start = output.IndexOf('{', StringComparison.Ordinal);
        var end = output.LastIndexOf('}');
        return start >= 0 && end > start ? output[start..(end + 1)] : null;
    }

    private static string? ParseVersion(string output)
    {
        var match = VersionRegex().Match(output);
        return match.Success ? match.Groups[1].Value : null;
    }

    private static string? Redact(CommandResult result)
    {
        var raw = string.IsNullOrWhiteSpace(result.Error) ? result.Output : result.Error;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var singleLine = AndroidLogRedactor.Redact(raw.Replace('\r', ' ').Replace('\n', ' ').Trim());
        return singleLine.Length <= 240 ? singleLine : singleLine[..240];
    }

    [GeneratedRegex(@"\bv?(\d+\.\d+\.\d+(?:-[0-9A-Za-z.\-]+)?)\b")]
    private static partial Regex VersionRegex();
}
