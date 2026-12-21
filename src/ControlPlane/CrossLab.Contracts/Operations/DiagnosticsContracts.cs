namespace CrossLab.Contracts.Operations;

/// <summary>Values of <see cref="DiagnosticCheckDto.Status"/>.</summary>
public static class DiagnosticStatus
{
    public const string Ok = "ok";
    public const string Warning = "warning";
    public const string Error = "error";

    /// <summary>Not in use here, so nothing to check. Never a problem.</summary>
    public const string Off = "off";
}

/// <param name="Id">Stable, for scripts and documentation, e.g. <c>node.disk</c>.</param>
/// <param name="Subject">What was checked: a node's name, or null for the installation.</param>
/// <param name="Action">What to do about it. Null when there is nothing to do.</param>
public sealed record DiagnosticCheckDto(
    string Id, string Area, string? Subject, string Status, string Summary, string? Action = null);

/// <param name="Status">The worst status of all checks.</param>
public sealed record DiagnosticsDto(
    string Status, string Version, DateTimeOffset CheckedAt, IReadOnlyList<DiagnosticCheckDto> Checks);
