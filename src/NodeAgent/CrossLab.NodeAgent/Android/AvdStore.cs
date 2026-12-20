using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CrossLab.NodeAgent.Android;

/// <summary>Written inside the AVD's own folder, so it disappears when a user deletes or recreates the AVD.</summary>
internal sealed record AvdOwnershipMarker(
    int SchemaVersion,
    Guid ManagedId,
    string Name,
    string DeviceProfileId,
    string SystemImagePackage,
    DateTimeOffset CreatedAt);

/// <summary>Reads AVD files in one AVD home and owns the rules for which of them belong to CrossLab.</summary>
internal sealed partial class AvdStore(string avdHome, bool isWindows)
{
    public const string ManagedNamePrefix = "crosslab_";
    public const string MarkerFileName = "crosslab-owner.json";
    private const int MarkerSchemaVersion = 1;
    private const int MaxMarkerBytes = 16 * 1024;

    public string AvdHome { get; } = Path.GetFullPath(avdHome);

    /// <summary>Also keeps names safe as a file name and as a command-line argument.</summary>
    public static bool IsValidManagedName(string? name) => name is not null && ManagedNameRegex().IsMatch(name);

    public static bool IsFileError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or NotSupportedException;

    public static AvdOwnershipMarker NewMarker(CreateAvdRequest request, DateTimeOffset now) =>
        new(MarkerSchemaVersion, Guid.NewGuid(), request.Name, request.DeviceProfileId, request.SystemImagePackage, now);

    public IReadOnlyList<string> ListNames() =>
        !Directory.Exists(AvdHome)
            ? []
            : [.. Directory.GetFiles(AvdHome, "*.ini")
                .Select(Path.GetFileNameWithoutExtension)
                .OfType<string>()
                .Where(n => n.Length > 0)
                .Order(StringComparer.OrdinalIgnoreCase)];

    /// <summary>True when any part of an AVD with this name exists, even an incomplete one.</summary>
    public bool Exists(string name) => Path.Exists(IniPath(name)) || Path.Exists(DefaultContentPath(name));

    public AvdProfile Inspect(string name, IReadOnlyList<AndroidSystemImage> images)
    {
        try
        {
            var ini = KeyValueFile.Read(IniPath(name));
            if (ResolveContentPath(ini) is not { } content)
            {
                return Invalid(name, "The AVD content folder is missing or in an unsupported location.");
            }

            var config = KeyValueFile.Read(Path.Combine(content, "config.ini"));
            var package = SystemImageCatalog.PackageFromRelativeDirectory(config.GetValueOrDefault("image.sysdir.1"));
            var image = images.FirstOrDefault(i => i.Package == package);
            var isReady = image is { IsComplete: true };
            return new AvdProfile(
                name,
                IsManaged(name, content) ? AvdOwnership.CrossLab : AvdOwnership.User,
                isReady ? AvdProfileState.Ready : AvdProfileState.SystemImageMissing,
                image?.ApiLevel ?? SystemImageCatalog.ParseApiLevel(
                    ini.GetValueOrDefault("target") ?? config.GetValueOrDefault("target") ?? package?.Split(';')[1]),
                Text(config, "abi.type"),
                Text(config, "tag.id"),
                package,
                Text(config, "hw.device.name"),
                Number(config, "hw.lcd.width"),
                Number(config, "hw.lcd.height"),
                Number(config, "hw.lcd.density"),
                Text(config, "hw.ramSize"),
                Number(config, "hw.cpu.ncore"),
                isReady ? null : "The AVD's system image is not installed.");
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            return Invalid(name, "The AVD configuration could not be read.");
        }
    }

    public void MarkManaged(AvdOwnershipMarker marker) =>
        File.WriteAllBytes(
            Path.Combine(DefaultContentPath(marker.Name), MarkerFileName),
            JsonSerializer.SerializeToUtf8Bytes(marker, JsonSerializerOptions.Web));

    /// <summary>
    /// Removes what a failed creation left behind. Only call this when <see cref="Exists"/> was false
    /// immediately before the creation started.
    /// </summary>
    public void RemoveFailedCreation(string name)
    {
        if (!IsValidManagedName(name))
        {
            throw new ArgumentException("Only managed AVD names can be cleaned up.", nameof(name));
        }

        // The .ini goes first: without it, the Android tools no longer see a half-deleted AVD.
        File.Delete(IniPath(name));
        var content = DefaultContentPath(name);
        if (Directory.Exists(content))
        {
            Directory.Delete(content, recursive: true);
        }
    }

    /// <summary>Network and device paths are refused: opening one can send the user's Windows credentials to another host.</summary>
    internal static bool IsLocalAbsolutePath(string path, bool isWindows) =>
        isWindows
            ? path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '\\' or '/'
            : path.StartsWith('/') && !path.StartsWith("//", StringComparison.Ordinal);

    /// <summary>
    /// Ownership needs all of: the managed name prefix, the default location (not a link), and a marker for this
    /// exact name. Copies and renames therefore count as the user's. Any doubt also means the user's.
    /// </summary>
    private bool IsManaged(string name, string content)
    {
        var expected = DefaultContentPath(name);
        var comparison = isWindows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!IsValidManagedName(name)
            || !string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(content)), expected, comparison)
            || new DirectoryInfo(expected).LinkTarget is not null)
        {
            return false;
        }

        try
        {
            var file = new FileInfo(Path.Combine(expected, MarkerFileName));
            if (!file.Exists || file.LinkTarget is not null || file.Length > MaxMarkerBytes)
            {
                return false;
            }

            var marker = JsonSerializer.Deserialize<AvdOwnershipMarker>(
                File.ReadAllBytes(file.FullName), JsonSerializerOptions.Web);
            return marker is { SchemaVersion: MarkerSchemaVersion }
                && marker.ManagedId != Guid.Empty
                && marker.Name == name;
        }
        catch (Exception ex) when (IsFileError(ex) || ex is JsonException)
        {
            return false;
        }
    }

    /// <summary>Uses <c>path</c>, then <c>path.rel</c> (relative to the AVD home's parent) for moved AVD homes.</summary>
    private string? ResolveContentPath(IReadOnlyDictionary<string, string> ini)
    {
        if (ini.TryGetValue("path", out var path) && IsLocalAbsolutePath(path, isWindows) && Directory.Exists(path))
        {
            return path;
        }

        var parent = Path.GetDirectoryName(AvdHome);
        if (parent is null || !ini.TryGetValue("path.rel", out var relative) || relative.Length == 0)
        {
            return null;
        }

        var full = Path.GetFullPath(relative.Replace('\\', '/'), parent);
        var fromParent = Path.GetRelativePath(parent, full);
        var escapes = Path.IsPathRooted(fromParent) || fromParent.Split('/', '\\')[0] == "..";
        return !escapes && Directory.Exists(full) ? full : null;
    }

    private string IniPath(string name) => Path.Combine(AvdHome, $"{name}.ini");

    private string DefaultContentPath(string name) => Path.Combine(AvdHome, $"{name}.avd");

    private static AvdProfile Invalid(string name, string problem) =>
        new(name, AvdOwnership.User, AvdProfileState.Invalid, Problem: problem);

    private static string? Text(IReadOnlyDictionary<string, string> values, string key) =>
        values.TryGetValue(key, out var value) && value.Length is > 0 and <= 128 ? value : null;

    private static int? Number(IReadOnlyDictionary<string, string> values, string key) =>
        int.TryParse(values.GetValueOrDefault(key), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null;

    [GeneratedRegex(@"\Acrosslab_[A-Za-z0-9][A-Za-z0-9_\-]{0,53}\z")]
    private static partial Regex ManagedNameRegex();
}
