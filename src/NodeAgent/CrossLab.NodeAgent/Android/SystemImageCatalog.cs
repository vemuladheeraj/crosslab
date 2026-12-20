using System.Globalization;
using System.Text.RegularExpressions;

namespace CrossLab.NodeAgent.Android;

/// <summary>Finds installed system images under <c>&lt;sdk&gt;/system-images/&lt;api&gt;/&lt;tag&gt;/&lt;abi&gt;</c>.</summary>
internal static partial class SystemImageCatalog
{
    public static IReadOnlyList<AndroidSystemImage> Find(
        IAndroidHostEnvironment environment, string sdkRoot, CancellationToken cancellationToken)
    {
        var images = new List<AndroidSystemImage>();
        foreach (var platformDirectory in environment.GetDirectories(Path.Combine(sdkRoot, "system-images")))
        {
            foreach (var tagDirectory in environment.GetDirectories(platformDirectory))
            {
                foreach (var abiDirectory in environment.GetDirectories(tagDirectory))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    images.Add(Read(
                        environment,
                        abiDirectory,
                        Path.GetFileName(platformDirectory),
                        Path.GetFileName(tagDirectory),
                        Path.GetFileName(abiDirectory)));
                }
            }
        }

        return [.. images.OrderBy(i => i.Package, StringComparer.Ordinal)];
    }

    public static bool IsValidPackage(string? package) => package is not null && PackageRegex().IsMatch(package);

    /// <summary>API level of a platform id such as <c>android-36</c>, <c>android-36.1</c> or <c>android-35-ext14</c>.</summary>
    public static int? ParseApiLevel(string? platform)
    {
        var match = PlatformRegex().Match(platform ?? string.Empty);
        return match.Success ? int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) : null;
    }

    /// <summary>Converts <c>image.sysdir.1</c>, which uses the separators of the OS that wrote it, to a package path.</summary>
    public static string? PackageFromRelativeDirectory(string? directory)
    {
        var package = directory is null
            ? null
            : string.Join(';', directory.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries));
        return IsValidPackage(package) ? package : null;
    }

    private static AndroidSystemImage Read(
        IAndroidHostEnvironment environment, string directory, string platform, string tag, string abi)
    {
        var propertiesPath = Path.Combine(directory, "source.properties");
        var hasMetadata = environment.FileExists(Path.Combine(directory, "package.xml"));
        IReadOnlyDictionary<string, string> properties = new Dictionary<string, string>();
        if (environment.FileExists(propertiesPath))
        {
            try
            {
                properties = KeyValueFile.Read(propertiesPath);
                hasMetadata = true;
            }
            catch (Exception ex) when (AvdStore.IsFileError(ex))
            {
                // Unreadable metadata: rely on package.xml, if there is one.
            }
        }

        return new AndroidSystemImage(
            $"system-images;{platform};{tag};{abi}",
            ParseApiLevel($"android-{properties.GetValueOrDefault("AndroidVersion.ApiLevel")}") ?? ParseApiLevel(platform),
            tag,
            abi,
            properties.GetValueOrDefault("Pkg.Revision"),
            // avdmanager only recognises packages with metadata, and the emulator needs the image itself.
            hasMetadata && environment.FileExists(Path.Combine(directory, "system.img")));
    }

    [GeneratedRegex(@"\Asystem-images;android-[A-Za-z0-9.\-]+;[A-Za-z0-9_\-]+;[A-Za-z0-9_\-]+\z")]
    private static partial Regex PackageRegex();

    [GeneratedRegex(@"\Aandroid-([0-9]{1,4})(?:[.\-]|\z)")]
    private static partial Regex PlatformRegex();
}
