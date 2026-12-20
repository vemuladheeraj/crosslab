using System.ComponentModel;
using System.Text.RegularExpressions;
using CrossLab.Contracts.Sessions;
using CrossLab.NodeAgent.Runtime;
using CrossLab.NodeAgent.State;
using Microsoft.Extensions.Options;

namespace CrossLab.NodeAgent.Android;

public interface IAndroidAppService
{
    Task<AndroidAppInstallResultDto> InstallAsync(
        Guid sessionId,
        string adbSerial,
        byte[] apkBytes,
        CancellationToken cancellationToken);

    Task<AndroidAppActionResultDto> LaunchAsync(
        string adbSerial,
        string packageName,
        string? activity,
        CancellationToken cancellationToken);

    Task<AndroidAppActionResultDto> TerminateAsync(
        string adbSerial,
        string packageName,
        CancellationToken cancellationToken);

    Task<AndroidAppInfoDto> InspectAsync(
        string adbSerial,
        string packageName,
        CancellationToken cancellationToken);

    Task<AndroidAppActionResultDto> UninstallAsync(
        string adbSerial,
        string packageName,
        CancellationToken cancellationToken);

    void CleanupSessionTempFiles(Guid sessionId);
}

/// <summary>
/// Safe APK installation and Android application lifecycle management scoped strictly to a managed emulator serial.
/// Never accepts client-provided host filesystem paths and never executes through a shell.
/// </summary>
public sealed partial class AndroidAppService : IAndroidAppService
{
    private readonly IAndroidHostEnvironment _environment;
    private readonly IProcessRunner _runner;
    private readonly AndroidSdkLocator _locator;
    private readonly AndroidPathRedactor _redactor;
    private readonly AndroidOptions _options;
    private readonly string _tempRoot;
    private readonly TimeSpan _commandTimeout;
    private readonly TimeSpan _installTimeout = TimeSpan.FromMinutes(2);
    private readonly ILogger<AndroidAppService> _logger;

    public AndroidAppService(
        IAndroidHostEnvironment environment,
        IProcessRunner runner,
        IOptions<AndroidOptions> androidOptions,
        IOptions<AgentOptions> agentOptions,
        ILogger<AndroidAppService> logger)
    {
        ArgumentNullException.ThrowIfNull(androidOptions);
        ArgumentNullException.ThrowIfNull(agentOptions);
        _environment = environment;
        _runner = runner;
        _options = androidOptions.Value;
        _logger = logger;
        _locator = new AndroidSdkLocator(environment, runner, _options);
        _redactor = new AndroidPathRedactor(_locator, environment);
        _commandTimeout = TimeSpan.FromSeconds(Math.Clamp(_options.AdbCommandTimeoutSeconds, 1, 60));
        _tempRoot = Path.Combine(Path.GetDirectoryName(new AgentStateStore(agentOptions).FilePath)!, "tmp-apks");
    }

    public async Task<AndroidAppInstallResultDto> InstallAsync(
        Guid sessionId,
        string adbSerial,
        byte[] apkBytes,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(adbSerial);
        ArgumentNullException.ThrowIfNull(apkBytes);

        var validation = ApkValidator.Validate(apkBytes, _options.MaxApkSizeBytes);
        if (!validation.IsValid)
        {
            return new AndroidAppInstallResultDto(false, null, null, null, validation.Sha256 ?? string.Empty, validation.SizeBytes, validation.Error);
        }

        if (await ResolveAdbAsync(cancellationToken).ConfigureAwait(false) is not { } adb)
        {
            return new AndroidAppInstallResultDto(false, null, null, null, validation.Sha256!, validation.SizeBytes, "ADB executable was not found on this node.");
        }

        var sessionDir = SessionTempDir(sessionId);
        var tempApk = Path.Combine(sessionDir, $"{Guid.NewGuid():N}.apk");
        try
        {
            Directory.CreateDirectory(sessionDir);
            await File.WriteAllBytesAsync(tempApk, apkBytes, cancellationToken).ConfigureAwait(false);

            var (packageName, versionName, versionCode) = await ReadBadgingAsync(tempApk, cancellationToken).ConfigureAwait(false);
            HashSet<string>? beforePackages = null;
            if (packageName is null)
            {
                beforePackages = await ListThirdPartyPackagesAsync(adb, adbSerial, cancellationToken).ConfigureAwait(false);
            }

            var install = await RunAsync(adb, ["-s", adbSerial, "install", "-r", tempApk], _installTimeout, cancellationToken)
                .ConfigureAwait(false);
            if (!install.Succeeded || !install.Output.Contains("Success", StringComparison.OrdinalIgnoreCase))
            {
                var detail = Redact(string.IsNullOrWhiteSpace(install.Error) ? install.Output : install.Error);
                LogInstallFailed(sessionId, adbSerial, detail ?? "unknown");
                return new AndroidAppInstallResultDto(
                    false, packageName, versionName, versionCode, validation.Sha256!, validation.SizeBytes,
                    string.IsNullOrWhiteSpace(detail) ? "ADB failed to install the APK." : detail);
            }

            if (packageName is null && beforePackages is not null)
            {
                var afterPackages = await ListThirdPartyPackagesAsync(adb, adbSerial, cancellationToken).ConfigureAwait(false);
                var added = afterPackages.Except(beforePackages, StringComparer.Ordinal).ToList();
                if (added.Count == 1 && AndroidAppNameValidator.IsValidPackageName(added[0]))
                {
                    packageName = added[0];
                }
            }

            if (packageName is not null && (versionName is null || versionCode is null))
            {
                var info = await InspectAsync(adbSerial, packageName, cancellationToken).ConfigureAwait(false);
                versionName ??= info.VersionName;
                versionCode ??= info.VersionCode;
            }

            LogInstalled(sessionId, adbSerial, packageName ?? "unknown", validation.Sha256!);
            return new AndroidAppInstallResultDto(
                true, packageName, versionName, versionCode, validation.Sha256!, validation.SizeBytes, "APK installed.");
        }
        finally
        {
            TryDeleteFile(tempApk);
        }
    }

    public async Task<AndroidAppActionResultDto> LaunchAsync(
        string adbSerial,
        string packageName,
        string? activity,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(adbSerial);
        if (!AndroidAppNameValidator.IsValidPackageName(packageName))
        {
            return new AndroidAppActionResultDto(false, packageName ?? string.Empty, "Invalid Android package name.");
        }

        if (activity is not null && !AndroidAppNameValidator.IsValidActivityName(activity))
        {
            return new AndroidAppActionResultDto(false, packageName, "Invalid Android activity name.");
        }

        if (await ResolveAdbAsync(cancellationToken).ConfigureAwait(false) is not { } adb)
        {
            return new AndroidAppActionResultDto(false, packageName, "ADB executable was not found on this node.");
        }

        var component = activity is not null ? $"{packageName}/{activity}" : await ResolveLauncherActivityAsync(adb, adbSerial, packageName, cancellationToken).ConfigureAwait(false);
        CommandResult result;
        if (component is not null)
        {
            result = await RunAsync(adb, ["-s", adbSerial, "shell", "am", "start", "-W", "-n", component], _commandTimeout, cancellationToken)
                .ConfigureAwait(false);
            if (result.Succeeded && !result.Output.Contains("Error", StringComparison.OrdinalIgnoreCase))
            {
                return new AndroidAppActionResultDto(true, packageName, $"Launched {component}.");
            }
        }
        else
        {
            result = await RunAsync(
                adb, ["-s", adbSerial, "shell", "monkey", "-p", packageName, "-c", "android.intent.category.LAUNCHER", "1"],
                _commandTimeout, cancellationToken).ConfigureAwait(false);
            if (result.Succeeded && !result.Output.Contains("No activities found", StringComparison.OrdinalIgnoreCase))
            {
                return new AndroidAppActionResultDto(true, packageName, $"Launched {packageName}.");
            }
        }

        return new AndroidAppActionResultDto(false, packageName, Redact(ErrorOrOutput(result)) ?? "Failed to launch application.");
    }

    public async Task<AndroidAppActionResultDto> TerminateAsync(
        string adbSerial,
        string packageName,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(adbSerial);
        if (!AndroidAppNameValidator.IsValidPackageName(packageName))
        {
            return new AndroidAppActionResultDto(false, packageName ?? string.Empty, "Invalid Android package name.");
        }

        if (await ResolveAdbAsync(cancellationToken).ConfigureAwait(false) is not { } adb)
        {
            return new AndroidAppActionResultDto(false, packageName, "ADB executable was not found on this node.");
        }

        var result = await RunAsync(adb, ["-s", adbSerial, "shell", "am", "force-stop", packageName], _commandTimeout, cancellationToken)
            .ConfigureAwait(false);
        return result.Succeeded
            ? new AndroidAppActionResultDto(true, packageName, $"Stopped {packageName}.")
            : new AndroidAppActionResultDto(false, packageName, Redact(ErrorOrOutput(result)) ?? "Failed to stop application.");
    }

    public async Task<AndroidAppInfoDto> InspectAsync(
        string adbSerial,
        string packageName,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(adbSerial);
        if (!AndroidAppNameValidator.IsValidPackageName(packageName))
        {
            return new AndroidAppInfoDto(packageName ?? string.Empty, Installed: false);
        }

        if (await ResolveAdbAsync(cancellationToken).ConfigureAwait(false) is not { } adb)
        {
            return new AndroidAppInfoDto(packageName, Installed: false);
        }

        var pathResult = await RunAsync(adb, ["-s", adbSerial, "shell", "pm", "path", packageName], _commandTimeout, cancellationToken)
            .ConfigureAwait(false);
        if (!pathResult.Succeeded || !pathResult.Output.TrimStart().StartsWith("package:", StringComparison.Ordinal))
        {
            return new AndroidAppInfoDto(packageName, Installed: false);
        }

        var apkPath = pathResult.Output
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault(l => l.StartsWith("package:", StringComparison.Ordinal))?["package:".Length..];

        var dumpsys = await RunAsync(adb, ["-s", adbSerial, "shell", "dumpsys", "package", packageName], _commandTimeout, cancellationToken)
            .ConfigureAwait(false);
        string? versionName = null;
        string? versionCode = null;
        if (dumpsys.Succeeded)
        {
            var vn = VersionNameRegex().Match(dumpsys.Output);
            if (vn.Success)
            {
                versionName = vn.Groups[1].Value;
            }

            var vc = VersionCodeRegex().Match(dumpsys.Output);
            if (vc.Success)
            {
                versionCode = vc.Groups[1].Value;
            }
        }

        return new AndroidAppInfoDto(packageName, Installed: true, versionName, versionCode, apkPath);
    }

    public async Task<AndroidAppActionResultDto> UninstallAsync(
        string adbSerial,
        string packageName,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(adbSerial);
        if (!AndroidAppNameValidator.IsValidPackageName(packageName))
        {
            return new AndroidAppActionResultDto(false, packageName ?? string.Empty, "Invalid Android package name.");
        }

        if (await ResolveAdbAsync(cancellationToken).ConfigureAwait(false) is not { } adb)
        {
            return new AndroidAppActionResultDto(false, packageName, "ADB executable was not found on this node.");
        }

        var result = await RunAsync(adb, ["-s", adbSerial, "uninstall", packageName], _commandTimeout, cancellationToken)
            .ConfigureAwait(false);
        return result.Succeeded && result.Output.Contains("Success", StringComparison.OrdinalIgnoreCase)
            ? new AndroidAppActionResultDto(true, packageName, $"Uninstalled {packageName}.")
            : new AndroidAppActionResultDto(false, packageName, Redact(ErrorOrOutput(result)) ?? "Failed to uninstall application.");
    }

    public void CleanupSessionTempFiles(Guid sessionId)
    {
        var dir = SessionTempDir(sessionId);
        try
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogTempCleanupWarning(ex, sessionId);
        }
    }

    private string SessionTempDir(Guid sessionId) => Path.Combine(_tempRoot, sessionId.ToString("N"));

    private Task<string?> ResolveAdbAsync(CancellationToken cancellationToken) =>
        _locator.ResolveExecutableAsync(_locator.ResolveSdkRoot(), "platform-tools", "adb", _commandTimeout, cancellationToken);

    private string? ResolveAapt2()
    {
        var sdkRoot = _locator.ResolveSdkRoot();
        if (sdkRoot is null)
        {
            return null;
        }

        var exeName = _environment.IsWindows ? "aapt2.exe" : "aapt2";
        var buildTools = Path.Combine(sdkRoot, "build-tools");
        return _environment.GetDirectories(buildTools)
            .OrderByDescending(d => ParseVersion(Path.GetFileName(d)))
            .Select(d => Path.Combine(d, exeName))
            .FirstOrDefault(_environment.FileExists);
    }

    private async Task<(string? PackageName, string? VersionName, string? VersionCode)> ReadBadgingAsync(
        string apkPath, CancellationToken cancellationToken)
    {
        var aapt2 = ResolveAapt2();
        if (aapt2 is null)
        {
            return (null, null, null);
        }

        var result = await RunAsync(aapt2, ["dump", "badging", apkPath], _commandTimeout, cancellationToken).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            return (null, null, null);
        }

        var pkg = BadgingPackageRegex().Match(result.Output);
        if (!pkg.Success || !AndroidAppNameValidator.IsValidPackageName(pkg.Groups[1].Value))
        {
            return (null, null, null);
        }

        var vc = BadgingVersionCodeRegex().Match(result.Output);
        var vn = BadgingVersionNameRegex().Match(result.Output);
        return (
            pkg.Groups[1].Value,
            vn.Success ? vn.Groups[1].Value : null,
            vc.Success ? vc.Groups[1].Value : null);
    }

    private async Task<HashSet<string>> ListThirdPartyPackagesAsync(string adb, string adbSerial, CancellationToken cancellationToken)
    {
        var res = await RunAsync(adb, ["-s", adbSerial, "shell", "pm", "list", "packages", "-3"], _commandTimeout, cancellationToken)
            .ConfigureAwait(false);
        if (!res.Succeeded)
        {
            return [];
        }

        return res.Output
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(l => l.StartsWith("package:", StringComparison.Ordinal))
            .Select(l => l["package:".Length..].Trim())
            .ToHashSet(StringComparer.Ordinal);
    }

    private async Task<string?> ResolveLauncherActivityAsync(
        string adb, string adbSerial, string packageName, CancellationToken cancellationToken)
    {
        var res = await RunAsync(
            adb, ["-s", adbSerial, "shell", "cmd", "package", "resolve-activity", "--brief", packageName],
            _commandTimeout, cancellationToken).ConfigureAwait(false);
        if (!res.Succeeded)
        {
            return null;
        }

        var line = res.Output
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .LastOrDefault(l => l.StartsWith(packageName + "/", StringComparison.Ordinal));
        if (line is null)
        {
            return null;
        }

        var activity = line[(packageName.Length + 1)..];
        return AndroidAppNameValidator.IsValidActivityName(activity) ? $"{packageName}/{activity}" : null;
    }

    private async Task<CommandResult> RunAsync(
        string fileName, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken cancellationToken)
    {
        try
        {
            return await _runner.RunAsync(fileName, arguments, timeout, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or Win32Exception)
        {
            return new CommandResult(IProcessRunner.NotStartedExitCode, string.Empty, ex.Message);
        }
    }

    private string? Redact(string? text) => string.IsNullOrWhiteSpace(text) ? null : AndroidLogRedactor.Redact(_redactor.Redact(text) ?? string.Empty);

    private static string ErrorOrOutput(CommandResult result) =>
        string.IsNullOrWhiteSpace(result.Error) ? result.Output : result.Error;

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static Version ParseVersion(string? name) =>
        Version.TryParse(name?.Split('-')[0], out var version) ? version : new Version(0, 0);

    [GeneratedRegex(@"package:\s+name='([^']+)'")]
    private static partial Regex BadgingPackageRegex();

    [GeneratedRegex(@"versionCode='([^']+)'")]
    private static partial Regex BadgingVersionCodeRegex();

    [GeneratedRegex(@"versionName='([^']+)'")]
    private static partial Regex BadgingVersionNameRegex();

    [GeneratedRegex(@"\bversionName=([^\s\r\n]+)")]
    private static partial Regex VersionNameRegex();

    [GeneratedRegex(@"\bversionCode=(\d+)")]
    private static partial Regex VersionCodeRegex();

    [LoggerMessage(Level = LogLevel.Information, Message = "Installed APK {PackageName} (sha256={Sha256}) for Android session {SessionId} on {AdbSerial}")]
    private partial void LogInstalled(Guid sessionId, string adbSerial, string packageName, string sha256);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to install APK for Android session {SessionId} on {AdbSerial}: {Detail}")]
    private partial void LogInstallFailed(Guid sessionId, string adbSerial, string detail);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not delete temporary APK directory for session {SessionId}")]
    private partial void LogTempCleanupWarning(Exception exception, Guid sessionId);
}
