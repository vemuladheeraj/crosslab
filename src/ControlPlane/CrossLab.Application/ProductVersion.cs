using System.Reflection;

namespace CrossLab.Application;

/// <summary>The version of this installation, from the build.</summary>
public static class ProductVersion
{
    /// <summary>Including a pre-release label, without the commit.</summary>
    public static readonly string Text =
        typeof(ProductVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? "0.0.0";

    /// <summary>Major, minor and patch only: a beta counts as the version it leads to.</summary>
    public static readonly Version Current = Parse(Text) ?? new Version(0, 0, 0);

    /// <returns>Null if the text is not a semantic version.</returns>
    public static Version? Parse(string? text)
    {
        var core = text?.Split('+')[0].Split('-')[0].Split('.');
        return core is { Length: 3 }
            && int.TryParse(core[0], System.Globalization.NumberStyles.None, null, out var major)
            && int.TryParse(core[1], System.Globalization.NumberStyles.None, null, out var minor)
            && int.TryParse(core[2], System.Globalization.NumberStyles.None, null, out var patch)
            ? new Version(major, minor, patch)
            : null;
    }
}
