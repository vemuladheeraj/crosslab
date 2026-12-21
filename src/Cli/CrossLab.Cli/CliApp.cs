using System.Globalization;
using System.Text.Json;
using CrossLab.Contracts;
using CrossLab.Contracts.Identity;
using CrossLab.Contracts.Nodes;
using CrossLab.Contracts.Operations;
using CrossLab.Contracts.Sessions;

namespace CrossLab.Cli;

/// <summary>The <c>crosslab</c> command. Exit codes: 0 done, 1 failed, 2 usage, 3 sign-in needed, 4 not allowed,
/// 5 not found, 6 server not reachable, 7 a limit is reached, 130 cancelled.</summary>
internal sealed partial class CliApp(CliEnvironment environment)
{
    private static readonly HashSet<string> Flags = new(StringComparer.Ordinal)
    {
        "json", "wait", "all", "capture-network", "record-video", "password-stdin", "api-key-stdin", "help",
        "yes", "dry-run", "no-start", "internal-tls", "skip-backup", "check",
    };

    private static readonly JsonSerializerOptions Indented = new(CrossLabClient.Json) { WriteIndented = true };

    private Arguments _args = null!;
    private bool _json;

    private TextWriter Out => environment.Out;

    public async Task<int> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
    {
        try
        {
            if (args is ["--version" or "-v"])
            {
                Out.WriteLine(OwnVersion);
                return 0;
            }

            _json = args.Contains("--json"); // For problems with the arguments themselves.
            _args = Arguments.Parse(args, Flags);
            _json = _args.Flag("json");
            if (_args.Words.Count == 0 || _args.Flag("help") || _args.Words[0] is "help" or "-h")
            {
                Out.Write(Help);
                return _args.Words.Count == 0 ? 2 : 0;
            }

            Normalize(_args.Words);
            await DispatchAsync(cancellationToken).ConfigureAwait(false);
            return _exitCode;
        }
        catch (CliException ex)
        {
            return Fail(ex.Message, ex.ExitCode);
        }
        catch (HttpRequestException ex)
        {
            return Fail($"cannot reach the server: {ex.InnerException?.Message ?? ex.Message}", 6);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Fail("the server did not answer in time.", 6);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Fail(ex.Message, 1);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return Fail("cancelled.", 130);
        }
    }

    private int _exitCode;

    /// <summary>One line for people. With --json an object, so that scripts can tell the problems apart.</summary>
    private int Fail(string message, int code)
    {
        environment.Error.WriteLine(_json
            ? JsonSerializer.Serialize(new { error = new { code = ErrorCodes.GetValueOrDefault(code, "failed"), exitCode = code, message } }, CrossLabClient.Json)
            : $"crosslab: {message}");
        return code;
    }

    private static readonly Dictionary<int, string> ErrorCodes = new()
    {
        [2] = "usage",
        [3] = "sign-in-needed",
        [4] = "not-allowed",
        [5] = "not-found",
        [6] = "unreachable",
        [7] = "limit-reached",
        [130] = "cancelled",
    };

    /// <summary>"crosslab sessions &lt;id&gt;" means show, "crosslab artifacts &lt;id&gt;" means list.</summary>
    internal static void ImplyVerb(List<string> words)
    {
        if (words.Count > 1 && System.Guid.TryParse(words[1], out _))
        {
            switch (words[0])
            {
                case "sessions" or "runs" or "nodes":
                    words.Insert(1, "show");
                    break;
                case "artifacts":
                    words.Insert(1, "list");
                    break;
            }
        }
    }

    // ----- Sign-in and context -----

    private async Task LoginAsync(CancellationToken ct)
    {
        var config = CliConfig.Load(environment.ConfigDirectory);
        var url = _args.Option("url") ?? environment.Variable("CROSSLAB_URL") ?? config.Url
            ?? throw new CliException("Give the server address with --url, for example https://crosslab.example.com.", 2);
        var email = _args.Option("email");
        var keyFromStdin = _args.Flag("api-key-stdin");
        var passwordFromStdin = _args.Flag("password-stdin");
        var ca = _args.Option("ca-certificate");
        _args.RejectUnknown();

        config.ForgetCredentials();
        config.CaCertificate = ca is not null ? Path.GetFullPath(ca)
            : config.Url == NormalizeUrl(url).AbsoluteUri ? config.CaCertificate : null;
        config.Url = NormalizeUrl(url).AbsoluteUri;
        using var client = new CrossLabClient(environment, config, NormalizeUrl(url), apiKey: null);
        string who;
        if (email is null || keyFromStdin)
        {
            var key = keyFromStdin ? environment.Input.ReadLine()?.Trim() : environment.ReadSecret("API key: ");
            if (string.IsNullOrEmpty(key) || !key.StartsWith("clk_", StringComparison.Ordinal))
            {
                throw new CliException("That is not a CrossLab API key. Keys start with 'clk_'.", 2);
            }

            using var keyClient = new CrossLabClient(environment, config, NormalizeUrl(url), key);
            var me = await keyClient.GetAsync<CurrentUserDto>($"{ApiRoutes.Auth}/me", ct).ConfigureAwait(false);
            (config.CredentialKind, config.Secret, config.OrganizationId) = ("apikey", key, me.OrganizationId);
            who = $"API key of {me.User.Email}";
        }
        else
        {
            var password = passwordFromStdin ? environment.Input.ReadLine() : environment.ReadSecret("Password: ");
            if (string.IsNullOrEmpty(password))
            {
                throw new CliException("Give a password.", 2);
            }

            var signedIn = await client.LoginAsync(email, password, ct).ConfigureAwait(false);
            (config.CredentialKind, config.Secret, config.AccessToken, config.AccessExpiresAt) =
                ("password", signedIn.RefreshToken, signedIn.AccessToken, signedIn.AccessExpiresAt);
            who = signedIn.User.Email;
        }

        config.Save(environment.ConfigDirectory);
        Print(new { url = config.Url, account = who, credential = config.CredentialKind }, () =>
        {
            Out.WriteLine($"Signed in to {config.Url} as {who}.");
            if (!OperatingSystem.IsWindows())
            {
                Out.WriteLine($"The credential is stored in {CliConfig.PathIn(environment.ConfigDirectory)}, readable only by you.");
            }
        });
    }

    private async Task LogoutAsync(CancellationToken ct)
    {
        _args.RejectUnknown();
        var config = CliConfig.Load(environment.ConfigDirectory);
        if (config.Url is { } url)
        {
            using var client = new CrossLabClient(environment, config, new Uri(url), apiKey: null);
            await client.LogoutAsync(ct).ConfigureAwait(false);
        }

        config.ForgetCredentials();
        config.Save(environment.ConfigDirectory);
        Print(new { signedOut = true }, () => Out.WriteLine("Signed out. API keys stay valid until they are revoked in CrossLab."));
    }

    private async Task WhoAmIAsync(CancellationToken ct)
    {
        using var client = Connect();
        var me = await client.GetAsync<CurrentUserDto>($"{ApiRoutes.Auth}/me", ct).ConfigureAwait(false);
        Print(me, () =>
        {
            var organization = me.Organizations.FirstOrDefault(o => o.OrganizationId == me.OrganizationId);
            Out.WriteLine($"{me.User.DisplayName} <{me.User.Email}>{(me.User.IsPlatformAdmin ? ", platform admin" : string.Empty)}");
            Out.WriteLine($"Organization: {organization?.Name ?? "none"} ({me.Role ?? "no role"})");
            Out.WriteLine($"Permissions:  {string.Join(", ", me.Permissions)}");
        });
    }

    private async Task StatusAsync(CancellationToken ct)
    {
        using var client = Connect();
        var overview = await client.GetAsync<OverviewDto>(ApiRoutes.Overview, ct).ConfigureAwait(false);
        Print(overview, () => Out.WriteLine(
            $"Sessions: {overview.RunningSessions} running, {overview.StartingSessions} starting, {overview.QueuedSessions} queued; "
            + $"{overview.FailedLast24Hours} failed and {overview.FinishedLast24Hours} finished in the last 24 hours.\n"
            + $"Nodes:    {overview.OnlineNodes} of {overview.TotalNodes} online, {overview.ReservedCpu:0.#} of {overview.TotalCpu} CPUs reserved.\n"
            + $"Devices:  {overview.DevicesAvailable} of {overview.DevicesTotal} available."));
    }

    private async Task OrganizationsAsync(CancellationToken ct)
    {
        using var client = Connect();
        var me = await client.GetAsync<CurrentUserDto>($"{ApiRoutes.Auth}/me", ct).ConfigureAwait(false);
        Print(me.Organizations, () => Table(
            ["", "NAME", "ROLE", "ID"],
            me.Organizations.Select(o => new[] { o.OrganizationId == me.OrganizationId ? "*" : string.Empty, o.Name, o.Role, o.OrganizationId.ToString() })));
    }

    private async Task UseOrganizationAsync(CancellationToken ct)
    {
        var wanted = _args.Word(2, "organization name or ID");
        using var client = Connect();
        var me = await client.GetAsync<CurrentUserDto>($"{ApiRoutes.Auth}/me", ct).ConfigureAwait(false);
        var match = me.Organizations.FirstOrDefault(o => o.OrganizationId.ToString() == wanted)
            ?? me.Organizations.SingleOrDefault(o => string.Equals(o.Name, wanted, StringComparison.OrdinalIgnoreCase))
            ?? throw new CliException($"You are not a member of an organization called '{wanted}'.", 5);
        var config = CliConfig.Load(environment.ConfigDirectory);
        if (config.CredentialKind == "apikey")
        {
            throw new CliException("An API key belongs to one organization. Log in with another key to switch.", 2);
        }

        (config.OrganizationId, config.ProjectId) = (match.OrganizationId, null);
        config.Save(environment.ConfigDirectory);
        Print(match, () => Out.WriteLine($"Using {match.Name}."));
    }

    private async Task ProjectsAsync(CancellationToken ct)
    {
        using var client = Connect();
        var projects = await client.GetAsync<List<ProjectDto>>(ApiRoutes.Projects, ct).ConfigureAwait(false);
        var current = CurrentProject();
        Print(projects, () => Table(
            ["", "NAME", "LIMIT", "ID"],
            projects.Where(p => p.ArchivedAt is null).Select(p => new[]
            {
                p.Id == current ? "*" : string.Empty, p.Name, p.MaxConcurrentSessions?.ToString(CultureInfo.InvariantCulture) ?? "-", p.Id.ToString(),
            })));
    }

    private async Task UseProjectAsync(CancellationToken ct)
    {
        var wanted = _args.Word(2, "project name or ID, or 'none'");
        var config = CliConfig.Load(environment.ConfigDirectory);
        if (wanted == "none")
        {
            config.ProjectId = null;
        }
        else
        {
            using var client = Connect();
            var projects = await client.GetAsync<List<ProjectDto>>(ApiRoutes.Projects, ct).ConfigureAwait(false);
            config.ProjectId = (projects.FirstOrDefault(p => p.Id.ToString() == wanted)
                ?? projects.SingleOrDefault(p => string.Equals(p.Name, wanted, StringComparison.OrdinalIgnoreCase))
                ?? throw new CliException($"No project called '{wanted}' that you can see.", 5)).Id;
        }

        config.Save(environment.ConfigDirectory);
        Print(new { projectId = config.ProjectId }, () => Out.WriteLine(
            config.ProjectId is null ? "New sessions and runs go to the organization's default project." : $"Using project {wanted}."));
    }

    // ----- Fleet -----

    private async Task EnvironmentsAsync(CancellationToken ct)
    {
        using var client = Connect();
        var list = await client.GetAsync<List<EnvironmentDto>>(ApiRoutes.Environments, ct).ConfigureAwait(false);
        Print(list, () => Table(
            ["ID", "NAME", "ENGINE", "MODES", "NODES", "AVAILABLE"],
            list.Select(e => new[] { e.Id, e.DisplayName, e.Engine, string.Join('/', e.Modes), e.CompatibleNodes.ToString(CultureInfo.InvariantCulture), YesNo(e.Available) })));
    }

    private async Task NodesAsync(CancellationToken ct)
    {
        using var client = Connect();
        var nodes = await client.GetAsync<List<NodeDto>>(ApiRoutes.Nodes, ct).ConfigureAwait(false);
        Print(nodes, () => Table(
            ["NAME", "STATUS", "OS", "AGENT", "CPU", "MEMORY", "SESSIONS", "HEARTBEAT"],
            nodes.Select(n => new[]
            {
                n.Name, n.Status, n.OperatingSystem, n.AgentVersion,
                n.CpuPercent is { } cpu ? $"{cpu:0}% of {n.CpuCount}" : n.CpuCount.ToString(CultureInfo.InvariantCulture),
                n.MemoryUsedMb is { } used ? $"{used / 1024.0:0.#}/{n.MemoryMb / 1024.0:0.#} GB" : $"{n.MemoryMb / 1024.0:0.#} GB",
                n.ActiveSessions.ToString(CultureInfo.InvariantCulture), Ago(n.LastHeartbeatAt),
            })));
    }

    private async Task NodeAsync(CancellationToken ct)
    {
        var id = Guid(_args.Word(2, "node ID"), "node ID");
        using var client = Connect();
        var node = await client.GetAsync<NodeDto>($"{ApiRoutes.Nodes}/{id}", ct).ConfigureAwait(false);
        Print(node, () =>
        {
            Facts(
                ("Name", node.Name), ("Status", node.Status), ("System", $"{node.OperatingSystem} {node.Architecture}"),
                ("Agent", node.AgentVersion), ("Heartbeat", Ago(node.LastHeartbeatAt)), ("Sessions", node.ActiveSessions.ToString(CultureInfo.InvariantCulture)),
                ("Reserved", $"{node.ReservedCpu:0.#} CPUs, {node.ReservedMemoryMb / 1024.0:0.#} GB"), ("Free disk", node.DiskFreeMb is { } disk ? $"{disk / 1024.0:0.#} GB" : "unknown"),
                ("Transport", node.Transport switch { "PinnedTls" => "TLS, certificate pinned", "Tls" => "TLS", "Http" => "plain HTTP", _ => "no session gateway" }),
                ("Shared", YesNo(node.IsShared)), ("Secret", node.RotationPending ? "rotation pending" : node.SecretRotatedAt is { } at ? $"rotated {Ago(at)}" : "never rotated"));
            Out.WriteLine("Capabilities:");
            foreach (var capability in node.Capabilities.Order(StringComparer.Ordinal))
            {
                Out.WriteLine($"  {capability}");
            }
        });
    }

    /// <summary>Lists what an operator should look at, one line per problem.</summary>
    private async Task DiagnoseNodesAsync(CancellationToken ct)
    {
        using var client = Connect();
        var nodes = await client.GetAsync<List<NodeDto>>(ApiRoutes.Nodes, ct).ConfigureAwait(false);
        var problems = nodes.SelectMany(NodeProblems).ToList();
        Print(problems.Select(p => new { node = p.Node, problem = p.Problem }), () =>
        {
            if (nodes.Count == 0)
            {
                Out.WriteLine("No nodes are registered. Pair one from the dashboard's Nodes page.");
            }
            else if (problems.Count == 0)
            {
                Out.WriteLine(nodes.Count == 1 ? "The node looks healthy." : $"All {nodes.Count} nodes look healthy.");
            }

            foreach (var (node, problem) in problems)
            {
                Out.WriteLine($"{node}: {problem}");
            }
        });
    }

    internal static IEnumerable<(string Node, string Problem)> NodeProblems(NodeDto node)
    {
        if (node.Status != "Online")
        {
            yield return (node.Name, $"is {node.Status.ToLowerInvariant()}, last heard from {Ago(node.LastHeartbeatAt)}.");
        }

        if (node.DiskFreeMb is < 5 * 1024)
        {
            yield return (node.Name, $"has only {node.DiskFreeMb / 1024.0:0.#} GB of free disk.");
        }

        if (node.MemoryUsedMb is { } used && node.MemoryMb > 0 && used > node.MemoryMb * 0.9)
        {
            yield return (node.Name, "uses more than 90% of its memory.");
        }

        if (node.RotationPending)
        {
            yield return (node.Name, "has not picked up its new secret yet.");
        }

        if (node.Capabilities.Contains("problem:tls-required"))
        {
            yield return (node.Name, "gets no sessions because its gateway has no TLS. Set Agent:Gateway:ListenUrl and AdvertisedUrl to https.");
        }
        else if (!node.Capabilities.Any(c => c.StartsWith("browser:", StringComparison.Ordinal) || c == "android:ready"))
        {
            yield return (node.Name, "offers no browsers or Android devices. Check Docker or the Android SDK on it.");
        }
    }

    private async Task DevicesAsync(CancellationToken ct)
    {
        using var client = Connect();
        var devices = await client.GetAsync<List<DeviceDto>>(ApiRoutes.Devices, ct).ConfigureAwait(false);
        Print(devices, () => Table(
            ["AVD", "NODE", "STATE", "APPIUM", "SESSION"],
            devices.Select(d => new[] { d.AvdName, d.NodeName, d.State, YesNo(d.AppiumAvailable), d.SessionId?.ToString() ?? "-" })));
    }

    // ----- Sessions -----

    private async Task SessionsAsync(CancellationToken ct)
    {
        var query = new List<string>();
        AddQuery(query, "state", _args.Option("state"));
        AddQuery(query, "engine", _args.Option("engine"));
        AddQuery(query, "testRunId", _args.Option("run"));
        AddQuery(query, "projectId", CurrentProject()?.ToString());
        AddQuery(query, "limit", _args.Option("limit") ?? "50");
        using var client = Connect();
        var sessions = await client.GetAsync<List<SessionDto>>($"{ApiRoutes.Sessions}?{string.Join('&', query)}", ct).ConfigureAwait(false);
        Print(sessions, () => Table(
            ["ID", "ENVIRONMENT", "STATE", "MODE", "NODE", "CREATED", "NAME"],
            sessions.Select(s => new[]
            {
                s.Id.ToString(), s.Android?.AvdName ?? s.EnvironmentId, s.State, s.Mode, s.NodeName ?? "-", Ago(s.CreatedAt), s.TestName ?? string.Empty,
            })));
    }

    private async Task SessionAsync(CancellationToken ct)
    {
        var id = Guid(_args.Word(2, "session ID"), "session ID");
        using var client = Connect();
        var session = await client.GetAsync<SessionDto>($"{ApiRoutes.Sessions}/{id}", ct).ConfigureAwait(false);
        Print(session, () => PrintSession(session));
    }

    /// <summary>The session that the options describe.</summary>
    private CreateSessionRequest SessionRequest(bool hasEnvironment, int wordIndex)
    {
        var template = _args.Option("template");
        var environmentId = template is null || hasEnvironment
            ? _args.Word(wordIndex, "environment, such as chrome, firefox, playwright-chromium or android (see 'crosslab envs')")
            : string.Empty;
        var settings = new SessionSettings(Locale: _args.Option("locale"), TimeZone: _args.Option("time-zone"));
        if (_args.Option("screen") is { } screen)
        {
            settings = screen.Split('x') is [var width, var height] && int.TryParse(width, out var w) && int.TryParse(height, out var h)
                ? settings with { ScreenWidth = w, ScreenHeight = h }
                : throw new CliException("--screen must look like 1600x900.", 2);
        }

        return new CreateSessionRequest(
            environmentId,
            _args.Option("mode") ?? (template is null ? "Automated" : string.Empty),
            _args.Number("timeout"),
            Cpu: _args.Option("cpu") is { } cpu ? Decimal(cpu, "cpu") : null,
            MemoryMb: _args.Number("memory"),
            RecordVideo: _args.Flag("record-video"),
            TestRunId: _args.Option("run") is { } run ? Guid(run, "run ID") : null,
            TestName: _args.Option("name"),
            Tags: _args.Options("tag") is { Count: > 0 } tags ? tags : null,
            AvdName: _args.Option("avd"),
            ProjectId: CurrentProject(),
            CaptureNetwork: _args.Flag("capture-network"),
            NetworkProfile: _args.Option("network"),
            Template: template,
            Settings: settings.IsEmpty() ? null : settings);
    }

    private async Task CreateSessionAsync(CancellationToken ct)
    {
        var request = SessionRequest(hasEnvironment: _args.Words.Count > 2, wordIndex: 2);
        var wait = _args.Flag("wait");
        var waitSeconds = _args.Number("wait-timeout") ?? 600;
        using var client = Connect();
        var created = await client.PostAsync<CreateSessionResponse>(ApiRoutes.Sessions, request, ct).ConfigureAwait(false);
        var session = wait ? await WaitAsync(client, created.Session.Id, waitSeconds, ct).ConfigureAwait(false) : created.Session;
        Print(created with { Session = session }, () =>
        {
            PrintSession(session);
            Out.WriteLine();
            Out.WriteLine("These addresses contain the session's secret. Keep them out of logs.");
            Out.WriteLine($"  WebDriver:  {created.WebDriverUrl}");
            if (created.PlaywrightUrl is { } playwright)
            {
                Out.WriteLine($"  Playwright: {playwright}");
                Out.WriteLine($"  Token:      {created.AccessToken}");
            }
        });
    }

    private async Task WaitSessionAsync(CancellationToken ct)
    {
        var id = Guid(_args.Word(2, "session ID"), "session ID");
        var seconds = _args.Number("timeout") ?? 600;
        using var client = Connect();
        var session = await WaitAsync(client, id, seconds, ct).ConfigureAwait(false);
        Print(session, () => PrintSession(session));
    }

    /// <summary>Waits until a session can be used or has ended. Fails if it ended without becoming ready.</summary>
    private async Task<SessionDto> WaitAsync(CrossLabClient client, Guid id, int seconds, CancellationToken ct)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(seconds);
        while (true)
        {
            var session = await client.GetAsync<SessionDto>($"{ApiRoutes.Sessions}/{id}", ct).ConfigureAwait(false);
            if (session.State is "Ready" or "Running")
            {
                return session;
            }

            if (session.EndedAt is not null)
            {
                throw new CliException($"Session {id} is {session.State.ToLowerInvariant()}: {session.FailureReason ?? "no reason given"}.");
            }

            if (DateTimeOffset.UtcNow > deadline)
            {
                throw new CliException($"Session {id} is still {session.State.ToLowerInvariant()} after {seconds} seconds.");
            }

            await Task.Delay(environment.Pause, ct).ConfigureAwait(false);
        }
    }

    private async Task StopSessionAsync(CancellationToken ct)
    {
        var id = Guid(_args.Word(2, "session ID"), "session ID");
        using var client = Connect();
        var session = await client.PostAsync<SessionDto>($"{ApiRoutes.Sessions}/{id}/stop", null, ct).ConfigureAwait(false);
        Print(session, () => Out.WriteLine($"Session {id} is {session.State.ToLowerInvariant()}."));
    }

    private async Task EventsAsync(CancellationToken ct)
    {
        var id = Guid(_args.Word(2, "session ID"), "session ID");
        using var client = Connect();
        var events = await client.GetAsync<List<SessionEventDto>>($"{ApiRoutes.Sessions}/{id}/events", ct).ConfigureAwait(false);
        Print(events, () => Table(
            ["AT", "TYPE", "MESSAGE"],
            events.Select(e => new[] { e.At.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture), e.Type, e.Message })));
    }

    private void PrintSession(SessionDto s) => Facts(
        ("ID", s.Id.ToString()), ("Environment", s.Android?.AvdName ?? $"{s.EnvironmentId} ({s.Browser} {s.BrowserVersion})"),
        ("State", s.State), ("Mode", s.Mode), ("Node", s.NodeName ?? "-"), ("Created", Ago(s.CreatedAt)),
        ("Expires", s.ExpiresAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)), ("Network", s.NetworkProfile ?? "full speed"),
        ("Failure", s.FailureReason ?? "-"));

    // ----- Artifacts -----

    private async Task ArtifactsAsync(CancellationToken ct)
    {
        var id = Guid(_args.Word(2, "session ID"), "session ID");
        using var client = Connect();
        var artifacts = await client.GetAsync<List<ArtifactDto>>($"{ApiRoutes.Sessions}/{id}/artifacts", ct).ConfigureAwait(false);
        Print(artifacts, () => Table(
            ["ID", "KIND", "FILE", "SIZE"],
            artifacts.Select(a => new[] { a.Id.ToString(), a.Kind, a.FileName, Size(a.SizeBytes) })));
    }

    private async Task DownloadAsync(CancellationToken ct)
    {
        var id = Guid(_args.Word(2, "session ID"), "session ID");
        var only = _args.Words.Count > 3 ? Guid(_args.Words[3], "artifact ID") : (Guid?)null;
        var directory = _args.Option("out") ?? ".";
        using var client = Connect();
        var artifacts = await client.GetAsync<List<ArtifactDto>>($"{ApiRoutes.Sessions}/{id}/artifacts", ct).ConfigureAwait(false);
        var chosen = only is { } one
            ? [artifacts.FirstOrDefault(a => a.Id == one) ?? throw new CliException($"Session {id} has no artifact {one}.", 5)]
            : artifacts;
        Directory.CreateDirectory(directory);
        var saved = new List<string>();
        foreach (var artifact in chosen)
        {
            // Names come from the server: keep only the file name, so nothing is written outside the folder.
            var name = $"{artifact.Id.ToString()[..8]}-{SafeFileName(artifact.FileName)}";
            var file = Path.Combine(directory, name);
            var size = await client.DownloadAsync($"{ApiRoutes.Sessions}/{id}/artifacts/{artifact.Id}", file, ct).ConfigureAwait(false);
            saved.Add(file);
            if (!_json)
            {
                Out.WriteLine($"{file}  {Size(size)}");
            }
        }

        if (_json)
        {
            Out.WriteLine(JsonSerializer.Serialize(saved, CrossLabClient.Json));
        }
        else if (saved.Count == 0)
        {
            Out.WriteLine("The session has no artifacts.");
        }
    }

    internal static string SafeFileName(string name)
    {
        var file = Path.GetFileName(name.Replace('\\', '/').Split('/')[^1]);
        var clean = new string([.. file.Select(c => Path.GetInvalidFileNameChars().Contains(c) || c is ':' or '*' or '?' ? '_' : c)]).Trim('.', ' ');
        return clean.Length == 0 ? "artifact" : clean;
    }

    // ----- Runs -----

    private async Task RunsAsync(CancellationToken ct)
    {
        var query = new List<string>();
        AddQuery(query, "status", _args.Option("status"));
        AddQuery(query, "branch", _args.Option("branch"));
        AddQuery(query, "search", _args.Option("search"));
        AddQuery(query, "projectId", CurrentProject()?.ToString());
        AddQuery(query, "limit", _args.Option("limit") ?? "50");
        using var client = Connect();
        var runs = await client.GetAsync<List<TestRunDto>>($"{ApiRoutes.Runs}?{string.Join('&', query)}", ct).ConfigureAwait(false);
        Print(runs, () => Table(
            ["ID", "NAME", "STATUS", "BRANCH", "SESSIONS", "TESTS", "STARTED"],
            runs.Select(r => new[]
            {
                r.Id.ToString(), r.Name, r.Status, r.Branch ?? "-", $"{r.CompletedSessions}/{r.TotalSessions}", Counts(r.Results), Ago(r.StartedAt),
            })));
    }

    private async Task RunAsync(CancellationToken ct)
    {
        var id = Guid(_args.Word(2, "run ID"), "run ID");
        using var client = Connect();
        var detail = await client.GetAsync<TestRunDetailDto>($"{ApiRoutes.Runs}/{id}", ct).ConfigureAwait(false);
        Print(detail, () =>
        {
            var run = detail.Run;
            Facts(
                ("ID", run.Id.ToString()), ("Name", run.Name), ("Status", run.Status), ("Branch", run.Branch ?? "-"), ("Commit", run.CommitSha ?? "-"),
                ("Started", Ago(run.StartedAt)), ("Summary", run.Summary ?? "-"), ("Tests", Counts(run.Results)));
            Out.WriteLine();
            Table(["SESSION", "ENVIRONMENT", "STATE", "NAME"],
                detail.Sessions.Select(x => new[] { x.Id.ToString(), x.Android?.AvdName ?? x.EnvironmentId, x.State, x.TestName ?? string.Empty }));
        });
    }

    private async Task CreateRunAsync(CancellationToken ct)
    {
        var request = new CreateTestRunRequest(
            _args.Word(2, "run name"),
            _args.Option("branch") ?? CiBranch(),
            _args.Option("commit") ?? CiCommit(),
            _args.Option("external-id"),
            _args.Options("tag") is { Count: > 0 } tags ? tags : null,
            CurrentProject());
        using var client = Connect();
        var run = await client.PostAsync<TestRunDto>(ApiRoutes.Runs, request, ct).ConfigureAwait(false);
        Print(run, () => Out.WriteLine(run.Id));
    }

    private async Task CompleteRunAsync(CancellationToken ct)
    {
        var id = Guid(_args.Word(2, "run ID"), "run ID");
        var request = new CompleteTestRunRequest(_args.Option("status"), _args.Option("summary"));
        using var client = Connect();
        var run = await client.PostAsync<TestRunDto>($"{ApiRoutes.Runs}/{id}/complete", request, ct).ConfigureAwait(false);
        Print(run, () => Out.WriteLine($"Run {run.Name} is {run.Status.ToLowerInvariant()}."));
    }

    // ----- API keys -----

    private async Task KeysAsync(CancellationToken ct)
    {
        using var client = Connect();
        var keys = await client.GetAsync<List<ApiKeyDto>>(ApiRoutes.ApiKeys, ct).ConfigureAwait(false);
        Print(keys, () => Table(
            ["ID", "NAME", "PREFIX", "STATUS", "SCOPES", "EXPIRES", "LAST USED"],
            keys.Select(k => new[]
            {
                k.Id.ToString(), k.Name, k.Prefix, k.Status, string.Join(' ', k.Scopes),
                k.ExpiresAt?.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "never", k.LastUsedAt is { } used ? Ago(used) : "never",
            })));
    }

    private async Task CreateKeyAsync(CancellationToken ct)
    {
        var scopes = _args.Options("scope");
        if (scopes.Count == 0)
        {
            throw new CliException("Give at least one --scope, for example --scope sessions:create --scope sessions:view.", 2);
        }

        var request = new CreateApiKeyRequest(
            _args.Word(2, "key name"), scopes, _args.Option("project") is { } p ? Guid(p, "project ID") : CurrentProject(), _args.Number("days"));
        using var client = Connect();
        var created = await client.PostAsync<CreateApiKeyResponse>(ApiRoutes.ApiKeys, request, ct).ConfigureAwait(false);
        Print(created, () =>
        {
            Out.WriteLine(created.Key);
            environment.Error.WriteLine("This is the only time the key is shown. Store it as a secret, for example CROSSLAB_API_KEY in CI.");
        });
    }

    private async Task RevokeKeyAsync(CancellationToken ct)
    {
        var id = Guid(_args.Word(2, "key ID"), "key ID");
        using var client = Connect();
        await client.DeleteAsync($"{ApiRoutes.ApiKeys}/{id}", ct).ConfigureAwait(false);
        Print(new { id, revoked = true }, () => Out.WriteLine($"Key {id} is revoked."));
    }

    // ----- Plumbing -----

    /// <summary>The server and credential: options and CROSSLAB_* variables win over the saved login.</summary>
    private CrossLabClient Connect()
    {
        _args.RejectUnknown();
        var config = CliConfig.Load(environment.ConfigDirectory);
        var url = _args.Option("url") ?? environment.Variable("CROSSLAB_URL") ?? config.Url
            ?? throw new CliException("Not logged in. Run 'crosslab login --url <server>' or set CROSSLAB_URL and CROSSLAB_API_KEY.", 3);
        var key = environment.Variable("CROSSLAB_API_KEY") is { Length: > 0 } fromEnvironment ? fromEnvironment
            : config.CredentialKind == "apikey" ? config.Secret ?? throw new CliException("Your saved API key cannot be read here. Run 'crosslab login' again.", 3)
            : null;
        if (key is null && config.CredentialKind is null)
        {
            throw new CliException("Not logged in. Run 'crosslab login' or set CROSSLAB_API_KEY.", 3);
        }

        var client = new CrossLabClient(environment, config, NormalizeUrl(url), key);
        client.OrganizationId = environment.Variable("CROSSLAB_ORGANIZATION") is { Length: > 0 } organization
            ? Guid(organization, "organization in CROSSLAB_ORGANIZATION")
            : config.OrganizationId;
        return client;
    }

    private Guid? CurrentProject() =>
        environment.Variable("CROSSLAB_PROJECT") is { Length: > 0 } project ? Guid(project, "project in CROSSLAB_PROJECT")
            : CliConfig.Load(environment.ConfigDirectory).ProjectId;

    private static Uri NormalizeUrl(string url) =>
        Uri.TryCreate(url.EndsWith('/') ? url : url + "/", UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"
            ? uri
            : throw new CliException($"'{url}' is not an http or https address.", 2);

    private static Guid Guid(string text, string what) =>
        System.Guid.TryParse(text, out var id) ? id : throw new CliException($"'{text}' is not a valid {what}.", 2);

    private static double Decimal(string text, string option) =>
        double.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) ? value
            : throw new CliException($"--{option} must be a number such as 1.5.", 2);

    private static void AddQuery(List<string> query, string name, string? value)
    {
        if (!string.IsNullOrEmpty(value))
        {
            query.Add($"{name}={Uri.EscapeDataString(value)}");
        }
    }

    private void Print<T>(T value, Action human)
    {
        if (_json)
        {
            Out.WriteLine(JsonSerializer.Serialize(value, CrossLabClient.Json));
        }
        else
        {
            human();
        }
    }

    private void Facts(params (string Label, string Value)[] facts)
    {
        var width = facts.Max(f => f.Label.Length) + 2;
        foreach (var (label, value) in facts)
        {
            Out.WriteLine($"{(label + ":").PadRight(width)}{value}");
        }
    }

    private void Table(string[] headers, IEnumerable<string[]> rows)
    {
        var all = rows.ToList();
        if (all.Count == 0)
        {
            Out.WriteLine("Nothing to show.");
            return;
        }

        var widths = headers.Select((h, i) => Math.Max(h.Length, all.Max(r => r[i].Length))).ToArray();
        string Line(string[] cells) => string.Join("  ", cells.Select((c, i) => i == cells.Length - 1 ? c : c.PadRight(widths[i]))).TrimEnd();
        Out.WriteLine(Line(headers));
        foreach (var row in all)
        {
            Out.WriteLine(Line(row));
        }
    }

    private static string YesNo(bool value) => value ? "yes" : "no";

    internal static string Size(long bytes) =>
        bytes switch
        {
            < 1024 => $"{bytes} B",
            < 1024 * 1024 => string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024.0:0.#} KB"),
            _ => string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024.0 / 1024:0.#} MB"),
        };

    internal static string Ago(DateTimeOffset at)
    {
        var span = DateTimeOffset.UtcNow - at;
        return span.TotalSeconds < 60 ? "just now"
            : span.TotalMinutes < 60 ? $"{(int)span.TotalMinutes} min ago"
            : span.TotalHours < 48 ? $"{(int)span.TotalHours} h ago"
            : $"{(int)span.TotalDays} days ago";
    }
}
