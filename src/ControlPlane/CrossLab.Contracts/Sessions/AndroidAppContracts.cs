using System.Text.RegularExpressions;

namespace CrossLab.Contracts.Sessions;

/// <summary>Validates Android package and activity names so ADB commands never accept shell metacharacters or flags.</summary>
public static partial class AndroidAppNameValidator
{
    public const int MaxPackageLength = 255;
    public const int MaxActivityLength = 255;

    /// <summary>Matches standard Android application IDs such as <c>com.crosslab.demo</c>.</summary>
    public static bool IsValidPackageName(string? packageName) =>
        !string.IsNullOrWhiteSpace(packageName)
        && packageName.Length <= MaxPackageLength
        && PackageRegex().IsMatch(packageName);

    /// <summary>Matches a relative (<c>.MainActivity</c>) or qualified (<c>com.crosslab.demo.MainActivity</c>) activity name.</summary>
    public static bool IsValidActivityName(string? activityName) =>
        !string.IsNullOrWhiteSpace(activityName)
        && activityName.Length <= MaxActivityLength
        && ActivityRegex().IsMatch(activityName);

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_]*(\.[A-Za-z][A-Za-z0-9_]*)+$")]
    private static partial Regex PackageRegex();

    [GeneratedRegex(@"^(\.?[A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_]*)*)$")]
    private static partial Regex ActivityRegex();
}

public sealed record AndroidAppInfoDto(
    string PackageName,
    bool Installed,
    string? VersionName = null,
    string? VersionCode = null,
    string? ApkPath = null);

public sealed record AndroidAppInstallResultDto(
    bool Installed,
    string? PackageName,
    string? VersionName,
    string? VersionCode,
    string Sha256,
    long SizeBytes,
    string? Message = null);

public sealed record AndroidAppActionRequest(
    string PackageName,
    string? Activity = null);

public sealed record AndroidAppActionResultDto(
    bool Succeeded,
    string PackageName,
    string Message);

public sealed record AndroidRecordingStartRequest(
    int? MaxDurationSeconds = null);

public sealed record AndroidRecordingStatusDto(
    bool Recording,
    string? State = null,
    string? FileName = null,
    DateTimeOffset? StartedAt = null);
