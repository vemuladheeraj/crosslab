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
    private const int MaxLogChars = 200_000;
    private const int MinimumFilteringEngine = 28;
    private const string EgressProxyAlias = "egress-proxy";
    private const string EgressProxyUrl = "http://egress-proxy:3128";

    private readonly RuntimeOptions _options = options.Value;

    private string NodeLabel =>
        string.IsNullOrWhiteSpace(agent.Value.NodeName) ? Environment.MachineName : agent.Value.NodeName.Trim();

    private string Self => string.IsNullOrWhiteSpace(_options.SelfContainer) ? Environment.MachineName : _options.SelfContainer;

    private string? EgressProxy => string.IsNullOrWhiteSpace(_options.EgressProxyContainer) ? null : _options.EgressProxyContainer;

    public static string ContainerName(Guid sessionId) => $"crosslab-session-{sessionId:N}";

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

        return ["docker", .. _options.Browsers.Select(b => $"browser:{b.ToLowerInvariant()}")];
    }

    public async Task StartAsync(SessionAssignment assignment, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(assignment);
        if (!_options.AllowedImagePrefixes.Any(p => assignment.Image.StartsWith(p, StringComparison.Ordinal))
            || assignment.Image.EndsWith(":latest", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Image '{assignment.Image}' is not approved on this node.");
        }

        var secret = assignment.RuntimeSecret ?? throw new InvalidOperationException("The session has no runtime secret.");
        var lifetime = (int)Math.Ceiling((assignment.ExpiresAt - clock.GetUtcNow()).TotalSeconds);
        if (lifetime <= 0)
        {
            throw new InvalidOperationException("The session has already expired.");
        }

        if (!(await docker.RunAsync(["image", "inspect", "--format", "{{.Id}}", assignment.Image], null, cancellationToken).ConfigureAwait(false)).Succeeded)
        {
            LogPulling(assignment.Image);
            await RequireAsync(["pull", "--quiet", assignment.Image], null, cancellationToken).ConfigureAwait(false);
        }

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
    }

    internal (List<string> Arguments, Dictionary<string, string> Environment) BuildRunCommand(
        SessionAssignment assignment, string secret, int lifetimeSeconds)
    {
        var id = assignment.SessionId;
        var environment = new Dictionary<string, string>
        {
            ["SE_ROUTER_USERNAME"] = SessionSecrets.RouterUser,
            ["SE_ROUTER_PASSWORD"] = SessionSecrets.RouterPassword(secret),
            ["SE_VNC_PASSWORD"] = SessionSecrets.VncPassword(secret),
            // The control plane owns expiry; the server must not end an idle manual session first.
            ["SE_NODE_SESSION_TIMEOUT"] = lifetimeSeconds.ToString(CultureInfo.InvariantCulture),
            ["SE_SESSION_REQUEST_TIMEOUT"] = "30",
            ["SE_SCREEN_WIDTH"] = "1366",
            ["SE_SCREEN_HEIGHT"] = "768",
        };

        var memory = $"{assignment.MemoryMb}m";
        List<string> arguments =
        [
            "run", "--detach", "--init",
            "--name", ContainerName(id),
            "--network", NetworkName(id),
            .. Labels(id),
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

    public async Task<RuntimeEndpoints?> GetEndpointsAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        var name = ContainerName(sessionId);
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
            ["ps", "--all", "--filter", $"label=crosslab.node={NodeLabel}", "--format", "{{.Label \"crosslab.session\"}}|{{.State}}"],
            null,
            cancellationToken).ConfigureAwait(false);

        return result.Output
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => line.Split('|'))
            .Where(p => p.Length == 2 && Guid.TryParse(p[0], out _))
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

    public async Task RemoveAsync(Guid sessionId, CancellationToken cancellationToken)
    {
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
}
