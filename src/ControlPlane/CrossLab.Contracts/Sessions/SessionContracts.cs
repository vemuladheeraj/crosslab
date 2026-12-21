using System.Text.Json.Serialization;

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
    int CompatibleNodes,
    string Engine = "Selenium");

public sealed record CreateSessionRequest(
    string EnvironmentId,
    string Mode,
    int? TimeoutMinutes = null,
    double? Cpu = null,
    int? MemoryMb = null,
    bool RecordVideo = false,
    Guid? TestRunId = null,
    string? TestName = null,
    IReadOnlyList<string>? Tags = null,
    string? AvdName = null,
    Guid? ProjectId = null,
    bool CaptureNetwork = false,
    string? NetworkProfile = null);

/// <summary>
/// The emulator behind an Android session. The serial identifies it on its node only; clients are not
/// given ADB access, and UiAutomator2 system ports are never exposed publicly.
/// </summary>
public sealed record AndroidSessionInfo(
    string AvdName,
    Guid? EmulatorInstanceId = null,
    string? AdbSerial = null,
    string? AppiumSessionId = null,
    string? AppiumState = null);

/// <summary>
/// Returned once on creation. <see cref="AccessToken"/>, <see cref="WebDriverUrl"/> and
/// <see cref="PlaywrightUrl"/> are never shown again.
/// </summary>
public sealed record CreateSessionResponse(
    SessionDto Session,
    string AccessToken,
    string WebDriverUrl,
    string? PlaywrightUrl = null);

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
    string? FailureReason,
    string Engine = "Selenium",
    bool RecordVideo = false,
    Guid? TestRunId = null,
    string? TestName = null,
    IReadOnlyList<string>? Tags = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AndroidSessionInfo? Android = null,
    Guid? ProjectId = null,
    Guid? OwnerUserId = null,
    bool IsWarm = false,
    bool CaptureNetwork = false,
    string? NetworkProfile = null,
    bool CanControl = false);

/// <param name="Profile">A name from <see cref="NetworkProfiles"/>, or null for the real connection.</param>
public sealed record SetNetworkProfileRequest(string? Profile);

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

public sealed record SessionQuery(
    string? State = null,
    string? Browser = null,
    string? Engine = null,
    Guid? TestRunId = null,
    int Limit = 200,
    Guid? ProjectId = null);

public sealed record CreateTestRunRequest(
    string Name,
    string? Branch = null,
    string? CommitSha = null,
    string? ExternalId = null,
    IReadOnlyList<string>? Tags = null,
    Guid? ProjectId = null);

public sealed record CompleteTestRunRequest(
    string? Status = null,
    string? Summary = null);

public sealed record TestRunDto(
    Guid Id,
    string Name,
    string? Branch,
    string? CommitSha,
    string? ExternalId,
    IReadOnlyList<string> Tags,
    string Status,
    string? Summary,
    DateTimeOffset StartedAt,
    DateTimeOffset? EndedAt,
    int TotalSessions,
    int CompletedSessions,
    int FailedSessions,
    int ActiveSessions,
    Guid? ProjectId = null);

/// <summary>Evidence together with the session it came from, for browsing across sessions.</summary>
public sealed record ArtifactListItemDto(
    ArtifactDto Artifact,
    Guid SessionId,
    string EnvironmentId,
    string? TestName,
    Guid? ProjectId);

public sealed record TestRunDetailDto(
    TestRunDto Run,
    IReadOnlyList<SessionDto> Sessions);
