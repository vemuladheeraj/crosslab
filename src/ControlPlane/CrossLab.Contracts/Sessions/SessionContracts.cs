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

/// <param name="EnvironmentId">From the catalogue, or <c>android</c>. May be empty when <paramref name="Template"/> is given.</param>
/// <param name="Mode">Automated or Manual. May be empty when <paramref name="Template"/> is given.</param>
/// <param name="Template"><c>name</c> for the newest version or <c>name@version</c>. Values given in the request win over the template's.</param>
public sealed record CreateSessionRequest(
    string EnvironmentId = "",
    string Mode = "",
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
    string? NetworkProfile = null,
    string? Template = null,
    SessionSettings? Settings = null);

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
/// Returned once on creation. The access token, the WebDriver address and the Playwright address are never
/// shown again: they contain the credential of the session.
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
    bool CanControl = false,
    SessionConfigurationDto? Configuration = null);

/// <summary>
/// What the session ran with, kept to start a comparable one later. The same image, settings and resources make
/// a run comparable, not identical: page content, timing and the host's load still differ.
/// </summary>
/// <param name="Image">The container image, including its version. Null for Android.</param>
/// <param name="Template">The template and version it was started from, e.g. <c>checkout@3</c>.</param>
/// <param name="AgentVersion">The version of the node agent that started it.</param>
/// <param name="NodeSystem">Operating system and architecture of that node.</param>
public sealed record SessionConfigurationDto(
    string? Image, int TimeoutMinutes, string? Template, SessionSettings? Settings, string? AgentVersion, string? NodeSystem);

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
    Guid? ProjectId = null,
    DateTimeOffset? Before = null);

/// <param name="Before">Only runs that started earlier: pass the last <c>startedAt</c> to get the next page.</param>
public sealed record TestRunQuery(
    string? Status = null,
    string? Branch = null,
    string? Search = null,
    Guid? ProjectId = null,
    DateTimeOffset? Before = null,
    int Limit = 50);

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
    Guid? ProjectId = null,
    TestResultCountsDto? Results = null);

/// <summary>Evidence together with the session it came from, for browsing across sessions.</summary>
public sealed record ArtifactListItemDto(
    ArtifactDto Artifact,
    Guid SessionId,
    string EnvironmentId,
    string? TestName,
    Guid? ProjectId);

public sealed record TestRunDetailDto(
    TestRunDto Run,
    IReadOnlyList<SessionDto> Sessions,
    IReadOnlyList<TestReportDto>? Reports = null);
