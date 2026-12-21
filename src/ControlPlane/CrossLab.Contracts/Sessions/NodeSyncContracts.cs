namespace CrossLab.Contracts.Sessions;

/// <summary>Values of <see cref="SessionReport.Phase"/>.</summary>
public static class SessionPhases
{
    public const string Starting = "starting";
    public const string Ready = "ready";
    public const string Failed = "failed";
    public const string Removed = "removed";
}

/// <summary>Values of <see cref="SessionAssignment.Action"/>.</summary>
public static class SessionActions
{
    /// <summary>A container must exist; create it if it does not.</summary>
    public const string Run = "run";

    /// <summary>Collect container logs, remove the container and report <c>removed</c>.</summary>
    public const string Remove = "remove";
}

public sealed record SessionReport(
    Guid SessionId,
    string Phase,
    string? Message = null,
    string? WebDriverSessionId = null,
    string? ContainerLog = null,
    AndroidSessionInfo? Android = null,
    int? SystemPort = null);

/// <summary>Sent by a node every few seconds: what happened since the last sync.</summary>
public sealed record NodeSyncRequest(IReadOnlyList<SessionReport> Reports);

/// <summary>
/// The desired state of one session on a node. A node must remove any session container that is not
/// listed with <see cref="SessionActions.Run"/>.
/// </summary>
public sealed record SessionAssignment(
    Guid SessionId,
    string Action,
    bool Provisioned,
    string Browser,
    string Image,
    string Mode,
    double Cpu,
    int MemoryMb,
    DateTimeOffset ExpiresAt,
    string? RuntimeSecret,
    string Engine = "Selenium",
    bool RecordVideo = false,
    string? AvdName = null,
    bool CaptureNetwork = false,
    string? NetworkProfile = null,
    SessionSettings? Settings = null);

public sealed record NodeSyncResponse(IReadOnlyList<SessionAssignment> Sessions, int SyncIntervalSeconds);
