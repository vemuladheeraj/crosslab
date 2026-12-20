namespace CrossLab.NodeAgent.Android;

public sealed record AndroidReservation(Guid SessionId, string AvdName, int CpuCores, int MemoryMb);

/// <summary>
/// What Android sessions hold on this host. The control plane schedules across all runtimes; this is the
/// node's own guard against two sessions sharing an AVD or using more than the machine has.
/// </summary>
public sealed class AndroidResourceReservations(IAndroidHostEnvironment environment)
{
    private readonly Lock _sync = new();
    private readonly Dictionary<Guid, AndroidReservation> _held = [];

    public IReadOnlyList<AndroidReservation> Held
    {
        get
        {
            lock (_sync)
            {
                return [.. _held.Values];
            }
        }
    }

    /// <summary>Atomically checks and records a reservation.</summary>
    /// <returns>Why the reservation was refused, or null if it is held now.</returns>
    public string? TryReserve(AndroidReservation request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.CpuCores <= 0 || request.MemoryMb <= 0)
        {
            return "CPU cores and memory must be positive.";
        }

        lock (_sync)
        {
            if (_held.ContainsKey(request.SessionId))
            {
                return "This session already holds a reservation.";
            }

            if (_held.Values.Any(r => string.Equals(r.AvdName, request.AvdName, StringComparison.OrdinalIgnoreCase)))
            {
                return $"AVD '{request.AvdName}' is already reserved by another session.";
            }

            var freeCpu = environment.CpuCount - _held.Values.Sum(r => r.CpuCores);
            if (request.CpuCores > freeCpu)
            {
                return $"Not enough CPU for this emulator: {request.CpuCores} cores requested, {freeCpu} free.";
            }

            var freeMemory = environment.TotalMemoryMb - _held.Values.Sum(r => (long)r.MemoryMb);
            if (request.MemoryMb > freeMemory)
            {
                return $"Not enough memory for this emulator: {request.MemoryMb} MB requested, {freeMemory} MB free.";
            }

            _held[request.SessionId] = request;
            return null;
        }
    }

    /// <summary>Safe to repeat.</summary>
    public void Release(Guid sessionId)
    {
        lock (_sync)
        {
            _held.Remove(sessionId);
        }
    }
}
