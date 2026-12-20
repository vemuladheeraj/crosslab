namespace CrossLab.NodeAgent.Android;

public enum AndroidCapabilityState
{
    Available,
    Unavailable,
    Unsupported,
    Unknown,
}

public enum VirtualizationStatus
{
    Usable,
    DetectedNotUsable,
    DetectedUnverified,
    NotDetected,
    Unsupported,
    Unknown,
}

public sealed record CapabilityCheckResult(
    string Name,
    AndroidCapabilityState State,
    string Summary,
    string? Diagnostic = null);

public sealed record HostResourceSnapshot(
    string OperatingSystem,
    string Architecture,
    int CpuCount,
    long TotalMemoryMb,
    long? AvailableDiskMb);

public sealed record AndroidHostReport(
    DateTimeOffset CheckedAt,
    HostResourceSnapshot Host,
    CapabilityCheckResult Sdk,
    CapabilityCheckResult Adb,
    CapabilityCheckResult AdbServer,
    CapabilityCheckResult Emulator,
    CapabilityCheckResult Platforms,
    CapabilityCheckResult SystemImages,
    CapabilityCheckResult Avds,
    CapabilityCheckResult Virtualization,
    VirtualizationStatus VirtualizationStatus,
    string? EmulatorVersion,
    IReadOnlyList<string> PlatformIds,
    IReadOnlyList<string> SystemImageIds,
    IReadOnlyList<string> AvdNames,
    string? Hypervisor)
{
    public bool IsEmulatorInstalled => Emulator.State == AndroidCapabilityState.Available;

    public bool HasSystemImages => SystemImages.State == AndroidCapabilityState.Available;

    public bool IsVirtualizationSupported =>
        Virtualization.State == AndroidCapabilityState.Available && VirtualizationStatus == VirtualizationStatus.Usable;

    public bool IsRuntimeAvailable =>
        Sdk.State == AndroidCapabilityState.Available
        && Adb.State == AndroidCapabilityState.Available
        && Emulator.State == AndroidCapabilityState.Available;

    public bool IsReadyForAndroidSessions =>
        IsRuntimeAvailable && HasSystemImages && IsVirtualizationSupported;

    /// <summary>
    /// Converts discovered states into privacy-safe capability tags for the existing node capability model.
    /// Never includes filesystem paths, usernames, environment variables, or raw machine identifiers.
    /// </summary>
    public IReadOnlyList<string> ToCapabilityTags()
    {
        List<string> tags =
        [
            Tag("sdk", Sdk.State),
            Tag("adb", Adb.State),
            Tag("adb-server", AdbServer.State),
            Tag("emulator", Emulator.State),
            Tag("platforms", Platforms.State),
            Tag("system-images", SystemImages.State),
            Tag("avds", Avds.State),
            Tag("virtualization", Virtualization.State),
        ];

        if (IsRuntimeAvailable)
        {
            tags.Add("android:runtime:available");
        }

        if (IsReadyForAndroidSessions)
        {
            tags.Add("android:ready");
        }

        return tags;
    }

    private static string Tag(string name, AndroidCapabilityState state) =>
        $"android:{name}:{state.ToString().ToLowerInvariant()}";
}
