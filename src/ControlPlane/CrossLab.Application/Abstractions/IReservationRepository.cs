using CrossLab.Domain.Reservations;

namespace CrossLab.Application.Abstractions;

public interface IReservationRepository
{
    /// <summary>Visible reservations that end after the given time, earliest first. Includes cancelled ones.</summary>
    Task<IReadOnlyList<Reservation>> ListAsync(DateTimeOffset endsAfter, CancellationToken cancellationToken);

    /// <summary>
    /// Every open reservation of a node, including those of projects the actor cannot see, so that a conflict
    /// is found even when its details must not be shown.
    /// </summary>
    Task<IReadOnlyList<Reservation>> ListForNodeAsync(Guid nodeId, DateTimeOffset endsAfter, CancellationToken cancellationToken);

    Task<Reservation?> FindAsync(Guid id, CancellationToken cancellationToken);

    void Add(Reservation reservation);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}
