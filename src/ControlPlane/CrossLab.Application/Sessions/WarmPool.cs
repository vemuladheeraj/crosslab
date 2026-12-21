using CrossLab.Application.Abstractions;
using CrossLab.Application.Identity;
using CrossLab.Application.Nodes;
using CrossLab.Domain.Identity;
using CrossLab.Domain.Sessions;
using Microsoft.Extensions.Options;

namespace CrossLab.Application.Sessions;

/// <summary>
/// Keeps browsers started in advance for organizations that ask for it. Each is used once, by one session, and
/// is stopped when a waiting session needs its place. Off unless an organization configures it, and never used
/// for emulators, which are too heavy to keep idle.
/// </summary>
public sealed class WarmPool(ISessionRepository sessions, IOptions<SessionOptions> options, TimeProvider clock)
{
    private readonly SessionOptions _options = options.Value;

    /// <summary>One prepared browser that no organization asks for any more: its pool was turned off or made smaller.</summary>
    public static BrowserSession? FindSurplus(IReadOnlyDictionary<Guid, Organization> organizations, IReadOnlyCollection<BrowserSession> open) =>
        open.Where(s => s is { IsWarm: true, State: SessionState.Queued or SessionState.Ready })
            .GroupBy(s => (s.OrganizationId, Environment: s.EnvironmentId.ToUpperInvariant()))
            .Where(pool => pool.Count() > Wanted(organizations.GetValueOrDefault(pool.Key.OrganizationId), pool.Key.Environment))
            .Select(pool => pool.OrderBy(s => s.CreatedAt).First())
            .FirstOrDefault();

    private static int Wanted(Organization? organization, string environment) =>
        (organization?.WarmPool ?? [])
            .Sum(entry => OrganizationService.TryParseWarm(entry, out var id, out var count)
                && string.Equals(id, environment, StringComparison.OrdinalIgnoreCase) ? count : 0);

    /// <summary>Called only while nobody is waiting. Starts at most one session per pass.</summary>
    public async Task TopUpAsync(
        IEnumerable<Organization> organizations, IReadOnlyCollection<BrowserSession> open, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(organizations);
        var now = clock.GetUtcNow();
        foreach (var organization in organizations.Where(o => o.WarmPool.Count > 0))
        {
            foreach (var entry in organization.WarmPool)
            {
                if (!OrganizationService.TryParseWarm(entry, out var id, out var wanted)
                    || !_options.Environments.TryGetValue(id, out var environment)
                    || open.Count(s => s is { IsWarm: true, IsTerminal: false } && s.OrganizationId == organization.Id
                        && string.Equals(s.EnvironmentId, id, StringComparison.OrdinalIgnoreCase)) >= wanted)
                {
                    continue;
                }

                // A pool that cannot start must not create failed sessions without end.
                if (await sessions.HasRecentWarmFailureAsync(organization.Id, now.AddMinutes(-5), cancellationToken).ConfigureAwait(false))
                {
                    break;
                }

                var session = BrowserSession.Create(
                    id, environment.Browser, environment.Version, environment.Image, SessionMode.Automated,
                    environment.Cpu, environment.MemoryMb, _options.WarmIdleMinutes,
                    NodeSecrets.Hash(NodeSecrets.Generate()), NodeSecrets.Generate(), now,
                    SessionService.ParseEngine(environment.Engine)).AsWarm(organization.Id);
                sessions.Add(session);
                session.Enqueue(now);
                sessions.RecordState(session, now, "Started in advance for the warm pool.");
                await sessions.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                return;
            }
        }
    }
}
