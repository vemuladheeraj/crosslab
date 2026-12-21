using System.ComponentModel.DataAnnotations;

namespace CrossLab.NodeAgent.Android;

public sealed class AndroidOptions : IValidatableObject
{
    public const string SectionName = "Agent:Android";

    /// <summary>When false, Android host discovery is skipped and no Android capability tags are reported.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Optional explicit Android SDK root path. Never guessed when absent; standard env vars are checked first.</summary>
    public string? SdkRoot { get; set; }

    /// <summary>Timeout applied individually to each CLI or TCP discovery probe.</summary>
    [Range(1, 60)]
    public int ProbeTimeoutSeconds { get; set; } = 10;

    /// <summary>Timeout for one <c>avdmanager create avd</c> run.</summary>
    [Range(10, 600)]
    public int AvdCreateTimeoutSeconds { get; set; } = 120;

    /// <summary>Maximum time allowed for an emulator launch operation to start and stabilize.</summary>
    [Range(5, 600)]
    public int EmulatorStartupTimeoutSeconds { get; set; } = 60;

    /// <summary>Brief post-launch window to detect immediate startup failures (not OS boot readiness).</summary>
    [Range(0, 10000)]
    public int EmulatorStartupStabilityMs { get; set; } = 1500;

    /// <summary>Grace period when terminating a CrossLab-launched emulator process.</summary>
    [Range(1, 60)]
    public int EmulatorStopGraceSeconds { get; set; } = 10;

    /// <summary>Maximum stdout/stderr lines retained per emulator instance for diagnostics.</summary>
    [Range(20, 2000)]
    public int EmulatorLogMaxLines { get; set; } = 200;

    /// <summary>How long Android may take to boot once waiting begins. Independent of the process startup timeout.</summary>
    [Range(30, 900)]
    public int EmulatorBootTimeoutSeconds { get; set; } = 180;

    /// <summary>Timeout for each ADB command.</summary>
    [Range(1, 60)]
    public int AdbCommandTimeoutSeconds { get; set; } = 10;

    /// <summary>How often a ready emulator is checked.</summary>
    [Range(5, 300)]
    public int HealthCheckIntervalSeconds { get; set; } = 30;

    /// <summary>How long a session survives an emulator that ADB cannot reach.</summary>
    [Range(0, 3600)]
    public int UnhealthySessionTimeoutSeconds { get; set; } = 90;

    /// <summary>Lets sessions use AVDs that CrossLab did not create. Off, so personal AVDs are never offered.</summary>
    public bool AllowUserAvdSessions { get; set; }

    /// <summary>Optional Appium server and UiAutomator2 driver management settings (disabled by default).</summary>
    public AppiumOptions Appium { get; set; } = new();

    /// <summary>Maximum APK upload size accepted by the node agent in bytes (default 200 MiB).</summary>
    [Range(1024, 1024L * 1024 * 1024)]
    public long MaxApkSizeBytes { get; set; } = 200L * 1024 * 1024;

    /// <summary>Maximum number of recent Logcat lines captured per snapshot.</summary>
    [Range(100, 20000)]
    public int LogcatMaxLines { get; set; } = 2000;

    /// <summary>Maximum UTF-8 byte size retained from a Logcat capture (default 2 MiB).</summary>
    [Range(4096, 16 * 1024 * 1024)]
    public int LogcatMaxBytes { get; set; } = 2 * 1024 * 1024;

    /// <summary>Maximum allowed duration for an Android <c>screenrecord</c> session (Android caps at 180s).</summary>
    [Range(5, 180)]
    public int RecordingMaxDurationSeconds { get; set; } = 120;

    /// <summary>Maximum finalized MP4 recording size pulled from the emulator (default 50 MiB).</summary>
    [Range(1024 * 1024, 250 * 1024 * 1024)]
    public int RecordingMaxBytes { get; set; } = 50 * 1024 * 1024;

    /// <summary>Turns on app drawing in Automated Test Device images, which skip it by default, so the live view,
    /// screenshots and recordings show apps. Costs some CPU per emulator.</summary>
    public bool DrawAppsOnTestImages { get; set; } = true;

    /// <summary>How many people may watch one Android session at the same time. Each viewer has its own encoder.</summary>
    [Range(1, 10)]
    public int StreamMaxViewersPerSession { get; set; } = 3;

    /// <summary>The longest side of the live video in pixels. The screen is scaled down to fit.</summary>
    [Range(320, 2560)]
    public int StreamMaxSize { get; set; } = 1280;

    [Range(250_000, 20_000_000)]
    public int StreamBitRate { get; set; } = 4_000_000;

    /// <summary>How long one live view connection lasts before the viewer must ask for a new ticket.</summary>
    [Range(1, 120)]
    public int StreamMaxMinutes { get; set; } = 15;

    /// <summary>How often a viewer without video decoding gets a new picture.</summary>
    [Range(250, 10_000)]
    public int StreamPngIntervalMs { get; set; } = 700;

    /// <summary>How often the agent refreshes Android host capabilities in the background.</summary>
    [Range(15, 3600)]
    public int RefreshIntervalSeconds { get; set; } = 60;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Appium.Enabled && !Enabled)
        {
            yield return new ValidationResult(
                "Agent:Android:Appium:Enabled cannot be true when Agent:Android:Enabled is false.",
                [nameof(Appium)]);
        }

        var results = new List<ValidationResult>();
        Validator.TryValidateObject(Appium, new ValidationContext(Appium), results, validateAllProperties: true);
        foreach (var result in results)
        {
            yield return new ValidationResult(
                result.ErrorMessage,
                result.MemberNames.Select(m => $"{nameof(Appium)}.{m}"));
        }
    }
}
