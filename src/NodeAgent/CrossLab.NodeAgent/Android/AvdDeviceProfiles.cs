namespace CrossLab.NodeAgent.Android;

/// <summary>The device definitions CrossLab supports, and which system image tags fit them.</summary>
internal static class AvdDeviceProfiles
{
    /// <summary>Oldest API level offered for managed AVDs (Android 8.0).</summary>
    public const int MinimumApiLevel = 26;

    private static readonly string[] HandheldTags =
    [
        "default",
        "google_apis",
        "google_apis_playstore",
        "google_apis_ps16k",
        "google_apis_playstore_ps16k",
        "aosp_atd",
        "google_atd",
    ];

    private static readonly string[] TelevisionTags = ["android-tv", "google-tv"];

    public static IReadOnlyList<AvdDeviceProfile> All { get; } =
    [
        new("pixel_6", "Pixel 6", AvdFormFactor.Phone),
        new("pixel_7", "Pixel 7", AvdFormFactor.Phone),
        new("pixel_8", "Pixel 8", AvdFormFactor.Phone),
        new("pixel_tablet", "Pixel Tablet", AvdFormFactor.Tablet),
        new("tv_1080p", "Television (1080p)", AvdFormFactor.Television),
    ];

    public static AvdDeviceProfile? Find(string? id) => All.FirstOrDefault(p => p.Id == id);

    public static bool SupportsTag(AvdDeviceProfile profile, string tag) =>
        (profile.FormFactor == AvdFormFactor.Television ? TelevisionTags : HandheldTags).Contains(tag);

    /// <summary>ABIs the host can run with hardware acceleration.</summary>
    public static IReadOnlyList<string> SupportedAbis(string hostArchitecture) => hostArchitecture.ToUpperInvariant() switch
    {
        "X64" => ["x86_64", "x86"],
        "ARM64" => ["arm64-v8a"],
        _ => [],
    };
}
