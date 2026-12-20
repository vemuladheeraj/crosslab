using System.Text.RegularExpressions;

namespace CrossLab.NodeAgent.Android;

/// <summary>
/// Minimal semver compatibility checker for Appium driver <c>appiumVersion</c> ranges
/// (supports caret <c>^x.y.z</c>, tilde <c>~x.y.z</c>, comparators <c>&gt;=</c>/<c>&gt;</c>/<c>&lt;=</c>/<c>&lt;</c>,
/// exact versions, and pre-release tags such as <c>^4.0.0-beta.8</c>).
/// </summary>
internal static partial class AppiumVersionMatcher
{
    private readonly record struct SemVer(int Major, int Minor, int Patch, string? PreRelease) : IComparable<SemVer>
    {
        public int CompareTo(SemVer other)
        {
            var cmp = Major.CompareTo(other.Major);
            if (cmp != 0)
            {
                return cmp;
            }

            cmp = Minor.CompareTo(other.Minor);
            if (cmp != 0)
            {
                return cmp;
            }

            cmp = Patch.CompareTo(other.Patch);
            if (cmp != 0)
            {
                return cmp;
            }

            // A stable release ranks higher than a pre-release of the same major.minor.patch.
            if (PreRelease is null && other.PreRelease is null)
            {
                return 0;
            }

            if (PreRelease is null)
            {
                return 1;
            }

            if (other.PreRelease is null)
            {
                return -1;
            }

            return string.Compare(PreRelease, other.PreRelease, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <returns><c>true</c> if compatible, <c>false</c> if incompatible, <c>null</c> if either string cannot be parsed.</returns>
    public static bool? IsCompatible(string? appiumVersion, string? range)
    {
        if (string.IsNullOrWhiteSpace(appiumVersion) || string.IsNullOrWhiteSpace(range))
        {
            return null;
        }

        if (!TryParseVersion(appiumVersion, out var actual))
        {
            return null;
        }

        // OR-branches ("^2.0.0 || ^3.0.0")
        var branches = range.Split("||", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var parsedAny = false;
        foreach (var branch in branches)
        {
            var match = MatchesBranch(actual, branch);
            if (match is true)
            {
                return true;
            }

            if (match is not null)
            {
                parsedAny = true;
            }
        }

        return parsedAny ? false : null;
    }

    private static bool? MatchesBranch(SemVer actual, string branch)
    {
        var tokens = branch.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length == 0)
        {
            return null;
        }

        foreach (var token in tokens)
        {
            var ok = MatchesToken(actual, token);
            if (ok is null)
            {
                return null;
            }

            if (ok is false)
            {
                return false;
            }
        }

        return true;
    }

    private static bool? MatchesToken(SemVer actual, string token)
    {
        if (token.StartsWith('^'))
        {
            if (!TryParseVersion(token[1..], out var min))
            {
                return null;
            }

            var upper = min.Major > 0
                ? new SemVer(min.Major + 1, 0, 0, null)
                : min.Minor > 0
                    ? new SemVer(0, min.Minor + 1, 0, null)
                    : new SemVer(0, 0, min.Patch + 1, null);
            return actual.CompareTo(min) >= 0 && actual.CompareTo(upper) < 0;
        }

        if (token.StartsWith('~'))
        {
            if (!TryParseVersion(token[1..], out var min))
            {
                return null;
            }

            var upper = new SemVer(min.Major, min.Minor + 1, 0, null);
            return actual.CompareTo(min) >= 0 && actual.CompareTo(upper) < 0;
        }

        if (token.StartsWith(">=", StringComparison.Ordinal))
        {
            return TryParseVersion(token[2..], out var v) ? actual.CompareTo(v) >= 0 : null;
        }

        if (token.StartsWith("<=", StringComparison.Ordinal))
        {
            return TryParseVersion(token[2..], out var v) ? actual.CompareTo(v) <= 0 : null;
        }

        if (token.StartsWith('>'))
        {
            return TryParseVersion(token[1..], out var v) ? actual.CompareTo(v) > 0 : null;
        }

        if (token.StartsWith('<'))
        {
            return TryParseVersion(token[1..], out var v) ? actual.CompareTo(v) < 0 : null;
        }

        var trimmed = token.TrimStart('=');
        return TryParseVersion(trimmed, out var exact) ? actual.CompareTo(exact) == 0 : null;
    }

    private static bool TryParseVersion(string text, out SemVer version)
    {
        var match = VersionRegex().Match(text.Trim());
        if (!match.Success)
        {
            version = default;
            return false;
        }

        var major = int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        var minor = match.Groups[2].Success ? int.Parse(match.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;
        var patch = match.Groups[3].Success ? int.Parse(match.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;
        var pre = match.Groups[4].Success ? match.Groups[4].Value : null;
        version = new SemVer(major, minor, patch, pre);
        return true;
    }

    [GeneratedRegex(@"^v?(\d+)(?:\.(\d+))?(?:\.(\d+))?(?:-([0-9A-Za-z.\-]+))?(?:\+[0-9A-Za-z.\-]+)?$")]
    private static partial Regex VersionRegex();
}
