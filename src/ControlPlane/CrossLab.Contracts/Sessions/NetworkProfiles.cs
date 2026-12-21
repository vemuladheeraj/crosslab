namespace CrossLab.Contracts.Sessions;

/// <summary>A simulated connection.</summary>
/// <param name="EmulatorSpeed">The closest "up:down" speed in kbit/s for the Android emulator console.</param>
public sealed record NetworkProfile(string Name, bool Offline, int LatencyMs, int DownloadBytesPerSecond, int UploadBytesPerSecond)
{
    /// <summary>The body of chromedriver's network conditions command.</summary>
    public Dictionary<string, object> ToChromiumConditions() => new()
    {
        ["offline"] = Offline,
        ["latency"] = LatencyMs,
        ["download_throughput"] = DownloadBytesPerSecond,
        ["upload_throughput"] = UploadBytesPerSecond,
    };

    public string EmulatorSpeed =>
        $"{Math.Max(1, UploadBytesPerSecond * 8 / 1000)}:{Math.Max(1, DownloadBytesPerSecond * 8 / 1000)}";
}

/// <summary>The fixed set of connections a session can ask for. The numbers follow Chrome DevTools' presets.</summary>
public static class NetworkProfiles
{
    public const string None = "none";

    public static readonly IReadOnlyList<NetworkProfile> All =
    [
        new("offline", true, 0, 0, 0),
        new("slow-3g", false, 2000, 50_000, 50_000),
        new("fast-3g", false, 560, 180_000, 84_000),
        new("slow-4g", false, 170, 1_012_500, 168_750),
    ];

    public static NetworkProfile? Find(string? name) =>
        All.FirstOrDefault(p => string.Equals(p.Name, name?.Trim(), StringComparison.OrdinalIgnoreCase));
}
