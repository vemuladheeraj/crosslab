namespace CrossLab.Domain.Reservations;

/// <summary>
/// Holds a node, or one Android device on it, for a project during a time window. While it is active,
/// only that project's sessions are scheduled there.
/// </summary>
public sealed class Reservation
{
    public const int MaxNoteLength = 200;

    private Reservation()
    {
    }

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; }

    public Guid ProjectId { get; private set; }

    public Guid CreatedBy { get; private set; }

    public Guid NodeId { get; private set; }

    /// <summary>Null reserves the whole node.</summary>
    public string? AvdName { get; private set; }

    public DateTimeOffset StartsAt { get; private set; }

    public DateTimeOffset EndsAt { get; private set; }

    public string? Note { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? CancelledAt { get; private set; }

    public static Reservation Create(
        Guid organizationId, Guid projectId, Guid createdBy, Guid nodeId, string? avdName,
        DateTimeOffset startsAt, DateTimeOffset endsAt, string? note, DateTimeOffset now)
    {
        if (endsAt <= startsAt)
        {
            throw new ArgumentException("A reservation must end after it starts.", nameof(endsAt));
        }

        return new Reservation
        {
            Id = Guid.NewGuid(),
            OrganizationId = organizationId,
            ProjectId = projectId,
            CreatedBy = createdBy,
            NodeId = nodeId,
            AvdName = avdName,
            StartsAt = startsAt,
            EndsAt = endsAt,
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
            CreatedAt = now,
        };
    }

    public bool IsActive(DateTimeOffset now) => CancelledAt is null && StartsAt <= now && now < EndsAt;

    public bool Overlaps(DateTimeOffset start, DateTimeOffset end) => CancelledAt is null && StartsAt < end && start < EndsAt;

    /// <summary>Two reservations compete if they cover the same device, or either one covers the whole node.</summary>
    public bool CoversSameDevice(Guid nodeId, string? avdName) =>
        NodeId == nodeId
        && (AvdName is null || avdName is null || string.Equals(AvdName, avdName, StringComparison.OrdinalIgnoreCase));

    /// <summary>Keeps a session of another project away from the reserved node or device.</summary>
    public bool Blocks(Guid nodeId, string? avdName, Guid projectId, DateTimeOffset from, DateTimeOffset until) =>
        ProjectId != projectId && NodeId == nodeId && Overlaps(from, until)
        && (AvdName is null || string.Equals(AvdName, avdName, StringComparison.OrdinalIgnoreCase));

    public void Cancel(DateTimeOffset now) => CancelledAt ??= now;
}
