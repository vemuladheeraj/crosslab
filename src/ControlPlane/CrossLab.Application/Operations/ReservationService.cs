using CrossLab.Application.Abstractions;
using CrossLab.Application.Identity;
using CrossLab.Application.Sessions;
using CrossLab.Contracts.Operations;
using CrossLab.Domain.Identity;
using CrossLab.Domain.Reservations;

namespace CrossLab.Application.Operations;

/// <summary>Books a node or an Android device for a project.</summary>
public sealed class ReservationService(
    IReservationRepository reservations,
    INodeRepository nodes,
    ISessionRepository sessions,
    ProjectService projects,
    AuditTrail audit,
    AccessContext access,
    TimeProvider clock)
{
    private static readonly TimeSpan MaxLength = TimeSpan.FromDays(7);
    private static readonly TimeSpan MaxAhead = TimeSpan.FromDays(90);
    private static readonly TimeSpan History = TimeSpan.FromDays(7);

    public async Task<IReadOnlyList<ReservationDto>> ListAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        return (await reservations.ListAsync(now - History, cancellationToken).ConfigureAwait(false))
            .Select(r => ToDto(r, now)).ToList();
    }

    public async Task<Result<ReservationDto>> CreateAsync(CreateReservationRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var now = clock.GetUtcNow();
        var starts = request.StartsAt < now ? now : request.StartsAt.ToUniversalTime();
        var ends = request.EndsAt.ToUniversalTime();
        if (ends <= starts)
        {
            return Error.Invalid("endsAt", "The end must be in the future and after the start.");
        }

        if (ends - starts > MaxLength || starts - now > MaxAhead)
        {
            return Error.Invalid("endsAt", $"Reserve at most {MaxLength.Days} days, starting within {MaxAhead.Days} days.");
        }

        if (request.Note?.Length > Reservation.MaxNoteLength)
        {
            return Error.Invalid("note", $"Use at most {Reservation.MaxNoteLength} characters.");
        }

        // Only nodes of the own organization: a shared node cannot be taken from its other users.
        if (await nodes.FindByIdAsync(request.NodeId, cancellationToken).ConfigureAwait(false) is not { RevokedAt: null } node)
        {
            return Error.Invalid("nodeId", "Unknown node.");
        }

        var avd = string.IsNullOrWhiteSpace(request.AvdName) ? null : request.AvdName.Trim();
        if (avd is not null && !node.Capabilities.Contains(SessionScheduler.AvdCapability(avd)))
        {
            return Error.Invalid("avdName", "This node does not offer that device.");
        }

        if (avd is null && !access.Can(Permissions.ReservationsManage))
        {
            return Error.Forbidden("Reserving a whole node needs an administrator. Reserve a single device instead.");
        }

        var project = await projects.ResolveAsync(request.ProjectId, cancellationToken).ConfigureAwait(false);
        if (project.Error is not null)
        {
            return project.Error;
        }

        var others = await reservations.ListForNodeAsync(node.Id, now, cancellationToken).ConfigureAwait(false);
        if (others.Any(r => r.CoversSameDevice(node.Id, avd) && r.Overlaps(starts, ends)))
        {
            return Error.Conflict("It is already reserved during that time.");
        }

        var running = await sessions.ListHeldOnNodeAsync(node.Id, cancellationToken).ConfigureAwait(false);
        if (running.Any(s => s.ProjectId != project.Value!.Id && !s.IsWarm && s.ExpiresAt > starts
            && (avd is null || string.Equals(s.AvdName, avd, StringComparison.OrdinalIgnoreCase))))
        {
            return Error.Conflict("A session of another project may still be using it at that time.");
        }

        var reservation = Reservation.Create(
            access.RequiredOrganizationId, project.Value!.Id, access.UserId!.Value, node.Id, avd, starts, ends, request.Note, now);
        reservations.Add(reservation);
        audit.Record("reservation.create", "reservation", reservation.Id, $"{node.Name}{(avd is null ? string.Empty : $"/{avd}")} until {ends:u}");
        await reservations.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return ToDto(reservation, now);
    }

    /// <summary>One's own, or any with <c>reservations:manage</c>.</summary>
    public async Task<Result<Done>> CancelAsync(Guid id, CancellationToken cancellationToken)
    {
        if (await reservations.FindAsync(id, cancellationToken).ConfigureAwait(false) is not { } reservation)
        {
            return Error.NotFound("The reservation");
        }

        if (reservation.CreatedBy != access.UserId && !access.Can(Permissions.ReservationsManage))
        {
            return Error.Forbidden("You may only cancel your own reservations.");
        }

        reservation.Cancel(clock.GetUtcNow());
        audit.Record("reservation.cancel", "reservation", id);
        await reservations.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Done.Value;
    }

    private static ReservationDto ToDto(Reservation r, DateTimeOffset now) => new(
        r.Id, r.ProjectId, r.CreatedBy, r.NodeId, r.AvdName, r.StartsAt, r.EndsAt, r.Note,
        r.CancelledAt is not null ? "Cancelled" : now >= r.EndsAt ? "Ended" : r.IsActive(now) ? "Active" : "Upcoming",
        r.CreatedAt);
}
