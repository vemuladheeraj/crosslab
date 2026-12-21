namespace CrossLab.Domain.Sessions;

/// <summary>How a session's browser is set up. Validated before it gets here; null values keep the image's own.</summary>
public sealed record RuntimeSettings(
    int? ScreenWidth, int? ScreenHeight, string? Locale, string? TimeZone, IReadOnlyDictionary<string, string>? Variables);
