namespace CrossLab.Contracts.Operations;

/// <param name="AvdName">Null reserves the whole node.</param>
public sealed record CreateReservationRequest(
    Guid NodeId, DateTimeOffset StartsAt, DateTimeOffset EndsAt, string? AvdName = null, Guid? ProjectId = null, string? Note = null);

/// <param name="Status">Upcoming, Active, Ended or Cancelled.</param>
public sealed record ReservationDto(
    Guid Id, Guid ProjectId, Guid CreatedBy, Guid NodeId, string? AvdName,
    DateTimeOffset StartsAt, DateTimeOffset EndsAt, string? Note, string Status, DateTimeOffset CreatedAt);

/// <summary>One virtual device offered by a node.</summary>
/// <param name="State">Available, InUse, Reserved or Unavailable.</param>
/// <param name="SessionId">The session using it, if the caller may see it.</param>
public sealed record DeviceDto(
    string AvdName, Guid NodeId, string NodeName, string State, string NodeStatus, bool AppiumAvailable,
    Guid? SessionId, DateTimeOffset? ReservedUntil);

public sealed record OverviewDto(
    int RunningSessions,
    int QueuedSessions,
    int StartingSessions,
    int FailedLast24Hours,
    int FinishedLast24Hours,
    double? MedianStartupSeconds,
    int OnlineNodes,
    int TotalNodes,
    int TotalCpu,
    double ReservedCpu,
    long TotalMemoryMb,
    long ReservedMemoryMb,
    int DevicesAvailable,
    int DevicesTotal,
    int RunningTestRuns);
