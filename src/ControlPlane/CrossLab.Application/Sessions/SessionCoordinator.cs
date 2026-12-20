using System.Text.Json;
using CrossLab.Application.Abstractions;
using CrossLab.Domain.Nodes;
using CrossLab.Domain.Sessions;
using Microsoft.Extensions.Options;

namespace CrossLab.Application.Sessions;

/// <summary>
/// The periodic pass that moves sessions forward: allocation, timeouts, node loss and evidence capture.
/// All state is in the database, so it resumes correctly after an API restart.
/// </summary>
public sealed class SessionCoordinator(
    ISessionRepository sessions,
    INodeRepository nodes,
    INodeGateway gateway,
    ArtifactService artifacts,
    IOptions<SessionOptions> options,
    TimeProvider clock)
{
    private static readonly TimeSpan EvidenceTimeout = TimeSpan.FromMinutes(2);

    private readonly SessionOptions _options = options.Value;

    public async Task TickAsync(CancellationToken cancellationToken)
    {
        var ids = (await sessions.ListOpenAsync(cancellationToken).ConfigureAwait(false))
            .Where(s => !s.IsTerminal)
            .OrderBy(s => s.CreatedAt)
            .Select(s => s.Id)
            .ToList();

        foreach (var id in ids)
        {
            // Re-read for every session: allocations made earlier in this pass must count against capacity.
            var open = await sessions.ListOpenAsync(cancellationToken).ConfigureAwait(false);
            var allNodes = await nodes.ListAsync(cancellationToken).ConfigureAwait(false);
            if (open.FirstOrDefault(s => s.Id == id) is { IsTerminal: false } session)
            {
                await AdvanceAsync(session, allNodes, open, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async Task AdvanceAsync(
        BrowserSession session,
        IReadOnlyList<ExecutionNode> allNodes,
        IReadOnlyList<BrowserSession> open,
        CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var inState = now - session.StateChangedAt;
        var before = session.State;
        var node = allNodes.FirstOrDefault(n => n.Id == session.NodeId);
        var expirable = session.State is not (SessionState.Stopping or SessionState.CollectingEvidence);

        if (expirable && now >= session.ExpiresAt)
        {
            if (session.State is SessionState.Ready or SessionState.Running && node?.Status == NodeStatus.Online)
            {
                await CollectLiveEvidenceAsync(session, node, cancellationToken).ConfigureAwait(false);
            }

            session.TimeOut(clock.GetUtcNow());
        }
        else if (session.NodeId is not null && (node is null || node.Status == NodeStatus.Offline))
        {
            session.Fail("The execution node stopped responding.", now);
        }
        else
        {
            switch (session.State)
            {
                case SessionState.Requested:
                    session.Enqueue(now);
                    break;
                case SessionState.Queued:
                    if (SessionScheduler.SelectNode(session, allNodes, open) is { } selected)
                    {
                        session.Allocate(selected.Id, now);
                    }
                    else if (inState.TotalSeconds >= _options.QueueTimeoutSeconds)
                    {
                        session.Fail("No compatible node had free capacity in time.", now);
                    }

                    break;
                case SessionState.Allocating or SessionState.Starting:
                    if ((now - session.CreatedAt).TotalSeconds >= _options.StartupTimeoutSeconds)
                    {
                        var runtime = session.Engine == SessionEngine.Android ? "emulator" : "browser";
                        session.Fail($"The {runtime} did not become ready in time.", now);
                    }

                    break;
                case SessionState.Stopping:
                    await CollectLiveEvidenceAsync(session, node, cancellationToken).ConfigureAwait(false);
                    session.MarkCollectingEvidence(clock.GetUtcNow());
                    break;
                case SessionState.CollectingEvidence when inState >= EvidenceTimeout:
                    session.Fail("The node did not confirm removal of the session's runtime.", now);
                    break;
            }
        }

        if (session.State == before)
        {
            return;
        }

        sessions.RecordState(session, clock.GetUtcNow());
        try
        {
            await sessions.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (ConcurrencyConflictException)
        {
            // Another request won; the next pass sees the new state.
            sessions.Reset();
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
    }
}
