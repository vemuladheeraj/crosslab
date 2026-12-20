namespace CrossLab.Contracts;

/// <summary>Relative routes of the control plane API, shared with clients.</summary>
public static class ApiRoutes
{
    public const string Base = "api/v1";
    public const string Nodes = Base + "/nodes";
    public const string RegisterNode = Nodes + "/register";
    public const string SystemInfo = Base + "/system/info";
    public const string Environments = Base + "/environments";
    public const string Sessions = Base + "/sessions";
    public const string Runs = Base + "/runs";

    /// <summary>WebDriver-compatible endpoint for existing Selenium tests.</summary>
    public const string WebDriver = "wd/hub";

    /// <summary>Playwright remote server WebSocket endpoint.</summary>
    public const string Playwright = "pw";

    public static string NodeSessionSync(Guid nodeId) => $"{Nodes}/{nodeId}/sessions/sync";

    public static string NodeSessionArtifacts(Guid nodeId, Guid sessionId) => $"{Nodes}/{nodeId}/sessions/{sessionId}/artifacts";

    public static string NodeHeartbeat(Guid nodeId) => $"{Nodes}/{nodeId}/heartbeat";
}
