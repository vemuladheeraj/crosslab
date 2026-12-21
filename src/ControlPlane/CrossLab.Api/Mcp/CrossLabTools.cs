using System.ComponentModel;
using CrossLab.Application.Abstractions;
using CrossLab.Application.Identity;
using CrossLab.Application.Nodes;
using CrossLab.Application.Operations;
using CrossLab.Application.Sessions;
using CrossLab.Contracts.Nodes;
using CrossLab.Contracts.Operations;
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
    TestResultService results,
    TemplateService templates,
    DiagnosticsService diagnostics,
    ReservationService reservations,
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

    [McpServerTool(Name = "diagnose", ReadOnly = true, OpenWorld = false)]
    [Description("Checks nodes, browsers, Android, Appium and resources, and says how to fix what is wrong. Use it when a session stays queued or fails to start.")]
    public Task<object> DiagnoseAsync(
        [Description("Also list what is in order.")] bool includeOk = false, CancellationToken cancellationToken = default) =>
        RunAsync("diagnose", Permissions.NodesView, async ct =>
        {
            var all = await diagnostics.CheckAsync(ct);
            return includeOk ? all : all with { Checks = all.Checks.Where(c => c.Status is DiagnosticStatus.Warning or DiagnosticStatus.Error).ToList() };
        }, cancellationToken);

    [McpServerTool(Name = "list_templates", ReadOnly = true, OpenWorld = false)]
    [Description("Lists the named session templates: browser or Android setups with screen, locale, time zone, resources and evidence settings.")]
    public Task<object> ListTemplatesAsync(CancellationToken cancellationToken) =>
        RunAsync("list_templates", Permissions.SessionsView, async ct => await templates.ListAsync(ct), cancellationToken);

    [McpServerTool(Name = "start_session_from_template", Destructive = false, OpenWorld = false)]
    [Description("Starts the session a template describes. Returns the session and, once only, its address with credentials. Use wait_for_session before connecting.")]
    public Task<object> StartFromTemplateAsync(
        [Description("A name from list_templates, e.g. checkout-de, or a fixed version of it, e.g. checkout-de@3.")] string template,
        [Description("A name for the test, shown on the dashboard.")] string? testName = null,
        [Description("Minutes before CrossLab stops the session, instead of the template's.")] int? timeoutMinutes = null,
        CancellationToken cancellationToken = default) =>
        RunAsync("start_session_from_template", Permissions.SessionsCreate, async ct =>
        {
            Check(!string.IsNullOrWhiteSpace(template), "template is required.");
            return await CreateAsync(new CreateSessionRequest(
                string.Empty, TimeoutMinutes: timeoutMinutes, TestName: testName, Tags: ["mcp"], Template: template.Trim()), ct);
        }, cancellationToken);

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
                a.Id,
                a.Kind,
                a.FileName,
                a.ContentType,
                a.SizeBytes,
                a.CreatedAt,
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
            return await runs.ListAsync(new TestRunQuery(Limit: limit), ct);
        }, cancellationToken);

    [McpServerTool(Name = "get_test_run", ReadOnly = true, OpenWorld = false)]
    [Description("Returns a test run and its sessions.")]
    public Task<object> GetTestRunAsync(
        [Description("The test run id.")] Guid testRunId, CancellationToken cancellationToken) =>
        RunAsync("get_test_run", Permissions.RunsView, async ct => await runs.GetAsync(testRunId, ct) ?? throw NotFound(), cancellationToken);

    [McpServerTool(Name = "get_test_results", ReadOnly = true, OpenWorld = false)]
    [Description("Returns the test results imported into a run (JUnit, NUnit, TRX or Playwright), failures first, with messages, failure category and the session that holds the evidence.")]
    public Task<object> GetTestResultsAsync(
        [Description("The test run id.")] Guid testRunId,
        [Description("Only this outcome: Passed, Failed, Skipped or Other.")] string? outcome = null,
        [Description("Only tests whose name, suite or message contains this.")] string? search = null,
        [Description("At most this many, 1 to 100.")] int limit = 50,
        CancellationToken cancellationToken = default) =>
        RunAsync("get_test_results", Permissions.RunsView, async ct =>
        {
            Check(limit is >= 1 and <= 100, "limit must be between 1 and 100.");
            return await results.ListAsync(testRunId, outcome, null, search, 0, limit, ct) ?? throw NotFound();
        }, cancellationToken);

    [McpServerTool(Name = "compare_test_runs", ReadOnly = true, OpenWorld = false)]
    [Description("Compares the imported results of two runs: new failures, still failing, fixed, added and removed tests.")]
    public Task<object> CompareTestRunsAsync(
        [Description("The earlier run, e.g. of the main branch.")] Guid baseRunId,
        [Description("The later run.")] Guid headRunId,
        CancellationToken cancellationToken) =>
        RunAsync("compare_test_runs", Permissions.RunsView, async ct => Value(await results.CompareAsync(baseRunId, headRunId, ct)), cancellationToken);

    [McpServerTool(Name = "list_reservations", ReadOnly = true, OpenWorld = false)]
    [Description("Lists current, coming and recent reservations of nodes and Android devices.")]
    public Task<object> ListReservationsAsync(CancellationToken cancellationToken) =>
        RunAsync("list_reservations", Permissions.ReservationsView, async ct => await reservations.ListAsync(ct), cancellationToken);

    [McpServerTool(Name = "reserve_android_device", Destructive = false, OpenWorld = false)]
    [Description("Books one Android device for this project from now on, so that other projects cannot take it.")]
    public Task<object> ReserveDeviceAsync(
        [Description("The node id from list_android_devices.")] Guid nodeId,
        [Description("The AVD name from list_android_devices.")] string avdName,
        [Description("For how many minutes, 5 to 480.")] int minutes = 60,
        [Description("Why, shown to other people.")] string? note = null,
        CancellationToken cancellationToken = default) =>
        RunAsync("reserve_android_device", Permissions.ReservationsCreate, async ct =>
        {
            Check(!string.IsNullOrWhiteSpace(avdName), "avdName is required.");
            Check(minutes is >= 5 and <= 480, "minutes must be between 5 and 480.");
            var now = DateTimeOffset.UtcNow;
            return Value(await reservations.CreateAsync(new CreateReservationRequest(nodeId, now, now.AddMinutes(minutes), avdName, Note: note), ct));
        }, cancellationToken);

    [McpServerTool(Name = "cancel_reservation", Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Cancels a reservation that this key's owner made.")]
    public Task<object> CancelReservationAsync(
        [Description("The reservation id.")] Guid reservationId, CancellationToken cancellationToken) =>
        RunAsync("cancel_reservation", Permissions.ReservationsCreate, async ct =>
        {
            Value(await reservations.CancelAsync(reservationId, ct));
            return new { Cancelled = reservationId };
        }, cancellationToken);

    private static object Value<T>(Application.Result<T> result) =>
        result.Error is { } error ? throw new McpException(error.Message) : result.Value!;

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
