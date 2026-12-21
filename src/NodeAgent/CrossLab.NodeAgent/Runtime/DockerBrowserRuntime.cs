using System.Globalization;
using CrossLab.Contracts.Sessions;
using CrossLab.NodeAgent.Host;
using Microsoft.Extensions.Options;

namespace CrossLab.NodeAgent.Runtime;

/// <summary>
/// One hardened Selenium standalone container on its own network per session. The container gets no
/// Docker socket, host mounts or privileges.
/// </summary>
public sealed partial class DockerBrowserRuntime(
    IDockerCli docker,
    IOptions<RuntimeOptions> options,
    IOptions<AgentOptions> agent,
    TimeProvider clock,
    ILogger<DockerBrowserRuntime> logger) : IBrowserRuntime
{
    private const int WebDriverPort = 4444;
    private const int ViewerPort = 7900;
    private const int PlaywrightPort = 3000;
    private const int MaxLogChars = 200_000;
    private const int MinimumFilteringEngine = 28;
    private const string EgressProxyAlias = "egress-proxy";
    private const string EgressProxyUrl = "http://egress-proxy:3128";
    private const string VideoFileName = "session.mp4";

    private readonly RuntimeOptions _options = options.Value;

    private string NodeLabel =>
        string.IsNullOrWhiteSpace(agent.Value.NodeName) ? Environment.MachineName : agent.Value.NodeName.Trim();

    private string Self => string.IsNullOrWhiteSpace(_options.SelfContainer) ? Environment.MachineName : _options.SelfContainer;

    private string? EgressProxy => string.IsNullOrWhiteSpace(_options.EgressProxyContainer) ? null : _options.EgressProxyContainer;

    private string? VideoImage => string.IsNullOrWhiteSpace(_options.VideoImage) ? null : _options.VideoImage.Trim();

    public static string ContainerName(Guid sessionId) => $"crosslab-session-{sessionId:N}";

    public static string VideoContainerName(Guid sessionId) => $"crosslab-video-{sessionId:N}";

    public static string NetworkName(Guid sessionId) => $"crosslab-net-{sessionId:N}";

    public async Task<IReadOnlyList<string>> DiscoverAsync(CancellationToken cancellationToken)
    {
        if (!_options.Enabled)
        {
            return [];
        }

        var version = await docker.RunAsync(["version", "--format", "{{.Server.Os}} {{.Server.Version}}"], null, cancellationToken).ConfigureAwait(false);
        var server = version.Output.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (!version.Succeeded || server.Length == 0 || !server[0].Equals("linux", StringComparison.OrdinalIgnoreCase))
        {
            return [];
        }

        // Older engines cannot keep a container off the host's bridge address, so filtering would not hold.
        if (EgressProxy is not null && !(server.Length > 1 && MajorVersion(server[1]) >= MinimumFilteringEngine))
        {
            LogEngineTooOld(MinimumFilteringEngine);
            return [];
        }

        List<string> capabilities =
        [
            "docker",
            SessionSettingsRules.Capability,
            .. _options.Browsers.Select(b => $"browser:{b.ToLowerInvariant()}"),
            .. _options.PlaywrightBrowsers.Select(b => $"playwright:{b.ToLowerInvariant()}"),
        ];
        if (VideoImage is not null)
        {
            capabilities.Add("video");
        }

        return capabilities;
    }

    public async Task StartAsync(SessionAssignment assignment, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(assignment);
        if (!_options.AllowedImagePrefixes.Any(p => assignment.Image.StartsWith(p, StringComparison.Ordinal))
            || assignment.Image.EndsWith(":latest", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Image '{assignment.Image}' is not approved on this node.");
        }

        var isPlaywright = IsPlaywright(assignment.Engine);
        var secret = assignment.RuntimeSecret ?? throw new InvalidOperationException("The session has no runtime secret.");
        var lifetime = (int)Math.Ceiling((assignment.ExpiresAt - clock.GetUtcNow()).TotalSeconds);
        if (lifetime <= 0)
        {
            throw new InvalidOperationException("The session has already expired.");
        }

        await EnsureImageAsync(assignment.Image, cancellationToken).ConfigureAwait(false);

        var id = assignment.SessionId;
        var network = NetworkName(id);
        // Both steps may already be done if the agent restarted part-way through an earlier attempt.
        List<string> create = ["network", "create", .. Labels(id)];
        if (EgressProxy is not null)
        {
            // "internal" removes the route out; "isolated" also removes the host's address on the bridge.
            create.AddRange(["--internal", "--opt", "com.docker.network.bridge.gateway_mode_ipv4=isolated"]);
        }

        create.Add(network);
        await RequireUnlessExistsAsync(create, cancellationToken).ConfigureAwait(false);
        if (_options.Connectivity == ContainerConnectivity.Network)
        {
            await RequireUnlessExistsAsync(["network", "connect", network, Self], cancellationToken).ConfigureAwait(false);
        }

        if (EgressProxy is { } proxy)
        {
            // Failing here fails the session: a browser is never started with unfiltered access instead.
            await RequireUnlessExistsAsync(["network", "connect", "--alias", EgressProxyAlias, network, proxy], cancellationToken)
                .ConfigureAwait(false);
        }

        var (arguments, environment) = BuildRunCommand(assignment, secret, lifetime);
        await RequireAsync(arguments, environment, cancellationToken).ConfigureAwait(false);

        if (!isPlaywright && assignment.RecordVideo && VideoImage is { } videoImage)
        {
            await StartVideoRecorderAsync(assignment, videoImage, lifetime, cancellationToken).ConfigureAwait(false);
        }
    }

    internal (List<string> Arguments, Dictionary<string, string> Environment) BuildRunCommand(
        SessionAssignment assignment, string secret, int lifetimeSeconds)
    {
        if (SessionSettingsRules.Validate(assignment.Settings) is { Count: > 0 } problems)
        {
            throw new InvalidOperationException($"The session's settings are not allowed: {string.Join(" ", problems.Values)}");
        }

        var id = assignment.SessionId;
        var isPlaywright = IsPlaywright(assignment.Engine);
        var memory = $"{assignment.MemoryMb}m";
        List<string> arguments =
        [
            "run", "--detach", "--init",
            "--name", ContainerName(id),
            "--network", NetworkName(id),
            .. Labels(id),
            "--label", $"crosslab.engine={assignment.Engine.ToLowerInvariant()}",
            "--label", $"crosslab.video={(assignment.RecordVideo ? "true" : "false")}",
            "--label", "crosslab.role=browser",
            "--cpus", assignment.Cpu.ToString("0.##", CultureInfo.InvariantCulture),
            "--memory", memory,
            "--memory-swap", memory,
            "--shm-size", $"{Math.Min(_options.ShmSizeMb, assignment.MemoryMb / 2)}m",
            "--pids-limit", _options.PidsLimit.ToString(CultureInfo.InvariantCulture),
            "--security-opt", "no-new-privileges",
            "--cap-drop", "ALL",
            // Name-based shortcuts to the host and cloud metadata. Filtering is the egress proxy's job: see SECURITY.md.
            "--add-host", "host.docker.internal:0.0.0.0",
            "--add-host", "gateway.docker.internal:0.0.0.0",
            "--add-host", "metadata.google.internal:0.0.0.0",
        ];

        if (EgressProxy is not null)
        {
            foreach (var name in new[] { "http_proxy", "https_proxy", "HTTP_PROXY", "HTTPS_PROXY" })
            {
                arguments.AddRange(["--env", $"{name}={EgressProxyUrl}"]);
            }

            arguments.AddRange(["--env", "no_proxy=localhost,127.0.0.1", "--env", "NO_PROXY=localhost,127.0.0.1"]);
        }

        Dictionary<string, string> environment;
        if (isPlaywright)
        {
            environment = new Dictionary<string, string>
            {
                ["PW_TEST_SCREENSHOT_NO_FONTS_READY"] = "1",
            };
            if (assignment.Settings?.TimeZone is { } zone)
            {
                environment["TZ"] = zone;
            }

            if (_options.Connectivity == ContainerConnectivity.PublishedPort)
            {
                arguments.AddRange(["--publish", $"127.0.0.1::{PlaywrightPort}"]);
            }

            foreach (var name in environment.Keys)
            {
                arguments.AddRange(["--env", name]);
            }

            arguments.AddRange(
            [
                "--entrypoint", "timeout", assignment.Image,
                "--signal=TERM", "--kill-after=10", lifetimeSeconds.ToString(CultureInfo.InvariantCulture),
                "npx", "--yes", PlaywrightPackage(assignment.Image), "run-server", "--port", PlaywrightPort.ToString(CultureInfo.InvariantCulture), "--host", "0.0.0.0",
            ]);
            return (arguments, environment);
        }

        environment = new Dictionary<string, string>
        {
            ["SE_ROUTER_USERNAME"] = SessionSecrets.RouterUser,
            ["SE_ROUTER_PASSWORD"] = SessionSecrets.RouterPassword(secret),
            ["SE_VNC_PASSWORD"] = SessionSecrets.VncPassword(secret),
            // The control plane owns expiry; the server must not end an idle manual session first.
            ["SE_NODE_SESSION_TIMEOUT"] = lifetimeSeconds.ToString(CultureInfo.InvariantCulture),
            ["SE_SESSION_REQUEST_TIMEOUT"] = "30",
            // Only makes the feature available; a test turns it on with "se:downloadsEnabled".
            ["SE_NODE_ENABLE_MANAGED_DOWNLOADS"] = "true",
            ["SE_SCREEN_WIDTH"] = "1366",
            ["SE_SCREEN_HEIGHT"] = "768",
        };
        ApplySettings(assignment.Settings, environment);

        if (_options.Connectivity == ContainerConnectivity.PublishedPort)
        {
            arguments.AddRange(["--publish", $"127.0.0.1::{WebDriverPort}", "--publish", $"127.0.0.1::{ViewerPort}"]);
        }

        foreach (var name in environment.Keys)
        {
            arguments.AddRange(["--env", name]);
        }

        // The container ends itself at expiry even if this agent is no longer running.
        arguments.AddRange(
        [
            "--entrypoint", "timeout", assignment.Image,
            "--signal=TERM", "--kill-after=10", lifetimeSeconds.ToString(CultureInfo.InvariantCulture), "/opt/bin/entry_point.sh",
        ]);
        return (arguments, environment);
    }

    private static void ApplySettings(SessionSettings? settings, Dictionary<string, string> environment)
    {
        if (settings is null)
        {
            return;
        }

        if (settings is { ScreenWidth: { } width, ScreenHeight: { } height })
        {
            environment["SE_SCREEN_WIDTH"] = width.ToString(CultureInfo.InvariantCulture);
            environment["SE_SCREEN_HEIGHT"] = height.ToString(CultureInfo.InvariantCulture);
        }

        if (settings.TimeZone is { } zone)
        {
            environment["TZ"] = zone;
        }

        if (settings.Locale is { } locale)
        {
            // Chromium on Linux takes its language, and so Accept-Language, from this list.
            environment["LANGUAGE"] = locale.Replace('-', '_');
        }

        foreach (var (name, value) in settings.Variables ?? new Dictionary<string, string>())
        {
            environment[name] = value;
        }
    }

    public async Task<RuntimeEndpoints?> GetEndpointsAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        var name = ContainerName(sessionId);
        var engine = await GetEngineLabelAsync(name, cancellationToken).ConfigureAwait(false);
        if (IsPlaywright(engine))
        {
            if (_options.Connectivity == ContainerConnectivity.Network)
            {
                var pw = new Uri($"http://{name}:{PlaywrightPort}/");
                return new RuntimeEndpoints(pw, pw, pw);
            }

            var published = await PublishedAsync(name, PlaywrightPort, cancellationToken).ConfigureAwait(false);
            return published is null ? null : new RuntimeEndpoints(published, published, published);
        }

        if (_options.Connectivity == ContainerConnectivity.Network)
        {
            return new RuntimeEndpoints(new Uri($"http://{name}:{WebDriverPort}/"), new Uri($"http://{name}:{ViewerPort}/"));
        }

        var webDriver = await PublishedAsync(name, WebDriverPort, cancellationToken).ConfigureAwait(false);
        var viewer = await PublishedAsync(name, ViewerPort, cancellationToken).ConfigureAwait(false);
        return webDriver is null || viewer is null ? null : new RuntimeEndpoints(webDriver, viewer);
    }

    public async Task<IReadOnlyList<RuntimeInstance>> ListAsync(CancellationToken cancellationToken)
    {
        var result = await RequireAsync(
            ["ps", "--all", "--filter", $"label=crosslab.node={NodeLabel}", "--format", "{{.Label \"crosslab.session\"}}|{{.State}}|{{.Label \"crosslab.role\"}}"],
            null,
            cancellationToken).ConfigureAwait(false);

        return result.Output
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => line.Split('|'))
            .Where(p => p.Length >= 2 && Guid.TryParse(p[0], out _) && (p.Length < 3 || p[2] != "video"))
            .Select(p => new RuntimeInstance(Guid.Parse(p[0]), p[1] == "running"))
            .ToList();
    }

    public async Task<string> GetLogAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        var result = await docker.RunAsync(["logs", "--tail", "2000", ContainerName(sessionId)], null, cancellationToken).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            return string.Empty;
        }

        var log = result.Output + result.Error;
        return log.Length <= MaxLogChars ? log : log[^MaxLogChars..];
    }

    public async Task<byte[]?> GetVideoAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        var videoName = VideoContainerName(sessionId);
        var inspect = await docker.RunAsync(["inspect", "--format", "{{.Id}}", videoName], null, cancellationToken).ConfigureAwait(false);
        if (!inspect.Succeeded)
        {
            return null;
        }

        // Signal ffmpeg once with SIGINT so it flushes buffered frames and writes the MP4 trailer.
        // Sending SIGTERM via `docker stop` forwards twice through timeout/video.sh, aborting the write.
        await docker.RunAsync(
            ["exec", videoName, "sh", "-c", "pkill -INT ffmpeg || true; while pgrep -x ffmpeg >/dev/null 2>&1; do sleep 0.2; done"],
            null,
            cancellationToken).ConfigureAwait(false);
        await docker.RunAsync(["stop", "--time", "15", videoName], null, cancellationToken).ConfigureAwait(false);

        var tempFile = Path.Combine(Path.GetTempPath(), $"crosslab-video-{sessionId:N}-{Guid.NewGuid():N}.mp4");
        try
        {
            var copy = await docker.RunAsync(["cp", $"{videoName}:/videos/{VideoFileName}", tempFile], null, cancellationToken).ConfigureAwait(false);
            if (!copy.Succeeded || !File.Exists(tempFile))
            {
                return null;
            }

            return await File.ReadAllBytesAsync(tempFile, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    public async Task RemoveAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        var videoName = VideoContainerName(sessionId);
        var removedVideo = await docker.RunAsync(["rm", "--force", "--volumes", videoName], null, cancellationToken).ConfigureAwait(false);
        if (!removedVideo.Succeeded && !removedVideo.Error.Contains("No such container", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Could not remove {videoName}: {removedVideo.Error.Trim()}");
        }

        var name = ContainerName(sessionId);
        var removed = await docker.RunAsync(["rm", "--force", "--volumes", name], null, cancellationToken).ConfigureAwait(false);
        if (!removed.Succeeded && !removed.Error.Contains("No such container", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Could not remove {name}: {removed.Error.Trim()}");
        }

        var network = NetworkName(sessionId);
        if (_options.Connectivity == ContainerConnectivity.Network)
        {
            await docker.RunAsync(["network", "disconnect", "--force", network, Self], null, cancellationToken).ConfigureAwait(false);
        }

        if (EgressProxy is { } proxy)
        {
            await docker.RunAsync(["network", "disconnect", "--force", network, proxy], null, cancellationToken).ConfigureAwait(false);
        }

        await docker.RunAsync(["network", "rm", network], null, cancellationToken).ConfigureAwait(false);
    }

    private async Task StartVideoRecorderAsync(
        SessionAssignment assignment, string videoImage, int lifetimeSeconds, CancellationToken cancellationToken)
    {
        if (!_options.AllowedImagePrefixes.Any(p => videoImage.StartsWith(p, StringComparison.Ordinal))
            || videoImage.EndsWith(":latest", StringComparison.Ordinal))
        {
            LogVideoSkipped(videoImage);
            return;
        }

        await EnsureImageAsync(videoImage, cancellationToken).ConfigureAwait(false);
        var id = assignment.SessionId;
        var environment = new Dictionary<string, string>
        {
            ["DISPLAY_CONTAINER_NAME"] = ContainerName(id),
            ["FILE_NAME"] = VideoFileName,
            ["SE_SCREEN_WIDTH"] = "1366",
            ["SE_SCREEN_HEIGHT"] = "768",
            ["SE_FRAME_RATE"] = "15",
            ["SE_VIDEO_UPLOAD_ENABLED"] = "false",
        };
        List<string> arguments =
        [
            "run", "--detach", "--init",
            "--name", VideoContainerName(id),
            "--network", NetworkName(id),
            .. Labels(id),
            "--label", "crosslab.role=video",
            "--cpus", "1",
            "--memory", "512m",
            "--memory-swap", "512m",
            "--pids-limit", "256",
            "--security-opt", "no-new-privileges",
            "--cap-drop", "ALL",
        ];
        foreach (var name in environment.Keys)
        {
            arguments.AddRange(["--env", name]);
        }

        arguments.AddRange(
        [
            "--entrypoint", "timeout", videoImage,
            "--signal=TERM", "--kill-after=10", lifetimeSeconds.ToString(CultureInfo.InvariantCulture), "/opt/bin/video.sh",
        ]);
        var started = await docker.RunAsync(arguments, environment, cancellationToken).ConfigureAwait(false);
        if (!started.Succeeded)
        {
            LogVideoFailed(id, started.Error.Trim());
        }
    }

    private async Task EnsureImageAsync(string image, CancellationToken cancellationToken)
    {
        if (!(await docker.RunAsync(["image", "inspect", "--format", "{{.Id}}", image], null, cancellationToken).ConfigureAwait(false)).Succeeded)
        {
            LogPulling(image);
            await RequireAsync(["pull", "--quiet", image], null, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<string> GetEngineLabelAsync(string containerName, CancellationToken cancellationToken)
    {
        var result = await docker.RunAsync(
            ["inspect", "--format", "{{index .Config.Labels \"crosslab.engine\"}}", containerName], null, cancellationToken)
            .ConfigureAwait(false);
        return result.Succeeded ? result.Output.Trim() : "selenium";
    }

    /// <summary>
    /// Pins the <c>playwright</c> npm package to the image tag version (e.g. <c>v1.66.0-noble</c> -> <c>playwright@1.66.0</c>)
    /// so <c>npx</c> never downloads a newer release whose bundled browser revisions differ from the image.
    /// </summary>
    internal static string PlaywrightPackage(string image)
    {
        var tagIndex = image.LastIndexOf(':');
        if (tagIndex < 0 || tagIndex == image.Length - 1)
        {
            return "playwright";
        }

        var tag = image[(tagIndex + 1)..];
        if (tag.StartsWith('v'))
        {
            tag = tag[1..];
        }

        var dash = tag.IndexOf('-', StringComparison.Ordinal);
        var version = dash > 0 ? tag[..dash] : tag;
        return Version.TryParse(version, out _) ? $"playwright@{version}" : "playwright";
    }

    private static bool IsPlaywright(string? engine) =>
        string.Equals(engine, "playwright", StringComparison.OrdinalIgnoreCase);

    private static int MajorVersion(string version) =>
        int.TryParse(version.Split('.')[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var major) ? major : 0;

    private string[] Labels(Guid sessionId) =>
    [
        "--label", "crosslab.managed=true",
        "--label", $"crosslab.session={sessionId}",
        "--label", $"crosslab.node={NodeLabel}",
    ];

    private async Task<Uri?> PublishedAsync(string name, int port, CancellationToken cancellationToken)
    {
        var result = await docker.RunAsync(["port", name, $"{port}/tcp"], null, cancellationToken).ConfigureAwait(false);
        var address = result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        return result.Succeeded && address is not null ? new Uri($"http://{address}/") : null;
    }

    private async Task RequireUnlessExistsAsync(List<string> arguments, CancellationToken cancellationToken)
    {
        var result = await docker.RunAsync(arguments, null, cancellationToken).ConfigureAwait(false);
        if (!result.Succeeded && !result.Error.Contains("already exists", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"docker {arguments[0]} failed: {result.Error.Trim()}");
        }
    }

    private async Task<CommandResult> RequireAsync(
        List<string> arguments, IReadOnlyDictionary<string, string>? environment, CancellationToken cancellationToken)
    {
        var result = await docker.RunAsync(arguments, environment, cancellationToken).ConfigureAwait(false);
        return result.Succeeded
            ? result
            : throw new InvalidOperationException($"docker {arguments[0]} failed: {result.Error.Trim()}");
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Pulling browser image {Image}")]
    private partial void LogPulling(string image);

    [LoggerMessage(Level = LogLevel.Error, Message = "Egress filtering needs Docker Engine {Version} or newer; offering no browsers")]
    private partial void LogEngineTooOld(int version);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Video recorder image {Image} is not approved on this node; skipping recording")]
    private partial void LogVideoSkipped(string image);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not start video recorder for session {SessionId}: {Reason}")]
    private partial void LogVideoFailed(Guid sessionId, string reason);
}
