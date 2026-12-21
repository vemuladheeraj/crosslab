using System.Text;
using CrossLab.Application.Abstractions;
using CrossLab.Application.Nodes;
using CrossLab.Contracts.Sessions;
using CrossLab.Domain.Sessions;
using Microsoft.Extensions.Options;

namespace CrossLab.Application.Sessions;

public sealed record SyncResult(HeartbeatOutcome Outcome, NodeSyncResponse? Response);

/// <summary>Applies what a node reports and tells it which containers should exist.</summary>
public sealed class NodeSessionSyncService(
    ISessionRepository sessions,
    INodeRepository nodes,
    ArtifactService artifacts,
    IOptions<SessionOptions> options,
    TimeProvider clock)
{
    private const int MaxReports = 100;

    public async Task<SyncResult> SyncAsync(Guid nodeId, string? secret, NodeSyncRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var node = await nodes.FindByIdAsync(nodeId, cancellationToken).ConfigureAwait(false);
        if (node is null)
        {
            return new SyncResult(HeartbeatOutcome.UnknownNode, null);
        }

        if (!NodeSecrets.Authenticate(node, secret, clock.GetUtcNow()))
        {
            return new SyncResult(HeartbeatOutcome.InvalidSecret, null);
        }

        foreach (var report in (request.Reports ?? []).Take(MaxReports))
        {
            await ApplyAsync(nodeId, report, cancellationToken).ConfigureAwait(false);
        }

        var open = await sessions.ListOpenAsync(cancellationToken).ConfigureAwait(false);
        var assignments = new List<SessionAssignment>();
        foreach (var session in open.Where(s => s.NodeId == nodeId))
        {
            if (session.State == SessionState.Allocating)
            {
                var now = clock.GetUtcNow();
                session.MarkStarting(now);
                var runtime = session.Engine == SessionEngine.Android ? "emulator" : "browser";
                sessions.RecordState(session, now, $"Node '{node.Name}' is starting the {runtime}.");
            }

            var remove = session.IsTerminal || session.State == SessionState.CollectingEvidence;
            assignments.Add(new SessionAssignment(
                session.Id,
                remove ? SessionActions.Remove : SessionActions.Run,
                session.State is SessionState.Ready or SessionState.Running or SessionState.Stopping,
                session.Browser,
                session.Image,
                session.Mode.ToString(),
                session.CpuLimit,
                session.MemoryMb,
                // The node sets the runtime's hard limit once. A warm one must outlive its wait plus its later use.
                session.IsWarm ? session.ExpiresAt.AddMinutes(options.Value.MaxTimeoutMinutes) : session.ExpiresAt,
                !remove && (session.Engine != SessionEngine.Android || node.Capabilities.Contains("android:appium:enabled") || node.GatewayUrl is not null)
                    ? session.RuntimeSecret
                    : null,
                session.Engine.ToString(),
                session.RecordVideo,
                session.AvdName,
                session.CaptureNetwork,
                session.NetworkProfile,
                session.Settings.ToContract()));
        }

        await SaveAsync(cancellationToken).ConfigureAwait(false);
        return new SyncResult(HeartbeatOutcome.Accepted, new NodeSyncResponse(assignments, options.Value.SyncIntervalSeconds));
    }

    public async Task<(HeartbeatOutcome Outcome, ArtifactDto? Artifact)> UploadArtifactAsync(
        Guid nodeId,
        string? secret,
        Guid sessionId,
        ArtifactKind kind,
        Stream content,
        string? fileName,
        CancellationToken cancellationToken)
    {
        var node = await nodes.FindByIdAsync(nodeId, cancellationToken).ConfigureAwait(false);
        if (node is null)
        {
            return (HeartbeatOutcome.UnknownNode, null);
        }

        if (!NodeSecrets.Authenticate(node, secret, clock.GetUtcNow()))
        {
            return (HeartbeatOutcome.InvalidSecret, null);
        }

        var session = await sessions.FindAsync(sessionId, cancellationToken).ConfigureAwait(false);
        if (session is null || session.NodeId != nodeId)
        {
            return (HeartbeatOutcome.UnknownNode, null);
        }

        var artifact = await artifacts.AddAsync(sessionId, kind, content, cancellationToken, fileName).ConfigureAwait(false);
        if (artifact is null)
        {
            return (HeartbeatOutcome.Accepted, null);
        }

        sessions.AddEvent(SessionEvent.Create(sessionId, kind.ToString(), $"Node '{node.Name}' uploaded {artifact.FileName}.", clock.GetUtcNow()));
        await SaveAsync(cancellationToken).ConfigureAwait(false);
        return (HeartbeatOutcome.Accepted, ArtifactService.ToDto(artifact));
    }

    private async Task ApplyAsync(Guid nodeId, SessionReport report, CancellationToken cancellationToken)
    {
        var session = await sessions.FindAsync(report.SessionId, cancellationToken).ConfigureAwait(false);
        if (session is null || session.NodeId != nodeId)
        {
            return;
        }

        var now = clock.GetUtcNow();
        var before = session.State;
        if (report.Android is { EmulatorInstanceId: { } instanceId, AdbSerial: { Length: > 0 and <= BrowserSession.MaxAdbSerialLength } serial })
        {
            session.AttachEmulator(instanceId, serial);
        }

        if (report.Android is { AppiumSessionId: var appiumId, AppiumState: var appiumState }
            && (appiumId is not null || appiumState is not null || report.SystemPort is not null))
        {
            session.AttachAppium(
                AppiumCapabilityValidator.IsSafeAppiumSessionId(appiumId) ? appiumId : null,
                appiumState is { Length: > 0 and <= BrowserSession.MaxAppiumStateLength } ? appiumState : null,
                report.SystemPort is >= 1024 and <= 65535 ? report.SystemPort : null);
        }

        switch (report.Phase)
        {
            case SessionPhases.Starting when !session.IsTerminal:
                sessions.AddEvent(SessionEvent.Create(session.Id, "Provisioning", report.Message ?? "Provisioning.", now));
                break;
            case SessionPhases.Ready when session.State == SessionState.Starting:
                session.MarkReady(report.WebDriverSessionId, now);
                break;
            case SessionPhases.Failed when !session.IsTerminal:
                session.Fail(report.Message ?? "The node reported a runtime error.", now);
                break;
            case SessionPhases.Removed:
                if (!string.IsNullOrEmpty(report.ContainerLog) && session.Cleanup == CleanupState.Pending)
                {
                    await artifacts.AddAsync(
                        session.Id, ArtifactKind.ContainerLog, Encoding.UTF8.GetBytes(report.ContainerLog), cancellationToken)
                        .ConfigureAwait(false);
                }

                if (session.State == SessionState.CollectingEvidence)
                {
                    session.Complete(now);
                }
                else if (!session.IsTerminal)
                {
                    session.Fail("The node removed the session's runtime unexpectedly.", now);
                }

                session.ConfirmCleanup();
                break;
        }

        if (session.State != before)
        {
            sessions.RecordState(session, now);
        }

        await SaveAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await sessions.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (ConcurrencyConflictException)
        {
            // The node repeats its view on the next sync and reconciliation converges.
            sessions.Reset();
        }
    }
}
