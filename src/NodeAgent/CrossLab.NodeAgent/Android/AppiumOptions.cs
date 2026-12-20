using System.ComponentModel.DataAnnotations;
using System.Net;

namespace CrossLab.NodeAgent.Android;

/// <summary>
/// Configuration for the optional Appium server managed by the node agent (<c>Agent:Android:Appium</c>).
/// Disabled by default until explicitly enabled and configured.
/// </summary>
public sealed class AppiumOptions : IValidatableObject
{
    public const string SectionName = "Agent:Android:Appium";

    /// <summary>When false, Appium discovery and server startup are skipped and no Appium tags are reported.</summary>
    public bool Enabled { get; set; }

    /// <summary>Optional explicit Appium executable or JS entrypoint path. Never auto-installed.</summary>
    public string? AppiumExecutablePath { get; set; }

    /// <summary>Loopback address to bind the managed Appium server to. Non-loopback bindings are rejected.</summary>
    public string AppiumHost { get; set; } = "127.0.0.1";

    [Range(1024, 65535)]
    public int AppiumPort { get; set; } = 4723;

    [Range(5, 300)]
    public int StartupTimeoutSeconds { get; set; } = 60;

    [Range(1, 120)]
    public int CommandTimeoutSeconds { get; set; } = 30;

    [Range(5, 300)]
    public int HealthCheckIntervalSeconds { get; set; } = 30;

    [Range(20, 2000)]
    public int LogMaxLines { get; set; } = 200;

    [Range(1, 60)]
    public int StopGraceSeconds { get; set; } = 10;

    /// <summary>Inclusive start of the loopback UiAutomator2 system port range (never exposed publicly).</summary>
    [Range(1024, 65535)]
    public int SystemPortRangeStart { get; set; } = 8200;

    /// <summary>Inclusive end of the loopback UiAutomator2 system port range.</summary>
    [Range(1024, 65535)]
    public int SystemPortRangeEnd { get; set; } = 8299;

    /// <summary>Default <c>appium:newCommandTimeout</c> for managed UiAutomator2 sessions.</summary>
    [Range(30, 3600)]
    public int SessionTimeoutSeconds { get; set; } = 300;

    /// <summary>HTTP timeout for Appium session create and delete calls.</summary>
    [Range(10, 300)]
    public int SessionCommandTimeoutSeconds { get; set; } = 60;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!IsLoopbackHost(AppiumHost))
        {
            yield return new ValidationResult(
                "AppiumHost must be a loopback address (127.0.0.1, ::1, or localhost).",
                [nameof(AppiumHost)]);
        }

        if (SystemPortRangeEnd < SystemPortRangeStart)
        {
            yield return new ValidationResult(
                "SystemPortRangeEnd must be greater than or equal to SystemPortRangeStart.",
                [nameof(SystemPortRangeEnd)]);
        }

        if (AppiumPort >= SystemPortRangeStart && AppiumPort <= SystemPortRangeEnd)
        {
            yield return new ValidationResult(
                "AppiumPort must not overlap the UiAutomator2 system port range.",
                [nameof(AppiumPort)]);
        }

        if (AppiumExecutablePath is not null)
        {
            if (string.IsNullOrWhiteSpace(AppiumExecutablePath)
                || AppiumExecutablePath.Contains('\0', StringComparison.Ordinal)
                || AppiumExecutablePath.Contains('\r', StringComparison.Ordinal)
                || AppiumExecutablePath.Contains('\n', StringComparison.Ordinal))
            {
                yield return new ValidationResult(
                    "AppiumExecutablePath must be a valid path without control characters.",
                    [nameof(AppiumExecutablePath)]);
            }
            else if (!Path.IsPathRooted(AppiumExecutablePath))
            {
                yield return new ValidationResult(
                    "AppiumExecutablePath must be an absolute path.",
                    [nameof(AppiumExecutablePath)]);
            }
        }
    }

    public static bool IsLoopbackHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return false;
        }

        var trimmed = host.Trim();
        if (string.Equals(trimmed, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return IPAddress.TryParse(trimmed, out var ip) && IPAddress.IsLoopback(ip);
    }
}
