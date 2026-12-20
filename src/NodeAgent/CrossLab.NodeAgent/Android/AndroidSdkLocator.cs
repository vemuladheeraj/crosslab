namespace CrossLab.NodeAgent.Android;

/// <summary>
/// Resolves the Android SDK, AVD home and tool executables. Shared by discovery and AVD management so both
/// always look at the same locations.
/// </summary>
internal sealed class AndroidSdkLocator(
    IAndroidHostEnvironment environment,
    IProcessRunner runner,
    AndroidOptions options)
{
    public string? ResolveSdkRoot() =>
        CandidateSdkRoots().FirstOrDefault(c => !string.IsNullOrWhiteSpace(c) && environment.DirectoryExists(c));

    /// <summary>Follows the precedence used by the Android tools: ANDROID_AVD_HOME, ANDROID_USER_HOME, then ~/.android.</summary>
    public string? ResolveAvdHome()
    {
        var avdHome = environment.GetEnvironmentVariable("ANDROID_AVD_HOME");
        if (!string.IsNullOrWhiteSpace(avdHome))
        {
            return avdHome;
        }

        var userHome = environment.GetEnvironmentVariable("ANDROID_USER_HOME");
        if (!string.IsNullOrWhiteSpace(userHome))
        {
            return Path.Combine(userHome, "avd");
        }

        var home = environment.GetEnvironmentVariable(environment.IsWindows ? "USERPROFILE" : "HOME");
        return !string.IsNullOrWhiteSpace(home) ? Path.Combine(home, ".android", "avd") : null;
    }

    /// <summary>Finds the newest usable <c>cmdline-tools</c> package: <c>latest</c> first, then the highest version.</summary>
    public string? ResolveCommandLineTools(string sdkRoot)
    {
        return environment.GetDirectories(Path.Combine(sdkRoot, "cmdline-tools"))
            .Where(d => environment.FileExists(AvdManagerClasspath(d)))
            .OrderByDescending(d => Path.GetFileName(d) == "latest")
            .ThenByDescending(d => ParseVersion(Path.GetFileName(d)))
            .FirstOrDefault();
    }

    public static string AvdManagerClasspath(string toolsDirectory) =>
        Path.Combine(toolsDirectory, "lib", "avdmanager-classpath.jar");

    /// <summary>Uses JAVA_HOME when it is set and valid, otherwise PATH.</summary>
    public async Task<string?> ResolveJavaAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        var javaHome = environment.GetEnvironmentVariable("JAVA_HOME")?.Trim().Trim('"');
        if (!string.IsNullOrWhiteSpace(javaHome))
        {
            var java = Path.Combine(javaHome, "bin", ExecutableName("java"));
            if (environment.FileExists(java))
            {
                return java;
            }
        }

        return await FindOnPathAsync("java", timeout, cancellationToken).ConfigureAwait(false);
    }

    public async Task<string?> ResolveExecutableAsync(
        string? sdkRoot, string subFolder, string baseName, TimeSpan timeout, CancellationToken cancellationToken)
    {
        if (sdkRoot is not null)
        {
            var direct = Path.Combine(sdkRoot, subFolder, ExecutableName(baseName));
            if (environment.FileExists(direct))
            {
                return direct;
            }
        }

        return await FindOnPathAsync(baseName, timeout, cancellationToken).ConfigureAwait(false);
    }

    private string ExecutableName(string baseName) => environment.IsWindows ? $"{baseName}.exe" : baseName;

    /// <summary>PATH lookup that never executes the tool itself.</summary>
    private async Task<string?> FindOnPathAsync(string baseName, TimeSpan timeout, CancellationToken cancellationToken)
    {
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

    private IEnumerable<string?> CandidateSdkRoots()
    {
        yield return options.SdkRoot;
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

    private static Version ParseVersion(string? name) =>
        Version.TryParse(name?.Split('-')[0], out var version) ? version : new Version(0, 0);
}
