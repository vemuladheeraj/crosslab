using System.Text.RegularExpressions;

namespace CrossLab.Contracts.Sessions;

/// <summary>How a session's browser is set up, apart from its version and resources. Every value is optional.</summary>
/// <param name="ScreenWidth">Pixels. Selenium environments only; Playwright tests set their own viewport.</param>
/// <param name="ScreenHeight">Pixels.</param>
/// <param name="Locale">Language tag such as <c>de-DE</c>. Chrome and Edge with WebDriver only.</param>
/// <param name="TimeZone">IANA name such as <c>Europe/Berlin</c>.</param>
/// <param name="Variables">Display variables of the browser image: <c>SE_SCREEN_DEPTH</c> and <c>SE_SCREEN_DPI</c>.</param>
public sealed record SessionSettings(
    int? ScreenWidth = null,
    int? ScreenHeight = null,
    string? Locale = null,
    string? TimeZone = null,
    IReadOnlyDictionary<string, string>? Variables = null)
{
    public bool IsEmpty() =>
        ScreenWidth is null && ScreenHeight is null && Locale is null && TimeZone is null && Variables is null or { Count: 0 };
}

/// <summary>
/// What session settings may contain. Checked by the control plane when a session or template is created and
/// again by the node before it starts a container, so neither side has to trust the other.
/// </summary>
public static partial class SessionSettingsRules
{
    public const int MinScreen = 320;
    public const int MaxScreen = 3840;

    /// <summary>
    /// Harmless display settings of the browser images. Everything else is refused: variables can switch off
    /// protections such as the viewer's password.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> AllowedVariables = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["SE_SCREEN_DEPTH"] = @"\A(16|24)\z",
        ["SE_SCREEN_DPI"] = @"\A(72|96|120|144|192)\z",
    };

    /// <summary>The node capability that says it understands these settings. Older agents would ignore them.</summary>
    public const string Capability = "session-settings";

    /// <returns>One message per problem, keyed by the setting; empty if everything is allowed.</returns>
    public static IReadOnlyDictionary<string, string> Validate(SessionSettings? settings)
    {
        var problems = new Dictionary<string, string>(StringComparer.Ordinal);
        if (settings is null)
        {
            return problems;
        }

        if (settings.ScreenWidth is null != settings.ScreenHeight is null
            || settings.ScreenWidth is < MinScreen or > MaxScreen
            || settings.ScreenHeight is < MinScreen or > MaxScreen)
        {
            problems["screen"] = $"Give both screen width and height, each between {MinScreen} and {MaxScreen} pixels.";
        }

        if (settings.Locale is { } locale && !LocaleTag().IsMatch(locale))
        {
            problems["locale"] = "Use a language tag such as en-US, de-DE or pt-BR.";
        }

        if (settings.TimeZone is { } zone && !ZoneName().IsMatch(zone))
        {
            problems["timeZone"] = "Use an IANA time zone such as Europe/Berlin or UTC.";
        }

        foreach (var (name, value) in settings.Variables ?? new Dictionary<string, string>())
        {
            if (!AllowedVariables.TryGetValue(name, out var pattern))
            {
                problems["variables"] = $"'{name}' cannot be set. Allowed: {string.Join(", ", AllowedVariables.Keys)}.";
            }
            else if (value is null || !Regex.IsMatch(value, pattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)))
            {
                problems["variables"] = $"'{name}' has a value that is not supported.";
            }
        }

        return problems;
    }

    [GeneratedRegex(@"\A[a-z]{2,3}(-[A-Z][a-z]{3})?(-([A-Z]{2}|[0-9]{3}))?\z", RegexOptions.CultureInvariant)]
    private static partial Regex LocaleTag();

    [GeneratedRegex(@"\A(UTC|[A-Z][A-Za-z_+\-0-9]{1,30}(/[A-Z][A-Za-z_+\-0-9]{1,30}){1,2})\z", RegexOptions.CultureInvariant)]
    private static partial Regex ZoneName();
}
