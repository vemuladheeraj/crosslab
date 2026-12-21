using System.Text.RegularExpressions;

namespace CrossLab.Contracts.Sessions;

/// <summary>A short-lived invitation to the live stream of an Android session.</summary>
/// <param name="Mode"><c>control</c> or <c>view</c>. The server enforces it, whatever the client does.</param>
public sealed record AndroidStreamConnectionDto(string Url, string Mode, DateTimeOffset ExpiresAt);

public sealed record AndroidDeviceInfoDto(
    string? Model,
    string? AndroidVersion,
    string? ApiLevel,
    string? Abi,
    int Width,
    int Height,
    int Density,
    int Rotation,
    bool IsTelevision,
    bool AirplaneMode,
    string? TimeZone,
    string? Locale,
    int? BatteryPercent,
    string? FocusedApp,
    IReadOnlyList<string> InstalledApps);

/// <summary>Changes to a running emulator. Only the fields that are set are applied.</summary>
/// <param name="Rotation">Quarter turns, 0 to 3. Apps that fix their orientation do not turn.</param>
/// <param name="NetworkProfile">A name from <see cref="NetworkProfiles"/>, or "none" for the full connection.</param>
/// <param name="TimeZone">An IANA name such as <c>Europe/Berlin</c>.</param>
/// <param name="Locale">A BCP 47 tag such as <c>de-DE</c> for the app in <paramref name="PackageName"/>, Android 13 and later.</param>
public sealed record AndroidDeviceSettingsRequest(
    int? Rotation = null,
    string? NetworkProfile = null,
    double? Latitude = null,
    double? Longitude = null,
    string? TimeZone = null,
    string? Locale = null,
    string? PackageName = null);

public sealed record AndroidDeviceSettingsResultDto(bool Succeeded, string Message);

/// <summary>Checked by the API and again by the node, because every value ends up in an ADB command.</summary>
public static partial class AndroidDeviceSettings
{
    public static string? Validate(AndroidDeviceSettingsRequest? request)
    {
        if (request is null || request == new AndroidDeviceSettingsRequest())
        {
            return "Name at least one setting to change.";
        }

        if (request.Rotation is < 0 or > 3)
        {
            return "Rotation must be 0, 1, 2 or 3.";
        }

        if (request.NetworkProfile is { } network
            && !string.Equals(network, NetworkProfiles.None, StringComparison.OrdinalIgnoreCase)
            && NetworkProfiles.Find(network) is null)
        {
            return $"Choose a network profile: {string.Join(", ", NetworkProfiles.All.Select(p => p.Name))} or {NetworkProfiles.None}.";
        }

        if (request.Latitude.HasValue != request.Longitude.HasValue
            || request.Latitude is < -90 or > 90 or double.NaN
            || request.Longitude is < -180 or > 180 or double.NaN)
        {
            return "Give a latitude from -90 to 90 together with a longitude from -180 to 180.";
        }

        if (request.TimeZone is { } zone && (zone.Length > 64 || !TimeZoneName().IsMatch(zone)))
        {
            return "Use an IANA time zone name such as Europe/Berlin.";
        }

        if (request.Locale is { } locale
            && (locale.Length > 35 || !LocaleTag().IsMatch(locale) || !AndroidAppNameValidator.IsValidPackageName(request.PackageName)))
        {
            return "Give a language tag such as de-DE together with the package name of an installed app.";
        }

        return null;
    }

    [GeneratedRegex(@"^[A-Za-z]+(?:[/_+-][A-Za-z0-9]+)*\z")]
    private static partial Regex TimeZoneName();

    [GeneratedRegex(@"^[A-Za-z]{2,8}(?:-[A-Za-z0-9]{1,8})*\z")]
    private static partial Regex LocaleTag();
}
