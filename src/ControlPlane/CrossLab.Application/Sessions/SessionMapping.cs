using CrossLab.Application.Abstractions;
using CrossLab.Contracts.Sessions;
using CrossLab.Domain.Nodes;
using CrossLab.Domain.Sessions;

namespace CrossLab.Application.Sessions;

internal static class SessionMapping
{
    public static SessionDto ToDto(this BrowserSession s, string? nodeName) => new(
        s.Id,
        s.EnvironmentId,
        s.Browser,
        s.BrowserVersion,
        s.Mode.ToString(),
        s.State.ToString(),
        s.NodeId,
        nodeName,
        s.CpuLimit,
        s.MemoryMb,
        s.CreatedAt,
        s.ExpiresAt,
        s.ReadyAt,
        s.EndedAt,
        s.Cleanup.ToString(),
        s.FailureReason,
        s.Engine.ToString(),
        s.RecordVideo,
        s.TestRunId,
        s.TestName,
        s.Tags,
        s.AvdName is { } avd ? new AndroidSessionInfo(avd, s.EmulatorInstanceId, s.AdbSerial, s.AppiumSessionId, s.AppiumState) : null,
        s.ProjectId,
        s.OwnerUserId,
        s.IsWarm,
        s.CaptureNetwork,
        s.NetworkProfile,
        Configuration: new SessionConfigurationDto(
            s.Image.Length > 0 ? s.Image : null, s.TimeoutMinutes, s.Template, s.Settings.ToContract(), s.AgentVersion, s.NodeSystem));

    public static SessionSettings? ToContract(this RuntimeSettings? s) =>
        s is null ? null : new SessionSettings(s.ScreenWidth, s.ScreenHeight, s.Locale, s.TimeZone, s.Variables);

    public static RuntimeSettings? ToDomain(this SessionSettings? s) =>
        s is null || s.IsEmpty() ? null : new RuntimeSettings(
            s.ScreenWidth, s.ScreenHeight, s.Locale, s.TimeZone, s.Variables is { Count: > 0 } ? s.Variables : null);

    public static void RecordState(this ISessionRepository sessions, BrowserSession session, DateTimeOffset now, string? detail = null) =>
        sessions.AddEvent(SessionEvent.Create(
            session.Id,
            session.State.ToString(),
            detail ?? session.FailureReason ?? $"Session is {session.State}.",
            now));

    public static GatewayTarget? GatewayTargetFor(BrowserSession session, ExecutionNode? node) =>
        node?.GatewayUrl is { } url && session.RuntimeSecret is { } secret
            ? new GatewayTarget(new Uri(url), session.Id, secret, node.GatewayPins)
            : null;
}
