namespace CrossLab.Contracts.Sessions;

/// <summary>A browser offered in the catalogue.</summary>
public sealed record EnvironmentDto(
    string Id,
    string DisplayName,
    string Browser,
    string BrowserVersion,
    string Image,
    IReadOnlyList<string> Modes,
    bool Vnc,
    bool WebDriver,
    double Cpu,
    int MemoryMb,
    IReadOnlyList<string> RequiredCapabilities,
    bool Available,
    int CompatibleNodes);

public sealed record CreateSessionRequest(
    string EnvironmentId,
    string Mode,
    int? TimeoutMinutes = null,
    double? Cpu = null,
    int? MemoryMb = null);

/// <summary>
/// Returned once on creation. <see cref="AccessToken"/> and <see cref="WebDriverUrl"/> are never shown again.
/// </summary>
public sealed record CreateSessionResponse(SessionDto Session, string AccessToken, string WebDriverUrl);

public sealed record SessionDto(
    Guid Id,
    string EnvironmentId,
    string Browser,
    string BrowserVersion,
    string Mode,
    string State,
    Guid? NodeId,
    string? NodeName,
    double Cpu,
    int MemoryMb,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? ReadyAt,
    DateTimeOffset? EndedAt,
    string CleanupState,
    string? FailureReason);

/// <summary>How to watch a running session. The ticket expires after a few minutes.</summary>
public sealed record SessionConnectionDto(string ViewerPath, string ViewerPassword, DateTimeOffset ExpiresAt);

public sealed record SessionEventDto(DateTimeOffset At, string Type, string Message);

public sealed record ArtifactDto(
    Guid Id,
    string Kind,
    string FileName,
    string ContentType,
    long SizeBytes,
    string Sha256,
    DateTimeOffset CreatedAt);
