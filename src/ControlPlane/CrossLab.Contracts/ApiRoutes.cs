namespace CrossLab.Contracts;

/// <summary>Relative routes of the control plane API, shared with clients.</summary>
public static class ApiRoutes
{
    public const string Base = "api/v1";
    public const string Nodes = Base + "/nodes";
    public const string RegisterNode = Nodes + "/register";
    public const string SystemInfo = Base + "/system/info";

    public static string NodeHeartbeat(Guid nodeId) => $"{Nodes}/{nodeId}/heartbeat";
}
