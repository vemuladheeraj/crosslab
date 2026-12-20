namespace CrossLab.NodeAgent.Android;

public enum AvdOwnership
{
    /// <summary>Created by the user, or not provably created by CrossLab. Must never be changed or deleted.</summary>
    User,

    /// <summary>Created by CrossLab, confirmed by name, location and ownership marker.</summary>
    CrossLab,
}

public enum AvdProfileState
{
    Ready,

    /// <summary>The configuration is readable, but its system image is not installed (completely).</summary>
    SystemImageMissing,

    /// <summary>The configuration is missing, unreadable or points to a location CrossLab refuses to read.</summary>
    Invalid,
}

public enum AvdErrorCode
{
    Disabled,
    InvalidName,
    UnknownDeviceProfile,
    UnsupportedApiLevel,
    UnsupportedAbi,
    InvalidSystemImagePackage,
    SystemImageMismatch,
    SystemImageNotInstalled,
    SystemImageIncomplete,
    SdkNotFound,
    AvdHomeNotFound,
    CommandLineToolsNotFound,
    JavaNotFound,
    AlreadyExists,
    DeviceDefinitionNotFound,
    ToolStartFailed,
    ToolFailed,
    TimedOut,
    VerificationFailed,
    FileSystemError,
    CleanupIncomplete,
}

/// <param name="Detail">Optional tool output or exception text, shortened and with local paths replaced.</param>
public sealed record AvdDiagnostic(AvdErrorCode Code, string Message, string? Detail = null);

public enum AvdFormFactor
{
    Phone,
    Tablet,
    Television,
}

/// <param name="Id">Also the <c>avdmanager</c> device definition id.</param>
public sealed record AvdDeviceProfile(string Id, string DisplayName, AvdFormFactor FormFactor);

/// <param name="Package">SDK package path, for example <c>system-images;android-36;google_apis;x86_64</c>.</param>
/// <param name="IsComplete">False for leftovers of an interrupted or removed installation.</param>
public sealed record AndroidSystemImage(
    string Package,
    int? ApiLevel,
    string Tag,
    string Abi,
    string? Revision,
    bool IsComplete);

/// <summary>Selected, non-sensitive settings of an AVD. Never contains filesystem paths.</summary>
public sealed record AvdProfile(
    string Name,
    AvdOwnership Ownership,
    AvdProfileState State,
    int? ApiLevel = null,
    string? Abi = null,
    string? Tag = null,
    string? SystemImagePackage = null,
    string? Device = null,
    int? ScreenWidth = null,
    int? ScreenHeight = null,
    int? ScreenDensity = null,
    string? RamSize = null,
    int? CpuCores = null,
    string? Problem = null);

public sealed record AvdInventory(IReadOnlyList<AvdProfile> Profiles, IReadOnlyList<AvdDiagnostic> Diagnostics);

public sealed record CreateAvdRequest(
    string Name,
    string DeviceProfileId,
    int ApiLevel,
    string Abi,
    string SystemImagePackage);

public sealed record AvdCreationResult(AvdProfile? Profile, IReadOnlyList<AvdDiagnostic> Diagnostics)
{
    public bool Succeeded => Profile is not null;
}

/// <summary>Discovers and validates AVD profiles and creates CrossLab-managed ones.</summary>
public interface IAvdProfileService
{
    IReadOnlyList<AvdDeviceProfile> DeviceProfiles { get; }

    AvdInventory GetInventory(CancellationToken cancellationToken);

    IReadOnlyList<AndroidSystemImage> GetSystemImages(CancellationToken cancellationToken);

    /// <summary>Returns every problem found; empty when the request fits this host.</summary>
    IReadOnlyList<AvdDiagnostic> Validate(CreateAvdRequest request, CancellationToken cancellationToken);

    /// <summary>Never overwrites an existing AVD. Failures are returned; only cancellation throws.</summary>
    Task<AvdCreationResult> CreateAsync(CreateAvdRequest request, CancellationToken cancellationToken);
}
