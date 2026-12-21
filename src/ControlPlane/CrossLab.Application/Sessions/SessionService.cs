using CrossLab.Application.Abstractions;
using CrossLab.Application.Identity;
using CrossLab.Application.Nodes;
using CrossLab.Contracts;
using CrossLab.Contracts.Sessions;
using CrossLab.Domain.Sessions;
using Microsoft.Extensions.Options;

namespace CrossLab.Application.Sessions;

/// <param name="Errors">Field errors. <paramref name="Error"/> holds any other failure.</param>
public sealed record CreateSessionResult(CreateSessionResponse? Response, Dictionary<string, string[]>? Errors, Error? Error = null);

/// <summary>Use cases behind the public session API.</summary>
public sealed class SessionService(
    ISessionRepository sessions,
    INodeRepository nodes,
    INodeGateway gateway,
    ArtifactService artifacts,
    ProjectService projects,
    TemplateService templates,
    AuditTrail audit,
    AccessContext access,
    IOptions<SessionOptions> options,
    TimeProvider clock)
{
    private const string SharedNodeName = "shared node";

    private static readonly Error NotFound = Error.NotFound("The session");
    private static readonly Error NotYours = Error.Forbidden("You may only control your own sessions.");

    private readonly SessionOptions _options = options.Value;

    public async Task<IReadOnlyList<EnvironmentDto>> ListEnvironmentsAsync(CancellationToken cancellationToken)
    {
        var all = await UsableNodesAsync(cancellationToken).ConfigureAwait(false);
        return _options.Environments
            .OrderBy(e => e.Key, StringComparer.Ordinal)
            .Select(e =>
            {
                var env = e.Value;
                var engine = ParseEngine(env.Engine);
                var compatible = all.Count(n => SessionScheduler.IsCompatible(n, env.Browser, engine, env.Cpu, env.MemoryMb));
                var isSelenium = engine == SessionEngine.Selenium;
                return new EnvironmentDto(
                    e.Key, env.DisplayName, env.Browser, env.Version, env.Image,
                    isSelenium ? [nameof(SessionMode.Manual), nameof(SessionMode.Automated)] : [nameof(SessionMode.Automated)],
                    Vnc: isSelenium, WebDriver: isSelenium, env.Cpu, env.MemoryMb,
                    [SessionScheduler.CapabilityFor(env.Browser, engine)],
                    compatible > 0, compatible, engine.ToString());
            })
            .ToList();
    }

    public async Task<CreateSessionResult> CreateAsync(CreateSessionRequest? request, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        if (request is null)
        {
            errors["body"] = ["Request body is required."];
            return new CreateSessionResult(null, errors);
        }

        string? template = null;
        if (!string.IsNullOrWhiteSpace(request.Template))
        {
            if (await templates.ResolveAsync(request.Template, cancellationToken).ConfigureAwait(false) is not { } found)
            {
                errors[nameof(request.Template)] = [$"There is no template or version named '{request.Template}'."];
                return new CreateSessionResult(null, errors);
            }

            template = $"{found.Name}@{found.Version}";
            request = SessionRequestRules.Apply(found.Definition, request);
        }

        SessionRequestRules.Check(request, _options, errors);
        var isAndroid = SessionRequestRules.IsAndroid(request.EnvironmentId);
        var env = isAndroid ? null : _options.Environments.GetValueOrDefault(request.EnvironmentId ?? string.Empty);
        if (isAndroid && errors.Count == 0)
        {
            await CheckDeviceAsync(request, errors, cancellationToken).ConfigureAwait(false);
        }

        _ = Enum.TryParse<SessionMode>(request.Mode, ignoreCase: true, out var mode);
        var timeout = request.TimeoutMinutes ?? _options.DefaultTimeoutMinutes;
        var settings = request.Settings.ToDomain();

        TestRun? run = null;
        if (request.TestRunId is { } runId)
        {
            run = await sessions.FindTestRunAsync(runId, cancellationToken).ConfigureAwait(false);
            if (run is null)
            {
                errors[nameof(request.TestRunId)] = ["Unknown test run."];
            }
            else if (request.ProjectId is { } asked && asked != run.ProjectId)
            {
                errors[nameof(request.ProjectId)] = ["The test run belongs to another project."];
            }
        }

        var project = await projects.ResolveAsync(request.ProjectId ?? run?.ProjectId, cancellationToken).ConfigureAwait(false);
        if (project.Error is { } projectError)
        {
            errors[nameof(request.ProjectId)] = [projectError.Message];
        }

        var profile = NetworkProfiles.Find(request.NetworkProfile);
        if (errors.Count > 0 || (env is null && !isAndroid))
        {
            return new CreateSessionResult(null, errors);
        }

        var organizationId = access.RequiredOrganizationId;
        if (await sessions.CountQueuedAsync(organizationId, cancellationToken).ConfigureAwait(false) >= _options.MaxQueuedSessions)
        {
            return new CreateSessionResult(
                null, null, new Error(ErrorKind.LimitReached, "Too many sessions of your organization are already waiting. Try again later."));
        }

        var engine = env is null ? SessionEngine.Android : ParseEngine(env.Engine);
        var now = clock.GetUtcNow();
        var token = NodeSecrets.Generate();
        if (env is not null && mode == SessionMode.Automated && !request.RecordVideo && settings is null
            && await ClaimWarmAsync(request, env, project.Value!, profile, template, timeout, token, now, cancellationToken).ConfigureAwait(false) is { } warm)
        {
            return new CreateSessionResult(await DescribeNewAsync(warm, token, cancellationToken).ConfigureAwait(false), null);
        }

        var session = (env is null
            ? BrowserSession.CreateAndroid(
                request.AvdName!, request.Cpu ?? _options.AndroidCpu, request.MemoryMb ?? _options.AndroidMemoryMb, timeout,
                NodeSecrets.Hash(token), NodeSecrets.Generate(), now,
                request.TestRunId, request.TestName, request.Tags)
            : BrowserSession.Create(
                request.EnvironmentId!.ToLowerInvariant(), env.Browser, env.Version, env.Image, mode,
                request.Cpu ?? env.Cpu, request.MemoryMb ?? env.MemoryMb, timeout,
                NodeSecrets.Hash(token), NodeSecrets.Generate(), now,
                engine,
                recordVideo: request.RecordVideo && engine == SessionEngine.Selenium,
                testRunId: request.TestRunId,
                testName: request.TestName,
                tags: request.Tags))
            .OwnedBy(organizationId, project.Value!.Id, access.UserId, access.ApiKeyId)
            .WithDiagnostics(request.CaptureNetwork, profile?.Name)
            .WithSettings(settings, template);
        sessions.Add(session);
        sessions.RecordState(session, now, "Session requested.");
        session.Enqueue(now);
        // Events are listed by time: keep "queued" after "requested".
        sessions.RecordState(session, now.AddMicroseconds(1));
        audit.Record("session.create", "session", session.Id, session.EnvironmentId);
        await sessions.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return new CreateSessionResult(await DescribeNewAsync(session, token, cancellationToken).ConfigureAwait(false), null);
    }

    /// <summary>Hands over a browser that was started in advance, if one matches the request exactly.</summary>
    private async Task<BrowserSession?> ClaimWarmAsync(
        CreateSessionRequest request, BrowserEnvironment env, Domain.Identity.Project project, NetworkProfile? profile, string? template,
        int timeout, string token, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if ((request.Cpu ?? env.Cpu) != env.Cpu || (request.MemoryMb ?? env.MemoryMb) != env.MemoryMb
            || project.MaxConcurrentSessions is not null
            || await sessions.FindReadyWarmAsync(
                access.RequiredOrganizationId, request.EnvironmentId.ToLowerInvariant(), cancellationToken).ConfigureAwait(false) is not { } warm
            || await nodes.FindHostAsync(warm.NodeId!.Value, cancellationToken).ConfigureAwait(false) is not { } host
            || !SessionScheduler.IsHealthy(host)
            || warm.Image != env.Image)
        {
            return null;
        }

        warm.Claim(
            project.Id, access.UserId, access.ApiKeyId, NodeSecrets.Hash(token), timeout,
            request.TestRunId, request.TestName, request.Tags, now);
        warm.WithDiagnostics(request.CaptureNetwork, profile?.Name).WithSettings(null, template);
        sessions.RecordState(warm, now, "Claimed a browser from the warm pool.");
        audit.Record("session.create", "session", warm.Id, $"{warm.EnvironmentId}, warm");
        try
        {
            await sessions.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return warm;
        }
        catch (ConcurrencyConflictException)
        {
            // Somebody else claimed it, or it was stopped. Start a new one.
            sessions.Reset();
            return null;
        }
    }

    private async Task<CreateSessionResponse> DescribeNewAsync(BrowserSession session, string token, CancellationToken cancellationToken)
    {
        var webDriverUrl = string.Empty;
        string? playwrightUrl = null;
        if (session.Engine == SessionEngine.Playwright)
        {
            var url = new UriBuilder(new Uri(_options.PublicUrl, $"{ApiRoutes.Playwright}/{session.Id:N}"));
            url.Scheme = url.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase) ? "wss" : "ws";
            playwrightUrl = url.Uri.AbsoluteUri;
        }
        else if (session.Engine != SessionEngine.Android
            || (await UsableNodesAsync(cancellationToken).ConfigureAwait(false))
                .Any(n => SessionScheduler.IsAndroidCompatible(n, session.AvdName!, session.CpuLimit, session.MemoryMb)
                    && SessionScheduler.OffersAppium(n)))
        {
            // Credentials go in the user-info part so that standard Selenium clients send them as Basic auth.
            webDriverUrl = new UriBuilder(new Uri(_options.PublicUrl, ApiRoutes.WebDriver))
            {
                UserName = session.Id.ToString("N"),
                Password = token,
            }.Uri.AbsoluteUri;
        }

        var dto = await ToDtoAsync(session, cancellationToken).ConfigureAwait(false);
        return new CreateSessionResponse(dto, token, webDriverUrl, playwrightUrl);
    }

    private async Task CheckDeviceAsync(
        CreateSessionRequest request, Dictionary<string, string[]> errors, CancellationToken cancellationToken)
    {
        var cpu = request.Cpu ?? _options.AndroidCpu;
        var memory = request.MemoryMb ?? _options.AndroidMemoryMb;
        var all = await UsableNodesAsync(cancellationToken).ConfigureAwait(false);
        if (!all.Any(n => SessionScheduler.IsAndroidCompatible(n, request.AvdName!, cpu, memory)))
        {
            errors[nameof(request.AvdName)] = ["No online Android-ready node offers this AVD with the requested resources."];
        }
    }

    public async Task<IReadOnlyList<SessionDto>> ListFilteredAsync(SessionQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        SessionState? state = Enum.TryParse<SessionState>(query.State, ignoreCase: true, out var s) && Enum.IsDefined(s) ? s : null;
        SessionEngine? engine = Enum.TryParse<SessionEngine>(query.Engine, ignoreCase: true, out var e) && Enum.IsDefined(e) ? e : null;
        var limit = Math.Clamp(query.Limit <= 0 ? 200 : query.Limit, 1, 500);
        var list = await sessions.ListFilteredAsync(state, query.Browser, engine, query.TestRunId, query.ProjectId, limit, cancellationToken, query.Before?.ToUniversalTime()).ConfigureAwait(false);
        var names = (await nodes.ListAsync(cancellationToken).ConfigureAwait(false)).ToDictionary(n => n.Id, n => n.Name);
        return list.Select(item => item.ToDto(item.NodeId is { } id ? names.GetValueOrDefault(id, SharedNodeName) : null) with { CanControl = access.CanControl(item) })
            .ToList();
    }

    /// <summary>The engine of a browser environment. Android is not configured as one.</summary>
    public static SessionEngine ParseEngine(string? engine) =>
        Enum.TryParse<SessionEngine>(engine, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed)
            && parsed != SessionEngine.Android
            ? parsed
            : SessionEngine.Selenium;

    public async Task<SessionDto?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var session = await sessions.FindAsync(id, cancellationToken).ConfigureAwait(false);
        return session is null ? null : await ToDtoAsync(session, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<SessionEventDto>?> ListEventsAsync(Guid id, CancellationToken cancellationToken)
    {
        if (await sessions.FindAsync(id, cancellationToken).ConfigureAwait(false) is null)
        {
            return null;
        }

        var events = await sessions.ListEventsAsync(id, cancellationToken).ConfigureAwait(false);
        return events.Select(e => new SessionEventDto(e.At, e.Type, e.Message)).ToList();
    }

    /// <summary>Idempotent: stopping a finished or already stopping session returns it unchanged.</summary>
    public async Task<Result<SessionDto>> StopAsync(Guid id, CancellationToken cancellationToken)
    {
        var allowed = await FindControllableAsync(id, cancellationToken).ConfigureAwait(false);
        if (allowed.Error is not null)
        {
            return allowed.Error;
        }

        var session = await UpdateAsync(
            id,
            (s, now) =>
            {
                if (s.RequestStop(now))
                {
                    sessions.RecordState(s, now, "Stop requested.");
                    audit.RecordFor(s.OrganizationId, "session.stop", "session", s.Id);
                }
            },
            cancellationToken).ConfigureAwait(false);
        return session is null ? NotFound : await ToDtoAsync(session, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The session, if the actor may operate it and not only look at it.</summary>
    public async Task<Result<BrowserSession>> FindControllableAsync(Guid id, CancellationToken cancellationToken) =>
        await sessions.FindAsync(id, cancellationToken).ConfigureAwait(false) is not { } session ? NotFound
            : access.CanControl(session) ? session
            : NotYours;

    /// <summary>Records that a test client created its WebDriver session.</summary>
    public Task AttachWebDriverSessionAsync(Guid id, string webDriverSessionId, CancellationToken cancellationToken) =>
        UpdateAsync(
            id,
            (s, now) =>
            {
                if (s.State == SessionState.Ready)
                {
                    s.MarkRunning(now);
                    sessions.RecordState(s, now, "Test client connected.");
                }

                if (!s.IsTerminal)
                {
                    s.AttachWebDriverSession(webDriverSessionId);
                }
            },
            cancellationToken);

    public async Task<BrowserSession?> FindForClientAsync(Guid id, string token, CancellationToken cancellationToken)
    {
        var session = await sessions.FindAsync(id, cancellationToken).ConfigureAwait(false);
        return session is not null && NodeSecrets.Verify(token, session.AccessTokenHash) ? session : null;
    }

    /// <returns>The gateway of a session that currently has a ready browser, else null.</returns>
    public async Task<GatewayTarget?> FindLiveTargetAsync(Guid id, CancellationToken cancellationToken)
    {
        var session = await sessions.FindAsync(id, cancellationToken).ConfigureAwait(false);
        if (session is not { State: SessionState.Ready or SessionState.Running, NodeId: { } nodeId })
        {
            return null;
        }

        var node = await nodes.FindHostAsync(nodeId, cancellationToken).ConfigureAwait(false);
        return SessionMapping.GatewayTargetFor(session, node);
    }

    /// <summary>Marks a manual session as in use once somebody watches it.</summary>
    public Task MarkViewedAsync(Guid id, CancellationToken cancellationToken) =>
        UpdateAsync(
            id,
            (s, now) =>
            {
                if (s is { State: SessionState.Ready, Mode: SessionMode.Manual })
                {
                    s.MarkRunning(now);
                    sessions.RecordState(s, now, "Viewer connected.");
                }
            },
            cancellationToken);

    /// <summary>Marks an Android session as running once an Appium client completes the session handshake.</summary>
    public Task MarkAndroidClientConnectedAsync(Guid id, CancellationToken cancellationToken) =>
        UpdateAsync(
            id,
            (s, now) =>
            {
                if (s is { State: SessionState.Ready, Engine: SessionEngine.Android })
                {
                    s.MarkRunning(now);
                    sessions.RecordState(s, now, "Appium client connected.");
                }
            },
            cancellationToken);

    /// <summary>Marks a Playwright session as running once a client connects over WebSocket.</summary>
    public Task MarkPlaywrightConnectedAsync(Guid id, CancellationToken cancellationToken) =>
        UpdateAsync(
            id,
            (s, now) =>
            {
                if (s is { State: SessionState.Ready, Engine: SessionEngine.Playwright })
                {
                    s.MarkRunning(now);
                    sessions.RecordState(s, now, "Playwright client connected.");
                }
            },
            cancellationToken);

    /// <summary>Simulates a connection for a running Chrome or Edge session, or restores the real one.</summary>
    public async Task<Result<SessionDto>> SetNetworkProfileAsync(Guid id, NetworkProfile? profile, CancellationToken cancellationToken)
    {
        var allowed = await FindControllableAsync(id, cancellationToken).ConfigureAwait(false);
        if (allowed.Value is not { } session)
        {
            return allowed.Error!;
        }

        if (await FindLiveTargetAsync(id, cancellationToken).ConfigureAwait(false) is not { } target
            || session.WebDriverSessionId is not { } driver
            || !await gateway.SetNetworkProfileAsync(target, driver, profile, cancellationToken).ConfigureAwait(false))
        {
            return Error.Conflict("The connection can be changed only while a Chrome or Edge driver session is running.");
        }

        return await RecordNetworkProfileAsync(id, profile, cancellationToken).ConfigureAwait(false);
    }

    public async Task<Result<SessionDto>> RecordNetworkProfileAsync(Guid id, NetworkProfile? profile, CancellationToken cancellationToken)
    {
        var session = await UpdateAsync(
            id,
            (s, now) =>
            {
                s.WithDiagnostics(s.CaptureNetwork, profile?.Name);
                sessions.AddEvent(SessionEvent.Create(
                    s.Id, "Network", profile is null ? "Connection restored." : $"Connection set to {profile.Name}.", now));
            },
            cancellationToken).ConfigureAwait(false);
        return session is null ? NotFound : await ToDtoAsync(session, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Adds an entry to the session's timeline, such as a change made to its device.</summary>
    public async Task RecordEventAsync(Guid sessionId, string type, string message, CancellationToken cancellationToken)
    {
        sessions.AddEvent(SessionEvent.Create(sessionId, type, message, clock.GetUtcNow()));
        await sessions.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<ArtifactDto?> UploadArtifactAsync(
        Guid sessionId, ArtifactKind kind, byte[] content, string? fileName, CancellationToken cancellationToken)
    {
        using var stream = new MemoryStream(content, writable: false);
        return await UploadArtifactAsync(sessionId, kind, stream, fileName, cancellationToken).ConfigureAwait(false);
    }

    /// <returns>Null if there is no such session, or the content is empty or too large.</returns>
    public async Task<ArtifactDto?> UploadArtifactAsync(
        Guid sessionId, ArtifactKind kind, Stream content, string? fileName, CancellationToken cancellationToken)
    {
        if (await sessions.FindAsync(sessionId, cancellationToken).ConfigureAwait(false) is null)
        {
            return null;
        }

        if (await artifacts.AddAsync(sessionId, kind, content, cancellationToken, fileName).ConfigureAwait(false) is not { } artifact)
        {
            return null;
        }

        sessions.AddEvent(SessionEvent.Create(sessionId, kind.ToString(), $"Uploaded {artifact.FileName}.", clock.GetUtcNow()));
        await sessions.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return ArtifactService.ToDto(artifact);
    }

    public async Task<ArtifactDto?> CaptureScreenshotAsync(Guid id, CancellationToken cancellationToken)
    {
        var target = await FindLiveTargetAsync(id, cancellationToken).ConfigureAwait(false);
        var session = await sessions.FindAsync(id, cancellationToken).ConfigureAwait(false);
        if (target is null || session?.WebDriverSessionId is not { } wd)
        {
            return null;
        }

        var png = await gateway.CaptureScreenshotAsync(target, wd, cancellationToken).ConfigureAwait(false);
        if (png is null
            || await artifacts.AddAsync(id, ArtifactKind.Screenshot, png, cancellationToken).ConfigureAwait(false) is not { } artifact)
        {
            return null;
        }

        sessions.AddEvent(SessionEvent.Create(id, "Screenshot", "Screenshot captured.", clock.GetUtcNow()));
        await sessions.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return ArtifactService.ToDto(artifact);
    }

    private async Task<SessionDto> ToDtoAsync(BrowserSession session, CancellationToken cancellationToken)
    {
        var node = session.NodeId is { } id
            ? await nodes.FindByIdAsync(id, cancellationToken).ConfigureAwait(false)
            : null;
        return session.ToDto(node?.Name ?? (session.NodeId is null ? null : SharedNodeName)) with { CanControl = access.CanControl(session) };
    }

    private Task<IReadOnlyList<Domain.Nodes.ExecutionNode>> UsableNodesAsync(CancellationToken cancellationToken) =>
        nodes.ListUsableAsync(access.RequiredOrganizationId, cancellationToken);

    private async Task<BrowserSession?> UpdateAsync(Guid id, Action<BrowserSession, DateTimeOffset> change, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            var session = await sessions.FindAsync(id, cancellationToken).ConfigureAwait(false);
            if (session is null)
            {
                return null;
            }

            change(session, clock.GetUtcNow());
            try
            {
                await sessions.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                return session;
            }
            catch (ConcurrencyConflictException) when (attempt < 4)
            {
                sessions.Reset();
            }
        }
    }
}
