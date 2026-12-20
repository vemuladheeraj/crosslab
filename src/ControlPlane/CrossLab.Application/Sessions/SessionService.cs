using CrossLab.Application.Abstractions;
using CrossLab.Application.Nodes;
using CrossLab.Contracts;
using CrossLab.Contracts.Sessions;
using CrossLab.Domain.Sessions;
using Microsoft.Extensions.Options;

namespace CrossLab.Application.Sessions;

public sealed record CreateSessionResult(CreateSessionResponse? Response, Dictionary<string, string[]>? Errors, bool LimitReached = false);

/// <summary>Use cases behind the public session API.</summary>
public sealed class SessionService(
    ISessionRepository sessions,
    INodeRepository nodes,
    INodeGateway gateway,
    ArtifactService artifacts,
    IOptions<SessionOptions> options,
    TimeProvider clock)
{
    private const double MinCpu = 0.5;
    private const double MaxCpu = 8;
    private const int MinMemoryMb = 1024;
    private const int MaxMemoryMb = 16 * 1024;

    private readonly SessionOptions _options = options.Value;

    public async Task<IReadOnlyList<EnvironmentDto>> ListEnvironmentsAsync(CancellationToken cancellationToken)
    {
        var all = await nodes.ListAsync(cancellationToken).ConfigureAwait(false);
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

        var isAndroid = string.Equals(request.EnvironmentId, BrowserSession.AndroidEnvironmentId, StringComparison.OrdinalIgnoreCase);
        BrowserEnvironment? env = null;
        if (isAndroid)
        {
            await ValidateAndroidAsync(request, errors, cancellationToken).ConfigureAwait(false);
        }
        else if (!_options.Environments.TryGetValue(request.EnvironmentId ?? string.Empty, out env))
        {
            errors[nameof(request.EnvironmentId)] = ["Unknown environment."];
        }

        if (!Enum.TryParse<SessionMode>(request.Mode, ignoreCase: true, out var mode) || !Enum.IsDefined(mode))
        {
            errors[nameof(request.Mode)] = ["Mode must be Manual or Automated."];
        }

        var timeout = request.TimeoutMinutes ?? _options.DefaultTimeoutMinutes;
        if (timeout < 1 || timeout > _options.MaxTimeoutMinutes)
        {
            errors[nameof(request.TimeoutMinutes)] = [$"Timeout must be between 1 and {_options.MaxTimeoutMinutes} minutes."];
        }

        if (request.Cpu is { } cpu && !(cpu >= MinCpu && cpu <= MaxCpu))
        {
            errors[nameof(request.Cpu)] = [$"CPU must be between {MinCpu} and {MaxCpu}."];
        }

        if (request.MemoryMb is < MinMemoryMb or > MaxMemoryMb)
        {
            errors[nameof(request.MemoryMb)] = [$"Memory must be between {MinMemoryMb} and {MaxMemoryMb} MB."];
        }

        if (env is not null && ParseEngine(env.Engine) == SessionEngine.Playwright && mode == SessionMode.Manual)
        {
            errors[nameof(request.Mode)] = ["Playwright environments support Automated mode only."];
        }

        if (request.TestRunId is { } runId && await sessions.FindTestRunAsync(runId, cancellationToken).ConfigureAwait(false) is null)
        {
            errors[nameof(request.TestRunId)] = ["Unknown test run."];
        }

        if (errors.Count > 0 || (env is null && !isAndroid))
        {
            return new CreateSessionResult(null, errors);
        }

        var open = await sessions.ListOpenAsync(cancellationToken).ConfigureAwait(false);
        if (open.Count(s => !s.IsTerminal) >= _options.MaxActiveSessions)
        {
            return new CreateSessionResult(null, null, LimitReached: true);
        }

        var engine = env is null ? SessionEngine.Android : ParseEngine(env.Engine);
        var now = clock.GetUtcNow();
        var token = NodeSecrets.Generate();
        var session = env is null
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
                tags: request.Tags);
        sessions.Add(session);
        sessions.RecordState(session, now, "Session requested.");
        session.Enqueue(now);
        // Events are listed by time: keep "queued" after "requested".
        sessions.RecordState(session, now.AddMicroseconds(1));
        await sessions.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        string webDriverUrl;
        string? playwrightUrl = null;
        if (engine == SessionEngine.Android)
        {
            var hasAppium = (await nodes.ListAsync(cancellationToken).ConfigureAwait(false))
                .Any(n => SessionScheduler.IsAndroidCompatible(n, request.AvdName!, session.CpuLimit, session.MemoryMb)
                    && n.Capabilities.Contains("android:appium:server:running"));
            if (hasAppium)
            {
                var url = new UriBuilder(new Uri(_options.PublicUrl, ApiRoutes.WebDriver))
                {
                    UserName = session.Id.ToString("N"),
                    Password = token,
                };
                webDriverUrl = url.Uri.AbsoluteUri;
            }
            else
            {
                webDriverUrl = string.Empty;
            }
        }
        else if (engine == SessionEngine.Playwright)
        {
            webDriverUrl = string.Empty;
            var pwUri = new UriBuilder(new Uri(_options.PublicUrl, $"{ApiRoutes.Playwright}/{session.Id:N}"));
            pwUri.Scheme = pwUri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase) ? "wss" : "ws";
            playwrightUrl = pwUri.Uri.AbsoluteUri;
        }
        else
        {
            // Credentials go in the user-info part so that standard Selenium clients send them as Basic auth.
            var url = new UriBuilder(new Uri(_options.PublicUrl, ApiRoutes.WebDriver))
            {
                UserName = session.Id.ToString("N"),
                Password = token,
            };
            webDriverUrl = url.Uri.AbsoluteUri;
        }

        return new CreateSessionResult(new CreateSessionResponse(session.ToDto(null), token, webDriverUrl, playwrightUrl), null);
    }

    private async Task ValidateAndroidAsync(
        CreateSessionRequest request, Dictionary<string, string[]> errors, CancellationToken cancellationToken)
    {
        if (!string.Equals(request.Mode, nameof(SessionMode.Automated), StringComparison.OrdinalIgnoreCase))
        {
            errors[nameof(request.Mode)] = ["Android sessions support Automated mode only."];
        }

        if (request.AvdName is not { } name || !IsValidAvdName(name))
        {
            errors[nameof(request.AvdName)] = ["Give the name of an AVD: letters, digits, '.', '_' or '-', at most 63 characters."];
            return;
        }

        var cpu = request.Cpu ?? _options.AndroidCpu;
        if (cpu != Math.Floor(cpu))
        {
            errors[nameof(request.Cpu)] = ["An emulator needs a whole number of CPU cores."];
            return;
        }

        var memory = request.MemoryMb ?? _options.AndroidMemoryMb;
        var all = await nodes.ListAsync(cancellationToken).ConfigureAwait(false);
        if (!all.Any(n => SessionScheduler.IsAndroidCompatible(n, name, cpu, memory)))
        {
            errors[nameof(request.AvdName)] = ["No online Android-ready node offers this AVD with the requested resources."];
        }
    }

    private static bool IsValidAvdName(string name) =>
        name.Length is > 0 and <= BrowserSession.MaxAvdNameLength
        && char.IsAsciiLetterOrDigit(name[0])
        && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-');

    public async Task<IReadOnlyList<SessionDto>> ListAsync(CancellationToken cancellationToken)
    {
        var list = await sessions.ListAsync(200, cancellationToken).ConfigureAwait(false);
        var names = (await nodes.ListAsync(cancellationToken).ConfigureAwait(false)).ToDictionary(n => n.Id, n => n.Name);
        return list.Select(s => s.ToDto(s.NodeId is { } id ? names.GetValueOrDefault(id) : null)).ToList();
    }

    public async Task<IReadOnlyList<SessionDto>> ListFilteredAsync(SessionQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        SessionState? state = Enum.TryParse<SessionState>(query.State, ignoreCase: true, out var s) && Enum.IsDefined(s) ? s : null;
        SessionEngine? engine = Enum.TryParse<SessionEngine>(query.Engine, ignoreCase: true, out var e) && Enum.IsDefined(e) ? e : null;
        var limit = Math.Clamp(query.Limit <= 0 ? 200 : query.Limit, 1, 500);
        var list = await sessions.ListFilteredAsync(state, query.Browser, engine, query.TestRunId, limit, cancellationToken).ConfigureAwait(false);
        var names = (await nodes.ListAsync(cancellationToken).ConfigureAwait(false)).ToDictionary(n => n.Id, n => n.Name);
        return list.Select(item => item.ToDto(item.NodeId is { } id ? names.GetValueOrDefault(id) : null)).ToList();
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
    public async Task<SessionDto?> StopAsync(Guid id, CancellationToken cancellationToken)
    {
        var session = await UpdateAsync(
            id,
            (s, now) =>
            {
                if (s.RequestStop(now))
                {
                    sessions.RecordState(s, now, "Stop requested.");
                }
            },
            cancellationToken).ConfigureAwait(false);
        return session is null ? null : await ToDtoAsync(session, cancellationToken).ConfigureAwait(false);
    }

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

        var node = await nodes.FindByIdAsync(nodeId, cancellationToken).ConfigureAwait(false);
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

    public async Task<ArtifactDto?> UploadArtifactAsync(
        Guid sessionId, ArtifactKind kind, ReadOnlyMemory<byte> content, string? fileName, CancellationToken cancellationToken)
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
        return session.ToDto(node?.Name);
    }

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
