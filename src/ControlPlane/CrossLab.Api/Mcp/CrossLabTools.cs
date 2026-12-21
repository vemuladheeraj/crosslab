using System.ComponentModel;
using CrossLab.Application.Abstractions;
using CrossLab.Application.Identity;
using CrossLab.Application.Nodes;
using CrossLab.Application.Operations;
using CrossLab.Application.Sessions;
using CrossLab.Contracts.Nodes;
using CrossLab.Contracts.Sessions;
using CrossLab.Domain.Identity;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace CrossLab.Api.Mcp;

/// <summary>
/// The tools an AI agent may use, over <c>/mcp</c>. Each one goes through the same services, permission checks
/// and tenant filters as the REST API, so an agent can do exactly what its API key can, and nothing that the
/// API does not offer: no shell, host file system or ADB access. Every call is audited and has a time limit.
/// </summary>
[McpServerToolType]
internal sealed partial class CrossLabTools(
    SessionService sessions,
    ArtifactService artifacts,
    NodeAdminService nodes,
    FleetService fleet,
    TestRunService runs,
    AccessContext access,
    AuditTrail audit,
    IUserRepository unitOfWork,
    ISessionRepository sessionStore,
    ILogger<CrossLabTools> logger)
{
    internal static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(150);
    internal const int MaxWaitSeconds = 120;
    internal const int MaxTextArtifactBytes = 256 * 1024;

    private static readonly HashSet<string> TextKinds =
        ["BrowserLog", "ContainerLog", "Logcat", "NetworkLog", "UiHierarchy", "Metadata"];

    [McpServerTool(Name = "list_environments", ReadOnly = true, OpenWorld = false)]
    [Description("Lists the browsers and Android engines CrossLab offers, and whether a node can run each now.")]
    public Task<object> ListEnvironmentsAsync(CancellationToken cancellationToken) =>
        RunAsync("list_environments", Permissions.SessionsView, async ct => await sessions.ListEnvironmentsAsync(ct), cancellationToken);

    [McpServerTool(Name = "list_nodes", ReadOnly = true, OpenWorld = false)]
    [Description("Lists execution nodes with their health, resources, capabilities and active sessions.")]
    public Task<object> ListNodesAsync(CancellationToken cancellationToken) =>
        RunAsync("list_nodes", Permissions.NodesView, async ct => await nodes.ListAsync(ct), cancellationToken);

    [McpServerTool(Name = "list_android_devices", ReadOnly = true, OpenWorld = false)]
    [Description("Lists Android emulator images (AVDs) on the nodes, and whether each is free, in use or reserved.")]
    public Task<object> ListDevicesAsync(CancellationToken cancellationToken) =>
        RunAsync("list_android_devices", Permissions.NodesView, async ct => await fleet.ListDevicesAsync(ct), cancellationToken);

    [McpServerTool(Name = "list_sessions", ReadOnly = true, OpenWorld = false)]
    [Description("Lists recent sessions, newest first.")]
    public Task<object> ListSessionsAsync(
        [Description("Only sessions in this state, e.g. Running, Ready, Queued, Completed.")] string? state = null,
        [Description("Only sessions of this engine: Selenium, Playwright or Android.")] string? engine = null,
        [Description("At most this many, 1 to 100.")] int limit = 25,
        CancellationToken cancellationToken = default) =>
        RunAsync("list_sessions", Permissions.SessionsView, async ct =>
        {
            Check(limit is >= 1 and <= 100, "limit must be between 1 and 100.");
            return await sessions.ListFilteredAsync(new SessionQuery(state, Engine: engine, Limit: limit), ct);
        }, cancellationToken);

    [McpServerTool(Name = "start_browser_session", Destructive = false, OpenWorld = false)]
    [Description("Starts an isolated browser. Returns the session and, once only, the WebDriver or Playwright address with its credentials. Use wait_for_session before connecting.")]
    public Task<object> StartBrowserSessionAsync(
        [Description("An environment id from list_environments, e.g. chrome, firefox, edge, playwright-chromium.")] string environmentId,
        [Description("A name for the test, shown on the dashboard.")] string? testName = null,
        [Description("Minutes before CrossLab stops the session, 1 to 120.")] int? timeoutMinutes = null,
        [Description("Throttle the network: a profile such as slow-3g, fast-3g or offline (Chromium engines).")] string? networkProfile = null,
        [Description("Record the network requests, without bodies or credentials (Chromium engines).")] bool captureNetwork = false,
        CancellationToken cancellationToken = default) =>
        RunAsync("start_browser_session", Permissions.SessionsCreate, async ct =>
        {
            Check(!string.IsNullOrWhiteSpace(environmentId) && !environmentId.StartsWith("android", StringComparison.OrdinalIgnoreCase),
                "environmentId must name a browser environment. Use start_android_session for Android.");
            return await CreateAsync(new CreateSessionRequest(
                environmentId.Trim(), "Automated", timeoutMinutes, TestName: testName, Tags: ["mcp"],
                CaptureNetwork: captureNetwork, NetworkProfile: networkProfile), ct);
        }, cancellationToken);

    [McpServerTool(Name = "start_android_session", Destructive = false, OpenWorld = false)]
    [Description("Boots an Android emulator from an AVD and starts an Appium (UiAutomator2) session on it. Returns the Appium address with its credentials once only. Booting takes minutes: use wait_for_session.")]
    public Task<object> StartAndroidSessionAsync(
        [Description("An AVD name from list_android_devices.")] string avdName,
        [Description("A name for the test, shown on the dashboard.")] string? testName = null,
        [Description("Minutes before CrossLab stops the session, 1 to 120.")] int? timeoutMinutes = null,
        CancellationToken cancellationToken = default) =>
        RunAsync("start_android_session", Permissions.SessionsCreate, async ct =>
        {
            Check(!string.IsNullOrWhiteSpace(avdName), "avdName is required.");
            return await CreateAsync(new CreateSessionRequest(
                "android", "Automated", timeoutMinutes, TestName: testName, Tags: ["mcp"], AvdName: avdName.Trim()), ct);
        }, cancellationToken);

    [McpServerTool(Name = "get_session", ReadOnly = true, OpenWorld = false)]
    [Description("Returns a session's state, node, timings and failure reason, with its recent events.")]
    public Task<object> GetSessionAsync(
        [Description("The session id.")] Guid sessionId, CancellationToken cancellationToken) =>
        RunAsync("get_session", Permissions.SessionsView, async ct => new
        {
            Session = await sessions.GetAsync(sessionId, ct) ?? throw NotFound(),
            Events = (await sessions.ListEventsAsync(sessionId, ct) ?? []).TakeLast(20),
        }, cancellationToken);

    [McpServerTool(Name = "wait_for_session", ReadOnly = true, OpenWorld = false)]
    [Description("Waits until a session is Ready or Running, or has ended, for at most the given seconds. Returns the session.")]
    public Task<object> WaitForSessionAsync(
        [Description("The session id.")] Guid sessionId,
        [Description("Longest wait in seconds, 1 to 120. Call again to keep waiting.")] int timeoutSeconds = 60,
        CancellationToken cancellationToken = default) =>
        RunAsync("wait_for_session", Permissions.SessionsView, async ct =>
        {
            Check(timeoutSeconds is >= 1 and <= MaxWaitSeconds, $"timeoutSeconds must be between 1 and {MaxWaitSeconds}.");
            var deadline = DateTimeOffset.UtcNow.AddSeconds(timeoutSeconds);
            while (true)
            {
                var session = await sessions.GetAsync(sessionId, ct) ?? throw NotFound();
                if (session.State is "Ready" or "Running" || session.EndedAt is not null || DateTimeOffset.UtcNow >= deadline)
                {
                    return session;
                }

                await Task.Delay(TimeSpan.FromSeconds(1), ct);

                // The request's unit of work keeps the first copy it read; forget it to see the coordinator's changes.
                sessionStore.Reset();
            }
        }, cancellationToken);

    [McpServerTool(Name = "stop_session", Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Stops a session. CrossLab then saves its evidence and removes the browser or emulator.")]
    public Task<object> StopSessionAsync(
        [Description("The session id.")] Guid sessionId, CancellationToken cancellationToken) =>
        RunAsync("stop_session", Permissions.SessionsControl, async ct =>
        {
            var stopped = await sessions.StopAsync(sessionId, ct);
            return stopped.Error is { } error ? throw new McpException(error.Message) : stopped.Value!;
        }, cancellationToken);

    [McpServerTool(Name = "list_artifacts", ReadOnly = true, OpenWorld = false)]
    [Description("Lists a session's evidence: screenshots, videos, logs, network logs, traces and downloads, with their REST download paths.")]
    public Task<object> ListArtifactsAsync(
        [Description("The session id.")] Guid sessionId, CancellationToken cancellationToken) =>
        RunAsync("list_artifacts", Permissions.SessionsView, async ct =>
        {
            _ = await sessions.GetAsync(sessionId, ct) ?? throw NotFound();
            return (await artifacts.ListAsync(sessionId, ct)).Select(a => new
            {
                a.Id, a.Kind, a.FileName, a.ContentType, a.SizeBytes, a.CreatedAt,
                DownloadPath = $"/api/v1/sessions/{sessionId}/artifacts/{a.Id}",
                Readable = IsReadable(a),
            });
        }, cancellationToken);

    [McpServerTool(Name = "read_artifact_text", ReadOnly = true, OpenWorld = false)]
    [Description("Returns the text of a log artifact (browser console, container, network, Logcat, UI hierarchy, metadata) up to 256 KB. Binary evidence must be downloaded over the REST API.")]
    public Task<object> ReadArtifactTextAsync(
        [Description("The session id.")] Guid sessionId,
        [Description("The artifact id from list_artifacts.")] Guid artifactId,
        CancellationToken cancellationToken) =>
        RunAsync("read_artifact_text", Permissions.SessionsView, async ct =>
        {
            var found = await artifacts.OpenAsync(sessionId, artifactId, ct) ?? throw NotFound();
            await using var content = found.Content;
            var artifact = found.Artifact;
            Check(TextKinds.Contains(artifact.Kind.ToString()), $"A {artifact.Kind} artifact is not text. Download it from the REST API instead.");
            var buffer = new byte[MaxTextArtifactBytes];
            var read = await content.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, ct);
            return new
            {
                artifact.FileName,
                Truncated = artifact.SizeBytes > read,
                Text = System.Text.Encoding.UTF8.GetString(buffer, 0, read),
            };
        }, cancellationToken);

    [McpServerTool(Name = "list_test_runs", ReadOnly = true, OpenWorld = false)]
    [Description("Lists recent test runs with their pass, fail and session counts.")]
    public Task<object> ListTestRunsAsync(
        [Description("At most this many, 1 to 100.")] int limit = 20, CancellationToken cancellationToken = default) =>
        RunAsync("list_test_runs", Permissions.RunsView, async ct =>
        {
            Check(limit is >= 1 and <= 100, "limit must be between 1 and 100.");
            return await runs.ListAsync(limit, ct);
        }, cancellationToken);

    [McpServerTool(Name = "get_test_run", ReadOnly = true, OpenWorld = false)]
    [Description("Returns a test run and its sessions.")]
    public Task<object> GetTestRunAsync(
        [Description("The test run id.")] Guid testRunId, CancellationToken cancellationToken) =>
        RunAsync("get_test_run", Permissions.RunsView, async ct => await runs.GetAsync(testRunId, ct) ?? throw NotFound(), cancellationToken);

    internal static bool IsReadable(ArtifactDto artifact) =>
        TextKinds.Contains(artifact.Kind) && artifact.SizeBytes <= 64L * 1024 * 1024;

    private async Task<object> CreateAsync(CreateSessionRequest request, CancellationToken ct)
    {
        var result = await sessions.CreateAsync(request, ct);
        if (result.Error is { } error)
        {
            throw new McpException(error.Message);
        }

        if (result.Errors is { } errors)
        {
            throw new McpException(string.Join(" ", errors.SelectMany(e => e.Value)));
        }

        return result.Response!;
    }

    /// <summary>Checks the permission, applies the time limit and writes the audit record.</summary>
    private async Task<object> RunAsync(string tool, string permission, Func<CancellationToken, Task<object>> call, CancellationToken cancellationToken)
    {
        if (!access.Can(permission))
        {
            LogRefused(logger, tool, access.ActorName, permission);
            throw new McpException($"Not allowed: {tool} needs the {permission} permission, which this key or role does not have.");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(CallTimeout);
        LogCalled(logger, tool, access.ActorName, access.OrganizationId);
        try
        {
            var result = await call(timeout.Token);
            audit.Record("mcp.tool", "mcp", tool, null);
            await unitOfWork.SaveChangesAsync(CancellationToken.None);
            return result;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new McpException($"{tool} did not finish within {CallTimeout.TotalSeconds:0} seconds.");
        }
    }

    private static McpException NotFound() => new("Not found, or not visible to this key.");

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new McpException(message);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "MCP tool {Tool} called by {Actor} in organization {OrganizationId}")]
    private static partial void LogCalled(ILogger logger, string tool, string actor, Guid? organizationId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "MCP tool {Tool} refused for {Actor}: needs {Permission}")]
    private static partial void LogRefused(ILogger logger, string tool, string actor, string permission);
}
