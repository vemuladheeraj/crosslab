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

    public const string Auth = Base + "/auth";
    public const string Users = Base + "/users";
    public const string Organizations = Base + "/organizations";

    /// <summary>The selected organization: settings, members and invitations.</summary>
    public const string Organization = Base + "/organization";
    public const string Projects = Base + "/projects";
    public const string ApiKeys = Base + "/api-keys";
    public const string Audit = Base + "/audit";
    public const string Reservations = Base + "/reservations";
    public const string Artifacts = Base + "/artifacts";
    public const string Devices = Base + "/devices";
    public const string Overview = Base + "/overview";
    public const string Templates = Base + "/templates";
    public const string Diagnostics = Base + "/diagnostics";
    public const string SupportBundle = Diagnostics + "/bundle";
    public const string Extensions = Base + "/extensions";

    /// <summary>WebDriver-compatible endpoint for existing Selenium tests.</summary>
    public const string WebDriver = "wd/hub";

    /// <summary>Playwright remote server WebSocket endpoint.</summary>
    public const string Playwright = "pw";

    public static string NodeSessionSync(Guid nodeId) => $"{Nodes}/{nodeId}/sessions/sync";

    public static string NodeSessionArtifacts(Guid nodeId, Guid sessionId) => $"{Nodes}/{nodeId}/sessions/{sessionId}/artifacts";

    public static string NodeSecret(Guid nodeId) => $"{Nodes}/{nodeId}/secret";

    public static string NodeHeartbeat(Guid nodeId) => $"{Nodes}/{nodeId}/heartbeat";
}
