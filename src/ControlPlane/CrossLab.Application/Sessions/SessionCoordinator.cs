using System.Text.Json;
using CrossLab.Application.Abstractions;
using CrossLab.Domain.Identity;
using CrossLab.Domain.Nodes;
using CrossLab.Domain.Reservations;
using CrossLab.Domain.Sessions;
using Microsoft.Extensions.Options;

namespace CrossLab.Application.Sessions;

/// <summary>
/// The periodic pass that moves sessions forward: allocation, timeouts, node loss and evidence capture.
/// All state is in the database, so it resumes correctly after an API restart. Exactly one API instance may
/// run it: capacity is checked and reserved without a lock.
/// </summary>
public sealed class SessionCoordinator(
    ISessionRepository sessions,
    INodeRepository nodes,
    IReservationRepository reservations,
    IOrganizationRepository organizations,
    INodeGateway gateway,
    ArtifactService artifacts,
    WarmPool warmPool,
    IOptions<SessionOptions> options,
    TimeProvider clock)
{
    private static readonly TimeSpan EvidenceTimeout = TimeSpan.FromMinutes(2);

    /// <summary>
    /// An agent removes every container by itself once it loses contact (its control plane lease), so after
    /// this long nothing of a revoked node's sessions is left.
    /// </summary>
    private static readonly TimeSpan RevokedCleanup = TimeSpan.FromMinutes(5);

    private readonly SessionOptions _options = options.Value;

    public async Task TickAsync(CancellationToken cancellationToken)
    {
        var allNodes = await nodes.ListAsync(cancellationToken).ConfigureAwait(false);
        var open = await sessions.ListOpenAsync(cancellationToken).ConfigureAwait(false);
        foreach (var id in open.Where(s => s.State != SessionState.Queued).Select(s => s.Id).ToList())
        {
            if (open.FirstOrDefault(s => s.Id == id) is { } session
                && !await AdvanceAsync(session, allNodes, cancellationToken).ConfigureAwait(false))
            {
                open = await sessions.ListOpenAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        await AllocateAsync(allNodes, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Works through the queue in fair order. Allocations made here count at once for those that follow.</summary>
    private async Task AllocateAsync(IReadOnlyList<ExecutionNode> allNodes, CancellationToken cancellationToken)
    {
        var open = await sessions.ListOpenAsync(cancellationToken).ConfigureAwait(false);
        var tenants = (await organizations.ListAsync(cancellationToken).ConfigureAwait(false)).ToDictionary(o => o.Id);
        if (WarmPool.FindSurplus(tenants, open) is { } surplus)
        {
            surplus.RequestStop(clock.GetUtcNow());
            await SaveStateAsync(surplus, cancellationToken, "Stopped because the warm pool was made smaller.").ConfigureAwait(false);
            return;
        }

        var waiting = open.Where(s => s.State == SessionState.Queued).ToList();
        if (waiting.Count == 0)
        {
            await warmPool.TopUpAsync(tenants.Values, open, cancellationToken).ConfigureAwait(false);
            return;
        }

        var projects = (await organizations.ListProjectsAsync(cancellationToken).ConfigureAwait(false)).ToDictionary(p => p.Id);
        var booked = await reservations.ListAsync(clock.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        while (waiting.Count > 0)
        {
            var session = SessionScheduler.NextInLine(waiting, open);
            waiting.Remove(session);
            if (!await TryAllocateAsync(session, allNodes, open, tenants, projects, booked, cancellationToken).ConfigureAwait(false))
            {
                // Somebody changed a session meanwhile; the next pass starts from the new state.
                return;
            }
        }
    }

    private async Task<bool> TryAllocateAsync(
        BrowserSession session,
        IReadOnlyList<ExecutionNode> allNodes,
        IReadOnlyList<BrowserSession> open,
        Dictionary<Guid, Organization> tenants,
        Dictionary<Guid, Project> projects,
        IReadOnlyList<Reservation> booked,
        CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        if (now >= session.ExpiresAt)
        {
            session.TimeOut(now);
            return await SaveStateAsync(session, cancellationToken).ConfigureAwait(false);
        }

        var placement = LimitFor(session, open, tenants, projects) is { } limit
            ? new Placement(null, limit)
            : SessionScheduler.Place(session, allNodes, open, booked, now);
        if (placement.Node is { } node)
        {
            session.Allocate(node.Id, now);
            session.RecordNode(node.AgentVersion, $"{node.OperatingSystem} {node.Architecture}");
            return await SaveStateAsync(session, cancellationToken).ConfigureAwait(false);
        }

        if ((now - session.StateChangedAt).TotalSeconds >= _options.QueueTimeoutSeconds)
        {
            session.Fail(placement.Reason, now);
            return await SaveStateAsync(session, cancellationToken).ConfigureAwait(false);
        }

        // Real work goes before prepared capacity: give up one idle warm session on a node that could serve it,
        // unless one is already on its way out.
        var replaceable = session.IsWarm
            ? []
            : open.Where(w => w is { IsWarm: true, NodeId: not null }
                && allNodes.FirstOrDefault(n => n.Id == w.NodeId) is { } host
                && SessionScheduler.Place(session, [host], [], booked, now).Node is not null).ToList();
        if (replaceable.TrueForAll(w => w.State is not (SessionState.Stopping or SessionState.CollectingEvidence))
            && replaceable.Find(w => w.State == SessionState.Ready) is { } warm)
        {
            warm.RequestStop(now);
            return await SaveStateAsync(warm, cancellationToken, "Stopped to make room for a waiting session.").ConfigureAwait(false);
        }

        return true;
    }

    private string? LimitFor(
        BrowserSession session, IReadOnlyList<BrowserSession> open, Dictionary<Guid, Organization> tenants, Dictionary<Guid, Project> projects)
    {
        var running = open.Where(SessionScheduler.Runs).ToList();
        return running.Count >= _options.MaxActiveSessions
                ? "The installation's limit on running sessions was reached."
            : _options.Environments.GetValueOrDefault(session.EnvironmentId)?.MaxConcurrentSessions is { } perEnvironment
                && running.Count(s => s.EnvironmentId == session.EnvironmentId) >= perEnvironment
                ? "The limit on running sessions of this environment was reached."
            : tenants.GetValueOrDefault(session.OrganizationId)?.MaxConcurrentSessions is { } perOrganization
                && running.Count(s => s.OrganizationId == session.OrganizationId) >= perOrganization
                ? "The organization's limit on running sessions was reached."
            : session.ProjectId is { } projectId && projects.GetValueOrDefault(projectId)?.MaxConcurrentSessions is { } perProject
                && running.Count(s => s.ProjectId == projectId) >= perProject
                ? "The project's limit on running sessions was reached."
            : null;
    }

    /// <returns><c>false</c> if another request changed the session first.</returns>
    private async Task<bool> AdvanceAsync(BrowserSession session, IReadOnlyList<ExecutionNode> allNodes, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var inState = now - session.StateChangedAt;
        var before = session.State;
        string? detail = null;
        var node = allNodes.FirstOrDefault(n => n.Id == session.NodeId);
        if (session.IsTerminal)
        {
            if (session.NodeId is null || node is not { Status: not NodeStatus.Revoked } && inState > RevokedCleanup)
            {
                session.ConfirmCleanup();
                return await SaveAsync(cancellationToken).ConfigureAwait(false);
            }

            return true;
        }

        var expirable = session.State is not (SessionState.Stopping or SessionState.CollectingEvidence);
        if (expirable && now >= session.ExpiresAt)
        {
            if (session.IsWarm)
            {
                // Nobody needed it: not a timeout of anybody's test.
                session.RequestStop(now);
            }
            else
            {
                if (session.State is SessionState.Ready or SessionState.Running && IsReachable(node))
                {
                    await CollectLiveEvidenceAsync(session, node, cancellationToken).ConfigureAwait(false);
                }

                session.TimeOut(clock.GetUtcNow());
            }
        }
        else if (session.NodeId is not null && node is null or { Status: NodeStatus.Offline or NodeStatus.Revoked })
        {
            if (session.TryRequeue(now))
            {
                detail = "The execution node was lost before the session was ready. Waiting for another one.";
            }
            else
            {
                session.Fail("The execution node stopped responding.", now);
            }
        }
        else if (node?.Status == NodeStatus.Maintenance && expirable)
        {
            if (session.TryRequeue(now))
            {
                detail = "The execution node went into maintenance. Waiting for another one.";
            }
            else if (session.RequestStop(now))
            {
                detail = "Stopped because the execution node went into maintenance.";
            }
        }
        else
        {
            switch (session.State)
            {
                case SessionState.Requested:
                    session.Enqueue(now);
                    break;
                case SessionState.Allocating or SessionState.Starting:
                    if ((now - (session.AllocatedAt ?? session.CreatedAt)).TotalSeconds >= _options.StartupTimeoutSeconds)
                    {
                        var runtime = session.Engine == SessionEngine.Android ? "emulator" : "browser";
                        session.Fail($"The {runtime} did not become ready in time.", now);
                    }

                    break;
                case SessionState.Stopping:
                    if (!session.IsWarm)
                    {
                        await CollectLiveEvidenceAsync(session, node, cancellationToken).ConfigureAwait(false);
                    }

                    session.MarkCollectingEvidence(clock.GetUtcNow());
                    break;
                case SessionState.CollectingEvidence when inState >= EvidenceTimeout:
                    session.Fail("The node did not confirm removal of the session's runtime.", now);
                    break;
            }
        }

        return session.State == before || await SaveStateAsync(session, cancellationToken, detail).ConfigureAwait(false);
    }

    private static bool IsReachable(ExecutionNode? node) =>
        node?.Status is NodeStatus.Online or NodeStatus.Draining or NodeStatus.Maintenance;

    private Task<bool> SaveStateAsync(BrowserSession session, CancellationToken cancellationToken, string? detail = null)
    {
        sessions.RecordState(session, clock.GetUtcNow(), detail);
        return SaveAsync(cancellationToken);
    }

    private async Task<bool> SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await sessions.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (ConcurrencyConflictException)
        {
            // Another request won; the next pass sees the new state.
            sessions.Reset();
            return false;
        }
    }

    /// <summary>Takes what is only available while the browser is still alive.</summary>
    private async Task CollectLiveEvidenceAsync(BrowserSession session, ExecutionNode? node, CancellationToken cancellationToken)
    {
        var metadata = JsonSerializer.SerializeToUtf8Bytes(session.ToDto(node?.Name), JsonSerializerOptions.Web);
        await artifacts.AddAsync(session.Id, ArtifactKind.Metadata, metadata, cancellationToken).ConfigureAwait(false);

        if (session.Engine == SessionEngine.Android
            || SessionMapping.GatewayTargetFor(session, node) is not { } target
            || session.WebDriverSessionId is not { } wd)
        {
            return;
        }

        if (await gateway.CaptureScreenshotAsync(target, wd, cancellationToken).ConfigureAwait(false) is { } png)
        {
            await artifacts.AddAsync(session.Id, ArtifactKind.Screenshot, png, cancellationToken).ConfigureAwait(false);
        }

        if (await gateway.GetBrowserLogAsync(target, wd, cancellationToken).ConfigureAwait(false) is { } log)
        {
            await artifacts.AddAsync(session.Id, ArtifactKind.BrowserLog, log, cancellationToken).ConfigureAwait(false);
        }

        foreach (var file in await gateway.GetDownloadsAsync(target, wd, cancellationToken).ConfigureAwait(false))
        {
            await artifacts.AddAsync(session.Id, ArtifactKind.Download, file.Content, cancellationToken, file.Name).ConfigureAwait(false);
        }

        if (session.CaptureNetwork
            && await gateway.GetPerformanceLogAsync(target, wd, cancellationToken).ConfigureAwait(false) is { } raw
            && NetworkLog.FromPerformanceLog(raw) is { } requests)
        {
            await artifacts.AddAsync(session.Id, ArtifactKind.NetworkLog, requests, cancellationToken).ConfigureAwait(false);
        }
    }
}
