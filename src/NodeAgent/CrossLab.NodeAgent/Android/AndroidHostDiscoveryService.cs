using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace CrossLab.NodeAgent.Android;

/// <summary>
/// Discovers Android host capabilities (SDK, ADB, Emulator, platforms, system images, AVDs,
/// passive ADB server connectivity, resources, and virtualization usability) without installing
/// software, creating AVDs, or starting emulators/daemons.
/// </summary>
public sealed partial class AndroidHostDiscoveryService(
    IAndroidHostEnvironment environment,
    IProcessRunner runner,
    IOptions<AndroidOptions> options,
    TimeProvider clock) : IAndroidHostDiscovery
{
    private const string DefaultAdbHost = "127.0.0.1";
    private const int DefaultAdbPort = 5037;

    private readonly AndroidOptions _options = options.Value;

    public async Task<AndroidHostReport> DiscoverAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var timeout = TimeSpan.FromSeconds(Math.Clamp(_options.ProbeTimeoutSeconds, 1, 60));

        var sdkRoot = ResolveSdkRoot();
        var host = new HostResourceSnapshot(
            environment.OperatingSystem,
            environment.Architecture,
            environment.CpuCount,
            environment.TotalMemoryMb,
            environment.GetAvailableDiskMb(sdkRoot));

        var sdk = sdkRoot is not null
            ? new CapabilityCheckResult("sdk", AndroidCapabilityState.Available, "Android SDK directory detected.")
            : new CapabilityCheckResult("sdk", AndroidCapabilityState.Unavailable, "Android SDK root was not found.",
                "Set Agent:Android:SdkRoot, ANDROID_SDK_ROOT, or ANDROID_HOME.");

        var adbPath = await ResolveExecutableAsync(sdkRoot, "platform-tools", "adb", timeout, cancellationToken).ConfigureAwait(false);
        var adb = adbPath is not null
            ? new CapabilityCheckResult("adb", AndroidCapabilityState.Available, "ADB executable detected.")
            : new CapabilityCheckResult("adb", AndroidCapabilityState.Unavailable, "ADB executable was not found.");

        var emulatorPath = await ResolveExecutableAsync(sdkRoot, "emulator", "emulator", timeout, cancellationToken).ConfigureAwait(false);
        string? emulatorVersion = null;
        CapabilityCheckResult emulator;
        if (emulatorPath is null)
        {
            emulator = new CapabilityCheckResult("emulator", AndroidCapabilityState.Unavailable, "Android Emulator executable was not found.");
        }
        else
        {
            var versionResult = await ProbeEmulatorVersionAsync(emulatorPath, timeout, cancellationToken).ConfigureAwait(false);
            emulatorVersion = versionResult.Version;
            emulator = versionResult.Check;
        }

        var (platforms, platformIds) = DiscoverPlatforms(sdkRoot);
        var (systemImages, systemImageIds) = DiscoverSystemImages(sdkRoot);
        var (avds, avdNames) = await DiscoverAvdsAsync(emulatorPath, timeout, cancellationToken).ConfigureAwait(false);
        var adbServer = await ProbeAdbServerAsync(timeout, cancellationToken).ConfigureAwait(false);
        var (virtualization, virtStatus, hypervisor) = await DetectVirtualizationAsync(emulatorPath, timeout, cancellationToken).ConfigureAwait(false);

        return new AndroidHostReport(
            clock.GetUtcNow(),
            host,
            sdk,
            adb,
            adbServer,
            emulator,
            platforms,
            systemImages,
            avds,
            virtualization,
            virtStatus,
            emulatorVersion,
            platformIds,
            systemImageIds,
            avdNames,
            hypervisor);
    }

    private string? ResolveSdkRoot()
    {
        foreach (var candidate in CandidateSdkRoots())
        {
            if (!string.IsNullOrWhiteSpace(candidate) && environment.DirectoryExists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private IEnumerable<string?> CandidateSdkRoots()
    {
        yield return _options.SdkRoot;
        yield return environment.GetEnvironmentVariable("ANDROID_SDK_ROOT");
        yield return environment.GetEnvironmentVariable("ANDROID_HOME");

        if (environment.IsWindows)
        {
            var localAppData = environment.GetEnvironmentVariable("LOCALAPPDATA");
            if (!string.IsNullOrWhiteSpace(localAppData))
            {
                yield return Path.Combine(localAppData, "Android", "Sdk");
            }
        }
        else if (environment.IsLinux)
        {
            var home = environment.GetEnvironmentVariable("HOME");
            if (!string.IsNullOrWhiteSpace(home))
            {
                yield return Path.Combine(home, "Android", "Sdk");
            }

            yield return Path.Combine("/opt", "android-sdk");
        }
    }

    private async Task<string?> ResolveExecutableAsync(
        string? sdkRoot, string subFolder, string baseName, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var fileName = environment.IsWindows ? $"{baseName}.exe" : baseName;
        if (sdkRoot is not null)
        {
            var direct = Path.Combine(sdkRoot, subFolder, fileName);
            if (environment.FileExists(direct))
            {
                return direct;
            }
        }

        // Fall back to PATH lookup without executing adb/emulator directly.
        try
        {
            var lookupTool = environment.IsWindows ? "where" : "which";
            var result = await runner.RunAsync(lookupTool, [baseName], timeout, cancellationToken).ConfigureAwait(false);
            if (result.Succeeded)
            {
                var found = result.Output
                    .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(found))
                {
                    return found;
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            // Lookup unavailable; treat executable as missing.
        }

        return null;
    }

    private async Task<(CapabilityCheckResult Check, string? Version)> ProbeEmulatorVersionAsync(
        string emulatorPath, TimeSpan timeout, CancellationToken cancellationToken)
    {
        try
        {
            var result = await runner.RunAsync(emulatorPath, ["-version"], timeout, cancellationToken).ConfigureAwait(false);
            if (!result.Succeeded)
            {
                return (
                    new CapabilityCheckResult("emulator", AndroidCapabilityState.Available,
                        "Android Emulator executable detected (version probe failed).",
                        Clip(result.Error)),
                    null);
            }

            var match = EmulatorVersionRegex().Match(result.Output + "\n" + result.Error);
            var version = match.Success ? match.Groups[1].Value : null;
            var summary = version is not null
                ? $"Android Emulator {version} detected."
                : "Android Emulator executable detected.";
            return (new CapabilityCheckResult("emulator", AndroidCapabilityState.Available, summary), version);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return (
                new CapabilityCheckResult("emulator", AndroidCapabilityState.Available,
                    "Android Emulator executable detected (version probe threw an error).",
                    Clip(ex.Message)),
                null);
        }
    }

    private (CapabilityCheckResult Check, IReadOnlyList<string> Ids) DiscoverPlatforms(string? sdkRoot)
    {
        if (sdkRoot is null)
        {
            return (new CapabilityCheckResult("platforms", AndroidCapabilityState.Unavailable, "Android SDK not available."), []);
        }

        try
        {
            var dir = Path.Combine(sdkRoot, "platforms");
            var ids = environment.GetDirectories(dir)
                .Select(Path.GetFileName)
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Select(n => n!)
                .Order(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var check = ids.Count > 0
                ? new CapabilityCheckResult("platforms", AndroidCapabilityState.Available, $"{ids.Count} Android platform(s) installed.")
                : new CapabilityCheckResult("platforms", AndroidCapabilityState.Unavailable, "No Android platforms installed.");
            return (check, ids);
        }
        catch (Exception ex)
        {
            return (new CapabilityCheckResult("platforms", AndroidCapabilityState.Unknown, "Failed to enumerate Android platforms.", Clip(ex.Message)), []);
        }
    }

    private (CapabilityCheckResult Check, IReadOnlyList<string> Ids) DiscoverSystemImages(string? sdkRoot)
    {
        if (sdkRoot is null)
        {
            return (new CapabilityCheckResult("system-images", AndroidCapabilityState.Unavailable, "Android SDK not available."), []);
        }

        try
        {
            var root = Path.Combine(sdkRoot, "system-images");
            var ids = new List<string>();
            foreach (var apiDir in environment.GetDirectories(root))
            {
                var api = Path.GetFileName(apiDir);
                foreach (var tagDir in environment.GetDirectories(apiDir))
                {
                    var tag = Path.GetFileName(tagDir);
                    foreach (var abiDir in environment.GetDirectories(tagDir))
                    {
                        var abi = Path.GetFileName(abiDir);
                        if (!string.IsNullOrWhiteSpace(api) && !string.IsNullOrWhiteSpace(tag) && !string.IsNullOrWhiteSpace(abi))
                        {
                            ids.Add($"{api};{tag};{abi}");
                        }
                    }
                }
            }

            ids.Sort(StringComparer.OrdinalIgnoreCase);
            var check = ids.Count > 0
                ? new CapabilityCheckResult("system-images", AndroidCapabilityState.Available, $"{ids.Count} system image(s) installed.")
                : new CapabilityCheckResult("system-images", AndroidCapabilityState.Unavailable, "No Android system images installed.");
            return (check, ids);
        }
        catch (Exception ex)
        {
            return (new CapabilityCheckResult("system-images", AndroidCapabilityState.Unknown, "Failed to enumerate system images.", Clip(ex.Message)), []);
        }
    }

    private async Task<(CapabilityCheckResult Check, IReadOnlyList<string> Names)> DiscoverAvdsAsync(
        string? emulatorPath, TimeSpan timeout, CancellationToken cancellationToken)
    {
        if (emulatorPath is not null)
        {
            try
            {
                var result = await runner.RunAsync(emulatorPath, ["-list-avds"], timeout, cancellationToken).ConfigureAwait(false);
                if (result.Succeeded)
                {
                    var names = result.Output
                        .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Where(l => !l.StartsWith("INFO", StringComparison.OrdinalIgnoreCase))
                        .Order(StringComparer.OrdinalIgnoreCase)
                        .ToList();
                    return (AvdCheck(names), names);
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
                // Fall back to read-only AVD directory scan.
            }
        }

        try
        {
            var avdHome = ResolveAvdHome();
            if (avdHome is null || !environment.DirectoryExists(avdHome))
            {
                return (new CapabilityCheckResult("avds", AndroidCapabilityState.Unavailable, "No existing AVD profiles found."), []);
            }

            var names = environment.GetFiles(avdHome, "*.ini")
                .Select(Path.GetFileNameWithoutExtension)
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Select(n => n!)
                .Order(StringComparer.OrdinalIgnoreCase)
                .ToList();
            return (AvdCheck(names), names);
        }
        catch (Exception ex)
        {
            return (new CapabilityCheckResult("avds", AndroidCapabilityState.Unknown, "Failed to enumerate AVD profiles.", Clip(ex.Message)), []);
        }
    }

    private string? ResolveAvdHome()
    {
        var explicitHome = environment.GetEnvironmentVariable("ANDROID_AVD_HOME");
        if (!string.IsNullOrWhiteSpace(explicitHome))
        {
            return explicitHome;
        }

        var home = environment.IsWindows
            ? environment.GetEnvironmentVariable("USERPROFILE")
            : environment.GetEnvironmentVariable("HOME");
        return !string.IsNullOrWhiteSpace(home) ? Path.Combine(home, ".android", "avd") : null;
    }

    private static CapabilityCheckResult AvdCheck(List<string> names) =>
        names.Count > 0
            ? new CapabilityCheckResult("avds", AndroidCapabilityState.Available, $"{names.Count} AVD profile(s) found.")
            : new CapabilityCheckResult("avds", AndroidCapabilityState.Unavailable, "No existing AVD profiles found.");

    /// <summary>Strictly passive TCP probe — never invokes `adb devices` or starts the ADB daemon.</summary>
    private async Task<CapabilityCheckResult> ProbeAdbServerAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        try
        {
            var (host, port) = ParseAdbSocket(environment.GetEnvironmentVariable("ADB_SERVER_SOCKET"));
            var reachable = await environment.ProbeTcpAsync(host, port, timeout, cancellationToken).ConfigureAwait(false);
            return reachable
                ? new CapabilityCheckResult("adb-server", AndroidCapabilityState.Available, "ADB server port is reachable.")
                : new CapabilityCheckResult("adb-server", AndroidCapabilityState.Unavailable, "ADB server is not listening.");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new CapabilityCheckResult("adb-server", AndroidCapabilityState.Unknown, "ADB server check failed.", Clip(ex.Message));
        }
    }

    internal static (string Host, int Port) ParseAdbSocket(string? socket)
    {
        if (string.IsNullOrWhiteSpace(socket))
        {
            return (DefaultAdbHost, DefaultAdbPort);
        }

        var value = socket.Trim();
        if (value.StartsWith("tcp:", StringComparison.OrdinalIgnoreCase))
        {
            value = value[4..];
        }

        var colon = value.LastIndexOf(':');
        if (colon < 0)
        {
            return int.TryParse(value, out var onlyPort) && onlyPort is > 0 and <= 65535
                ? (DefaultAdbHost, onlyPort)
                : (DefaultAdbHost, DefaultAdbPort);
        }

        var host = value[..colon].Trim();
        var portText = value[(colon + 1)..].Trim();
        if (int.TryParse(portText, out var port) && port is > 0 and <= 65535)
        {
            return (string.IsNullOrWhiteSpace(host) ? DefaultAdbHost : host, port);
        }

        return (DefaultAdbHost, DefaultAdbPort);
    }

    private async Task<(CapabilityCheckResult Check, VirtualizationStatus Status, string? Hypervisor)> DetectVirtualizationAsync(
        string? emulatorPath, TimeSpan timeout, CancellationToken cancellationToken)
    {
        if (!environment.IsWindows && !environment.IsLinux)
        {
            return (
                new CapabilityCheckResult("virtualization", AndroidCapabilityState.Unsupported,
                    "Host OS is not currently supported for Android virtualization discovery."),
                VirtualizationStatus.Unsupported,
                null);
        }

        // Prefer `emulator -accel-check`, which verifies usability rather than mere device/feature presence.
        if (emulatorPath is not null)
        {
            try
            {
                var result = await runner.RunAsync(emulatorPath, ["-accel-check"], timeout, cancellationToken).ConfigureAwait(false);
                var text = (result.Output + "\n" + result.Error).Trim();
                var hypervisor = ParseHypervisorName(text);

                if (result.Succeeded && text.Contains("is installed and usable", StringComparison.OrdinalIgnoreCase))
                {
                    var label = hypervisor ?? "hardware acceleration";
                    return (
                        new CapabilityCheckResult("virtualization", AndroidCapabilityState.Available,
                            $"{label} is installed and usable."),
                        VirtualizationStatus.Usable,
                        hypervisor);
                }

                if (text.Contains("does not support", StringComparison.OrdinalIgnoreCase)
                    || text.Contains("not supported", StringComparison.OrdinalIgnoreCase))
                {
                    return (
                        new CapabilityCheckResult("virtualization", AndroidCapabilityState.Unsupported,
                            "Host CPU or environment does not support Android hardware acceleration.",
                            Clip(text)),
                        VirtualizationStatus.Unsupported,
                        hypervisor);
                }

                if (!result.Succeeded
                    || text.Contains("not installed", StringComparison.OrdinalIgnoreCase)
                    || text.Contains("is disabled", StringComparison.OrdinalIgnoreCase)
                    || text.Contains("cannot", StringComparison.OrdinalIgnoreCase)
                    || text.Contains("permission denied", StringComparison.OrdinalIgnoreCase))
                {
                    return (
                        new CapabilityCheckResult("virtualization", AndroidCapabilityState.Unavailable,
                            "Hardware acceleration is detected as not usable or not installed.",
                            Clip(text)),
                        VirtualizationStatus.DetectedNotUsable,
                        hypervisor);
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                // Fall back to OS-level detection below with Unknown usability if detected.
                return FallbackVirtualizationCheck($"accel-check failed: {Clip(ex.Message)}");
            }
        }

        return FallbackVirtualizationCheck(null);
    }

    private (CapabilityCheckResult Check, VirtualizationStatus Status, string? Hypervisor) FallbackVirtualizationCheck(string? diagnostic)
    {
        if (environment.IsLinux)
        {
            const string kvmPath = "/dev/kvm";
            if (!environment.FileExists(kvmPath))
            {
                return (
                    new CapabilityCheckResult("virtualization", AndroidCapabilityState.Unavailable,
                        "/dev/kvm was not detected.", diagnostic),
                    VirtualizationStatus.NotDetected,
                    null);
            }

            if (!environment.CanOpenReadWrite(kvmPath))
            {
                return (
                    new CapabilityCheckResult("virtualization", AndroidCapabilityState.Unavailable,
                        "/dev/kvm was detected but is not accessible (read/write denied).", diagnostic),
                    VirtualizationStatus.DetectedNotUsable,
                    "KVM");
            }

            // Do not report Available merely because /dev/kvm exists and opens; usability is unverified without accel-check.
            return (
                new CapabilityCheckResult("virtualization", AndroidCapabilityState.Unknown,
                    "/dev/kvm was detected and accessible, but usability could not be verified without emulator -accel-check.", diagnostic),
                VirtualizationStatus.DetectedUnverified,
                "KVM");
        }

        // On Windows, do not assume hypervisor usability without emulator -accel-check confirming it.
        return (
            new CapabilityCheckResult("virtualization", AndroidCapabilityState.Unknown,
                "Windows virtualization usability could not be verified without emulator -accel-check.", diagnostic),
            VirtualizationStatus.Unknown,
            null);
    }

    private static string? ParseHypervisorName(string text)
    {
        if (text.Contains("WHPX", StringComparison.OrdinalIgnoreCase))
        {
            return "WHPX";
        }

        if (text.Contains("AEHD", StringComparison.OrdinalIgnoreCase))
        {
            return "AEHD";
        }

        if (text.Contains("KVM", StringComparison.OrdinalIgnoreCase))
        {
            return "KVM";
        }

        if (text.Contains("HAXM", StringComparison.OrdinalIgnoreCase))
        {
            return "HAXM";
        }

        return null;
    }

    private static string? Clip(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var singleLine = value.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return singleLine.Length <= 240 ? singleLine : singleLine[..240];
    }

    [GeneratedRegex(@"version\s+([0-9]+(?:\.[0-9]+)+)", RegexOptions.IgnoreCase)]
    private static partial Regex EmulatorVersionRegex();
}
