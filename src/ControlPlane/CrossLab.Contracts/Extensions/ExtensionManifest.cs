using CrossLab.Contracts.Operations;

namespace CrossLab.Contracts.Extensions;

/// <summary>
/// An extension is a JSON file that the operator puts into the extensions folder. It declares things and never
/// contains code: anything that must run does so in the author's own service, which receives events by webhook
/// and answers over the public API.
/// </summary>
/// <param name="ManifestVersion">1.</param>
/// <param name="Id">Lower-case reverse-DNS style name, e.g. <c>acme.nightly-browsers</c>.</param>
/// <param name="Version">The extension's own semantic version.</param>
/// <param name="MinCrossLab">The oldest CrossLab version it works with, e.g. <c>0.2.0</c>.</param>
/// <param name="MaxCrossLab">The first version it no longer works with; null for no limit.</param>
/// <param name="Environments">Additional browsers for the catalogue, keyed by environment id.</param>
/// <param name="Templates">Read-only templates for every organization, e.g. browser setups or emulator profiles.</param>
/// <param name="Webhooks">Receivers of events: notifications, artifact processors and result integrations.</param>
public sealed record ExtensionManifest(
    int ManifestVersion,
    string Id,
    string Version,
    string MinCrossLab,
    string? MaxCrossLab = null,
    string? Description = null,
    IReadOnlyDictionary<string, ExtensionEnvironment>? Environments = null,
    IReadOnlyDictionary<string, SaveTemplateRequest>? Templates = null,
    IReadOnlyList<ExtensionWebhook>? Webhooks = null);

/// <param name="Image">A pinned image that the nodes' <c>AllowedImagePrefixes</c> accept.</param>
public sealed record ExtensionEnvironment(
    string DisplayName, string Browser, string Version, string Image, string Engine = "Selenium", double Cpu = 2, int MemoryMb = 2048);

/// <param name="Url">https, or http when the operator allows it.</param>
/// <param name="Events">From <see cref="IntegrationEvents"/>.</param>
/// <param name="OrganizationId">Only events of this organization; null for all.</param>
public sealed record ExtensionWebhook(string Name, Uri Url, IReadOnlyList<string> Events, Guid? OrganizationId = null);

/// <summary>Event names and the headers a delivery carries.</summary>
public static class IntegrationEvents
{
    public const string SessionReady = "session.ready";
    public const string SessionEnded = "session.ended";
    public const string ArtifactCreated = "artifact.created";
    public const string RunCompleted = "run.completed";
    public const string ResultsImported = "results.imported";

    public static readonly IReadOnlyList<string> All = [SessionReady, SessionEnded, ArtifactCreated, RunCompleted, ResultsImported];

    /// <summary><c>sha256=</c> and the hex HMAC-SHA256 of "timestamp.body" with the extension's secret.</summary>
    public const string SignatureHeader = "X-CrossLab-Signature";
    public const string TimestampHeader = "X-CrossLab-Timestamp";
    public const string EventHeader = "X-CrossLab-Event";
    public const string DeliveryHeader = "X-CrossLab-Delivery";
}

/// <summary>The body of a delivery. <see cref="Data"/> holds ids and states, never credentials or file contents.</summary>
public sealed record IntegrationEventDto(
    Guid Id, string Type, DateTimeOffset At, Guid OrganizationId, Guid? ProjectId, IReadOnlyDictionary<string, string?> Data);

/// <summary>What the operator sees of an extension.</summary>
/// <param name="Status">Active, or Rejected with the reasons in <paramref name="Problems"/>.</param>
public sealed record ExtensionDto(
    string Id, string? Version, string Status, string? Description, IReadOnlyList<string> Problems,
    IReadOnlyList<string> Environments, IReadOnlyList<string> Templates, IReadOnlyList<string> Webhooks);
