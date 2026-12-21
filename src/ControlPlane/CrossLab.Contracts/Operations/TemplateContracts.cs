using CrossLab.Contracts.Sessions;

namespace CrossLab.Contracts.Operations;

/// <summary>
/// A named, versioned way to start a session. Saving again under the same name adds a version; versions never
/// change, so <c>checkout@3</c> always means the same thing.
/// </summary>
/// <param name="EnvironmentId">An environment from the catalogue, or <c>android</c>.</param>
/// <param name="AvdName">The emulator image, for Android templates.</param>
public sealed record SaveTemplateRequest(
    string EnvironmentId,
    string? Description = null,
    string? AvdName = null,
    string? Mode = null,
    int? TimeoutMinutes = null,
    double? Cpu = null,
    int? MemoryMb = null,
    bool RecordVideo = false,
    bool CaptureNetwork = false,
    string? NetworkProfile = null,
    SessionSettings? Settings = null);

/// <param name="Source">"organization", or "extension:&lt;id&gt;" for read-only templates of the installation.</param>
public sealed record TemplateDto(
    string Name,
    int Version,
    string Source,
    SaveTemplateRequest Definition,
    DateTimeOffset? CreatedAt,
    Guid? CreatedBy);
