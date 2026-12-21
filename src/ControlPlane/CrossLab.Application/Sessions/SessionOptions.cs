using System.ComponentModel.DataAnnotations;

namespace CrossLab.Application.Sessions;

public sealed class SessionOptions
{
    public const string SectionName = "Sessions";

    /// <summary>Base URL that test clients use to reach this API. Used to build WebDriver URLs.</summary>
    [Required]
    public Uri PublicUrl { get; set; } = new("http://localhost:5080/");

    [Range(1, 1440)]
    public int DefaultTimeoutMinutes { get; set; } = 30;

    [Range(1, 1440)]
    public int MaxTimeoutMinutes { get; set; } = 240;

    /// <summary>How long a session may wait for a free node.</summary>
    [Range(5, 3600)]
    public int QueueTimeoutSeconds { get; set; } = 120;

    /// <summary>How long a node may take to make a browser ready, including a first image pull.</summary>
    [Range(30, 3600)]
    public int StartupTimeoutSeconds { get; set; } = 600;

    /// <summary>Most sessions running at once in the whole installation. Further ones wait in the queue.</summary>
    [Range(1, 1000)]
    public int MaxActiveSessions { get; set; } = 10;

    /// <summary>Most sessions one organization may have waiting. Further requests are refused.</summary>
    [Range(1, 10000)]
    public int MaxQueuedSessions { get; set; } = 50;

    /// <summary>How long a browser started in advance waits for a user before it is replaced.</summary>
    [Range(5, 1440)]
    public int WarmIdleMinutes { get; set; } = 60;

    [Range(1, 60)]
    public int SyncIntervalSeconds { get; set; } = 2;

    /// <summary>Set to false to drive scheduling by hand (tests).</summary>
    public bool CoordinatorEnabled { get; set; } = true;

    /// <summary>Resources reserved for an Android session that does not ask for its own.</summary>
    [Range(1, 8)]
    public double AndroidCpu { get; set; } = 2;

    [Range(1024, 16384)]
    public int AndroidMemoryMb { get; set; } = 4096;

    /// <summary>Browser catalogue keyed by environment id.</summary>
    public Dictionary<string, BrowserEnvironment> Environments { get; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class BrowserEnvironment
{
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>WebDriver or Playwright browser name, e.g. "chrome", "firefox", "edge" or "chromium".</summary>
    public string Browser { get; set; } = string.Empty;

    public string Version { get; set; } = string.Empty;

    /// <summary>Execution engine: "Selenium" or "Playwright".</summary>
    public string Engine { get; set; } = "Selenium";

    /// <summary>A pinned container image. Never "latest".</summary>
    public string Image { get; set; } = string.Empty;

    public double Cpu { get; set; } = 2;

    public int MemoryMb { get; set; } = 2048;

    /// <summary>Limit on running sessions of this environment across the installation; null for none.</summary>
    [Range(1, 1000)]
    public int? MaxConcurrentSessions { get; set; }
}

public sealed class ArtifactOptions
{
    public const string SectionName = "Artifacts";

    /// <summary>Directory for evidence files. Relative paths are under the API's content root.</summary>
    public string Directory { get; set; } = "artifacts";

    /// <summary>
    /// Encrypts evidence files: <c>id:key</c>, where the key is 32 random bytes in base64 and the id is any short
    /// name. Keep it away from the files and their backups; without it they cannot be read. Empty stores them as they are.
    /// </summary>
    public string EncryptionKey { get; set; } = string.Empty;

    /// <summary>Keys that were in use before, separated by commas. Files under them are moved to the current key at start.</summary>
    public string PreviousEncryptionKeys { get; set; } = string.Empty;

    /// <summary>Refuses to start without a key, and refuses files that are not encrypted.</summary>
    public bool RequireEncryption { get; set; }

    [Range(1, 3650)]
    public int RetentionDays { get; set; } = 7;

    [Range(1024, 100 * 1024 * 1024)]
    public int MaxSizeBytes { get; set; } = 10 * 1024 * 1024;

    [Range(1024, 500 * 1024 * 1024)]
    public int MaxVideoSizeBytes { get; set; } = 100 * 1024 * 1024;

    [Range(1024, 500 * 1024 * 1024)]
    public int MaxApkSizeBytes { get; set; } = 200 * 1024 * 1024;
}
