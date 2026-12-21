using CrossLab.Application.Sessions;
using CrossLab.Application.Abstractions;
using CrossLab.Application.Identity;
using CrossLab.Contracts.Operations;
using CrossLab.Domain.Nodes;
using CrossLab.Domain.Sessions;

namespace CrossLab.Application.Operations;

/// <summary>Read models over nodes and sessions: devices and the operational overview.</summary>
public sealed class FleetService(
    INodeRepository nodes, ISessionRepository sessions, IReservationRepository reservations, AccessContext access, TimeProvider clock)
{
    private const string AvdPrefix = "android:avd:";

    public async Task<IReadOnlyList<DeviceDto>> ListDevicesAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var devices = new List<DeviceDto>();
        // The system scope (installation metrics) counts every node; people see their own and shared ones.
        var candidates = access.IsSystem
            ? await nodes.ListAsync(cancellationToken).ConfigureAwait(false)
            : await nodes.ListUsableAsync(access.RequiredOrganizationId, cancellationToken).ConfigureAwait(false);
        foreach (var node in candidates)
        {
            var avds = node.Capabilities.Where(c => c.StartsWith(AvdPrefix, StringComparison.Ordinal)).Select(c => c[AvdPrefix.Length..]).ToList();
            if (avds.Count == 0 || node.RevokedAt is not null)
            {
                continue;
            }

            var own = node.OrganizationId == access.OrganizationId;
            var held = await sessions.ListHeldOnNodeAsync(node.Id, cancellationToken).ConfigureAwait(false);
            var booked = await reservations.ListForNodeAsync(node.Id, now, cancellationToken).ConfigureAwait(false);
            foreach (var avd in avds)
            {
                var session = held.FirstOrDefault(s => string.Equals(s.AvdName, avd, StringComparison.OrdinalIgnoreCase));
                var reservation = booked.FirstOrDefault(r => r.CoversSameDevice(node.Id, avd) && r.IsActive(now));
                var usable = Application.Sessions.SessionScheduler.IsHealthy(node) && node.Capabilities.Contains("android:ready");
                var visible = session is { ProjectId: { } project } && session.OrganizationId == access.OrganizationId && access.CanSeeProject(project);
                devices.Add(new DeviceDto(
                    avd, node.Id, own ? node.Name : "shared node",
                    !usable ? "Unavailable" : session is not null ? "InUse" : reservation is not null ? "Reserved" : "Available",
                    node.Status.ToString(), SessionScheduler.OffersAppium(node),
                    visible ? session!.Id : null, reservation?.EndsAt));
            }
        }

        return devices.OrderBy(d => d.AvdName, StringComparer.Ordinal).ThenBy(d => d.NodeName, StringComparer.Ordinal).ToList();
    }

    public async Task<OverviewDto> GetOverviewAsync(CancellationToken cancellationToken)
    {
        var statistics = await sessions.GetStatisticsAsync(clock.GetUtcNow().AddDays(-1), cancellationToken).ConfigureAwait(false);
        var all = (await nodes.ListAsync(cancellationToken).ConfigureAwait(false)).Where(n => n.RevokedAt is null).ToList();
        var online = all.Where(n => n.Status == NodeStatus.Online).ToList();
        var load = await sessions.ListNodeLoadAsync(online.Select(n => n.Id).ToList(), cancellationToken).ConfigureAwait(false);
        var devices = await ListDevicesAsync(cancellationToken).ConfigureAwait(false);
        int Open(params SessionState[] states) => states.Sum(s => statistics.Open.GetValueOrDefault(s));
        return new OverviewDto(
            Open(SessionState.Ready, SessionState.Running),
            Open(SessionState.Requested, SessionState.Queued),
            Open(SessionState.Allocating, SessionState.Starting),
            statistics.Finished.Where(f => IsFailure(f.Key)).Sum(f => f.Value),
            statistics.Finished.Sum(f => f.Value),
            Median(statistics.StartupSeconds),
            online.Count, all.Count,
            online.Sum(n => n.CpuCount), load.Sum(l => l.Cpu),
            online.Sum(n => n.MemoryMb), load.Sum(l => l.MemoryMb),
            devices.Count(d => d.State == "Available"), devices.Count,
            statistics.RunningTestRuns);
    }

    public static bool IsFailure(SessionState state) =>
        state is SessionState.AllocationFailed or SessionState.StartupFailed or SessionState.ExecutionFailed or SessionState.TimedOut;

    public static double? Median(IReadOnlyList<double> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (values.Count == 0)
        {
            return null;
        }

        var sorted = values.Order().ToList();
        var middle = sorted.Count / 2;
        return Math.Round(sorted.Count % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2, 1);
    }
}
