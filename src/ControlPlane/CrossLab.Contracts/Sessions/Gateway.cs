namespace CrossLab.Contracts.Sessions;

/// <summary>Routes exposed by the node gateway. Only the control plane calls them.</summary>
public static class GatewayRoutes
{
    public const string SessionKeyHeader = "X-CrossLab-Session-Key";

    public static string WebDriver(Guid sessionId, string path) => $"sessions/{sessionId}/wd/{path}";

    public static string Viewer(Guid sessionId) => $"sessions/{sessionId}/vnc";

    public static string Playwright(Guid sessionId) => $"sessions/{sessionId}/pw";

    public static string Appium(Guid sessionId, string path) => $"sessions/{sessionId}/appium/{path}";

    /// <summary>The live view WebSocket. <paramref name="mode"/> is <c>control</c> or <c>view</c>.</summary>
    public static string AndroidStream(Guid sessionId, string mode, bool pngOnly) =>
        $"sessions/{sessionId}/android/stream?mode={mode}&video={(pngOnly ? "png" : "h264")}";

    public static string Android(Guid sessionId, string action) => $"sessions/{sessionId}/android/{action}";
}
