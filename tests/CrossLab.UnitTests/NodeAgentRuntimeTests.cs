using CrossLab.Contracts.Sessions;
using CrossLab.NodeAgent;
using CrossLab.NodeAgent.Runtime;
using CrossLab.NodeAgent.Sessions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CrossLab.UnitTests;

public class NodeAgentRuntimeTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 10, 0, 0, TimeSpan.Zero);

    private static SessionAssignment Assignment(
        Guid id,
        string action = SessionActions.Run,
        bool provisioned = false,
        string image = "selenium/standalone-chrome:1",
        string mode = "Automated",
        string engine = "Selenium",
        bool recordVideo = false) =>
        new(id, action, provisioned, "chrome", image, mode, 1.5, 2048, Now.AddMinutes(10), "runtime-secret", engine, recordVideo);

    private static DockerBrowserRuntime Runtime(
        FakeDocker docker,
        ContainerConnectivity connectivity = ContainerConnectivity.PublishedPort,
        string? egressProxy = null,
        string? videoImage = null,
        bool includePlaywright = false)
    {
        var options = new RuntimeOptions
        {
            Connectivity = connectivity,
            SelfContainer = "agent",
            EgressProxyContainer = egressProxy,
            VideoImage = videoImage,
        };
        options.AllowedImagePrefixes.Add("selenium/standalone-");
        options.AllowedImagePrefixes.Add("selenium/video:");
        options.AllowedImagePrefixes.Add("mcr.microsoft.com/playwright:");
        options.Browsers.Add("chrome");
        if (includePlaywright)
        {
            options.PlaywrightBrowsers.Add("chromium");
        }

        return new DockerBrowserRuntime(
            docker, Options.Create(options), Options.Create(new AgentOptions { NodeName = "n1" }),
            new ManualTimeProvider(Now), NullLogger<DockerBrowserRuntime>.Instance);
    }

    [Fact]
    public void Container_is_hardened_and_keeps_secrets_off_the_command_line()
    {
        var (arguments, environment) = Runtime(new FakeDocker()).BuildRunCommand(Assignment(Guid.NewGuid()), "runtime-secret", 600);
        var line = string.Join(' ', arguments);

        Assert.Contains("--cap-drop ALL", line, StringComparison.Ordinal);
        Assert.Contains("--security-opt no-new-privileges", line, StringComparison.Ordinal);
        Assert.Contains("--memory 2048m", line, StringComparison.Ordinal);
        Assert.Contains("--cpus 1.5", line, StringComparison.Ordinal);
        Assert.Contains("--publish 127.0.0.1::4444", line, StringComparison.Ordinal);
        Assert.DoesNotContain("--privileged", line, StringComparison.Ordinal);
        Assert.DoesNotContain("docker.sock", line, StringComparison.Ordinal);
        Assert.DoesNotContain("--volume", line, StringComparison.Ordinal);
        Assert.DoesNotContain(environment["SE_ROUTER_PASSWORD"], line, StringComparison.Ordinal);
        Assert.DoesNotContain(environment["SE_VNC_PASSWORD"], line, StringComparison.Ordinal);
        Assert.EndsWith("600 /opt/bin/entry_point.sh", line, StringComparison.Ordinal);
    }

    [Fact]
    public void Settings_reach_the_container_and_unsafe_ones_stop_the_start()
    {
        var assignment = Assignment(Guid.NewGuid()) with
        {
            Settings = new SessionSettings(1600, 900, "de-DE", "Europe/Berlin", new Dictionary<string, string> { ["SE_SCREEN_DPI"] = "120" }),
        };
        var (_, environment) = Runtime(new FakeDocker()).BuildRunCommand(assignment, "runtime-secret", 600);
        Assert.Equal(("1600", "900", "de_DE", "Europe/Berlin", "120"), (
            environment["SE_SCREEN_WIDTH"], environment["SE_SCREEN_HEIGHT"], environment["LANGUAGE"], environment["TZ"], environment["SE_SCREEN_DPI"]));

        var unsafeSettings = new SessionSettings(Variables: new Dictionary<string, string> { ["SE_VNC_NO_PASSWORD"] = "1" });
        Assert.Throws<InvalidOperationException>(() =>
            Runtime(new FakeDocker()).BuildRunCommand(assignment with { Settings = unsafeSettings }, "runtime-secret", 600));
    }

    [Fact]
    public void Containerised_agent_publishes_no_ports()
    {
        var (arguments, _) = Runtime(new FakeDocker(), ContainerConnectivity.Network)
            .BuildRunCommand(Assignment(Guid.NewGuid()), "runtime-secret", 600);

        Assert.DoesNotContain("--publish", arguments);
    }

    [Fact]
    public async Task With_an_egress_proxy_the_session_network_has_no_route_out()
    {
        var docker = new FakeDocker();
        var runtime = Runtime(docker, ContainerConnectivity.Network, "proxy");
        var id = Guid.NewGuid();

        await runtime.StartAsync(Assignment(id), CancellationToken.None);
        await runtime.RemoveAsync(id, CancellationToken.None);

        var commands = docker.Commands.Select(c => string.Join(' ', c)).ToList();
        var network = DockerBrowserRuntime.NetworkName(id);
        Assert.Contains(commands, c => c.StartsWith("network create", StringComparison.Ordinal) && c.Contains("--internal", StringComparison.Ordinal));
        Assert.Contains(commands, c => c.Contains("gateway_mode_ipv4=isolated", StringComparison.Ordinal));
        Assert.Contains($"network connect --alias egress-proxy {network} proxy", commands);
        Assert.Contains(commands, c => c.Contains("--env https_proxy=http://egress-proxy:3128", StringComparison.Ordinal));
        Assert.Contains($"network disconnect --force {network} proxy", commands);
    }

    [Theory]
    [InlineData("linux 29.1.0", true)]
    [InlineData("linux 27.5.1", false)]
    [InlineData("linux", false)]
    public async Task Filtering_needs_an_engine_that_can_isolate_the_network(string server, bool available)
    {
        var docker = new FakeDocker { Result = new CommandResult(0, server, string.Empty) };

        var capabilities = await Runtime(docker, ContainerConnectivity.Network, "proxy").DiscoverAsync(CancellationToken.None);

        Assert.Equal(available, capabilities.Count > 0);
    }

    [Fact]
    public async Task Without_an_egress_proxy_nothing_is_proxied()
    {
        var docker = new FakeDocker();

        await Runtime(docker, ContainerConnectivity.Network).StartAsync(Assignment(Guid.NewGuid()), CancellationToken.None);

        var commands = string.Join('\n', docker.Commands.Select(c => string.Join(' ', c)));
        Assert.DoesNotContain("--internal", commands, StringComparison.Ordinal);
        Assert.DoesNotContain("_proxy", commands, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("alpine:3")]
    [InlineData("selenium/standalone-chrome:latest")]
    public async Task Unapproved_images_are_never_run(string image)
    {
        var docker = new FakeDocker();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => Runtime(docker).StartAsync(Assignment(Guid.NewGuid(), image: image), CancellationToken.None));
        Assert.Empty(docker.Commands);
    }

    [Fact]
    public async Task Start_tolerates_a_network_left_by_an_earlier_attempt()
    {
        var docker = new FakeDocker { NetworkExists = true };

        await Runtime(docker).StartAsync(Assignment(Guid.NewGuid()), CancellationToken.None);

        Assert.Contains(docker.Commands, c => c[0] == "run");
    }

    [Theory]
    [InlineData(0, "linux", true)]
    [InlineData(0, "windows", false)]
    [InlineData(1, "", false)]
    public async Task Capabilities_need_a_linux_docker_engine(int exitCode, string os, bool available)
    {
        var docker = new FakeDocker { Result = new CommandResult(exitCode, os, string.Empty) };

        var capabilities = await Runtime(docker).DiscoverAsync(CancellationToken.None);

        Assert.Equal(available ? ["docker", "session-settings", "browser:chrome"] : [], capabilities);
    }

    [Fact]
    public async Task Supervisor_provisions_once_and_reports_ready()
    {
        var runtime = new FakeRuntime();
        using var supervisor = new SessionSupervisor(runtime, new FakeProbe(), NullLogger<SessionSupervisor>.Instance);
        var id = Guid.NewGuid();

        await supervisor.ReconcileAsync([Assignment(id, mode: "Manual")], CancellationToken.None);
        await supervisor.WaitForProvisioningAsync();
        await supervisor.ReconcileAsync([Assignment(id, mode: "Manual")], CancellationToken.None);

        Assert.Equal(1, runtime.Starts);
        var reports = supervisor.TakeReports(10);
        Assert.Equal([SessionPhases.Starting, SessionPhases.Ready], reports.Select(r => r.Phase));
        Assert.Equal("driver-1", reports[1].WebDriverSessionId);
    }

    [Fact]
    public async Task Supervisor_reports_startup_errors()
    {
        var runtime = new FakeRuntime { FailStart = true };
        using var supervisor = new SessionSupervisor(runtime, new FakeProbe(), NullLogger<SessionSupervisor>.Instance);

        await supervisor.ReconcileAsync([Assignment(Guid.NewGuid())], CancellationToken.None);
        await supervisor.WaitForProvisioningAsync();

        var failure = supervisor.TakeReports(10)[^1];
        Assert.Equal(SessionPhases.Failed, failure.Phase);
        Assert.Equal("no image", failure.Message);
    }

    [Fact]
    public async Task Supervisor_reports_a_ready_browser_that_disappeared()
    {
        using var supervisor = new SessionSupervisor(new FakeRuntime(), new FakeProbe(), NullLogger<SessionSupervisor>.Instance);

        await supervisor.ReconcileAsync([Assignment(Guid.NewGuid(), provisioned: true)], CancellationToken.None);

        Assert.Equal(SessionPhases.Failed, Assert.Single(supervisor.TakeReports(10)).Phase);
    }

    [Fact]
    public async Task Supervisor_removes_stopped_sessions_and_orphans()
    {
        var runtime = new FakeRuntime();
        var stopped = Guid.NewGuid();
        var orphan = Guid.NewGuid();
        runtime.Containers[stopped] = true;
        runtime.Containers[orphan] = true;
        using var supervisor = new SessionSupervisor(runtime, new FakeProbe(), NullLogger<SessionSupervisor>.Instance);

        await supervisor.ReconcileAsync([Assignment(stopped, SessionActions.Remove)], CancellationToken.None);

        Assert.Empty(runtime.Containers);
        var report = Assert.Single(supervisor.TakeReports(10));
        Assert.Equal((stopped, SessionPhases.Removed, "log"), (report.SessionId, report.Phase, report.ContainerLog));
    }

    [Fact]
    public void Playwright_container_runs_server_with_hardening_and_port_3000()
    {
        var assignment = Assignment(Guid.NewGuid(), image: "mcr.microsoft.com/playwright:v1.66.0-noble", engine: "Playwright");
        var (arguments, _) = Runtime(new FakeDocker()).BuildRunCommand(assignment, "runtime-secret", 600);
        var line = string.Join(' ', arguments);

        Assert.Contains("--cap-drop ALL", line, StringComparison.Ordinal);
        Assert.Contains("--security-opt no-new-privileges", line, StringComparison.Ordinal);
        Assert.Contains("--label crosslab.engine=playwright", line, StringComparison.Ordinal);
        Assert.Contains("--publish 127.0.0.1::3000", line, StringComparison.Ordinal);
        Assert.EndsWith("npx --yes playwright@1.66.0 run-server --port 3000 --host 0.0.0.0", line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Video_sidecar_starts_when_requested_and_is_removed_on_cleanup()
    {
        var docker = new FakeDocker();
        var runtime = Runtime(docker, ContainerConnectivity.Network, videoImage: "selenium/video:ffmpeg-9.0.3-20261212");
        var id = Guid.NewGuid();

        await runtime.StartAsync(Assignment(id, recordVideo: true), CancellationToken.None);
        await runtime.RemoveAsync(id, CancellationToken.None);

        var commands = docker.Commands.Select(c => string.Join(' ', c)).ToList();
        Assert.Contains(commands, c => c.Contains($"--name {DockerBrowserRuntime.VideoContainerName(id)}", StringComparison.Ordinal)
            && c.Contains("crosslab.role=video", StringComparison.Ordinal));
        Assert.Contains(commands, c => c.StartsWith($"rm --force --volumes {DockerBrowserRuntime.VideoContainerName(id)}", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Discover_reports_playwright_and_video_capabilities()
    {
        var docker = new FakeDocker { Result = new CommandResult(0, "linux 29.1.0", string.Empty) };
        var capabilities = await Runtime(
            docker, videoImage: "selenium/video:ffmpeg-9.0.3-20261212", includePlaywright: true)
            .DiscoverAsync(CancellationToken.None);

        Assert.Equal(["docker", "session-settings", "browser:chrome", "playwright:chromium", "video"], capabilities);
    }

    [Fact]
    public async Task List_excludes_video_sidecars_and_keeps_browser_containers()
    {
        var browserWithRole = Guid.NewGuid();
        var legacyBrowser = Guid.NewGuid();
        var videoSidecar = Guid.NewGuid();
        var docker = new FakeDocker
        {
            Result = new CommandResult(
                0,
                $"{browserWithRole}|running|browser\n{legacyBrowser}|running|\n{videoSidecar}|running|video\n",
                string.Empty),
        };

        var instances = await Runtime(docker).ListAsync(CancellationToken.None);

        var command = string.Join(' ', Assert.Single(docker.Commands));
        Assert.DoesNotContain("!=", command, StringComparison.Ordinal);
        Assert.Equal([browserWithRole, legacyBrowser], instances.Select(i => i.SessionId));
    }

    [Fact]
    public async Task Supervisor_uploads_video_and_uses_playwright_probe()
    {
        var runtime = new FakeRuntime { VideoBytes = [1, 2, 3, 4] };
        var probe = new FakeProbe();
        using var supervisor = new SessionSupervisor(runtime, probe, NullLogger<SessionSupervisor>.Instance);
        var uploaded = new List<(Guid SessionId, string Kind, byte[] Bytes)>();
        supervisor.ArtifactUploader = (sid, kind, bytes, _, _) =>
        {
            uploaded.Add((sid, kind, bytes));
            return Task.CompletedTask;
        };

        var pwId = Guid.NewGuid();
        await supervisor.ReconcileAsync([Assignment(pwId, engine: "Playwright")], CancellationToken.None);
        await supervisor.WaitForProvisioningAsync();
        Assert.Equal(1, probe.PlaywrightWaits);

        await supervisor.ReconcileAsync([Assignment(pwId, SessionActions.Remove)], CancellationToken.None);
        var item = Assert.Single(uploaded);
        Assert.Equal(pwId, item.SessionId);
        Assert.Equal("Video", item.Kind);
        Assert.Equal([1, 2, 3, 4], item.Bytes);
    }

    private sealed class FakeDocker : IDockerCli
    {
        public List<IReadOnlyList<string>> Commands { get; } = [];

        public CommandResult Result { get; init; } = new(0, string.Empty, string.Empty);

        public bool NetworkExists { get; init; }

        public Task<CommandResult> RunAsync(
            IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string>? environment, CancellationToken cancellationToken)
        {
            Commands.Add(arguments);
            return Task.FromResult(NetworkExists && arguments[0] == "network"
                ? new CommandResult(1, string.Empty, "network with name x already exists")
                : Result);
        }
    }

    private sealed class FakeRuntime : IBrowserRuntime
    {
        public Dictionary<Guid, bool> Containers { get; } = [];

        public bool FailStart { get; init; }

        public int Starts { get; private set; }

        public byte[]? VideoBytes { get; init; }

        public Task<IReadOnlyList<string>> DiscoverAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<string>>(["docker"]);

        public Task StartAsync(SessionAssignment assignment, CancellationToken cancellationToken)
        {
            Starts++;
            if (FailStart)
            {
                throw new InvalidOperationException("no image");
            }

            Containers[assignment.SessionId] = true;
            return Task.CompletedTask;
        }

        public Task<RuntimeEndpoints?> GetEndpointsAsync(Guid sessionId, CancellationToken cancellationToken) =>
            Task.FromResult<RuntimeEndpoints?>(new RuntimeEndpoints(new Uri("http://c:4444/"), new Uri("http://c:7900/")));

        public Task<IReadOnlyList<RuntimeInstance>> ListAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<RuntimeInstance>>(Containers.Select(c => new RuntimeInstance(c.Key, c.Value)).ToList());

        public Task<string> GetLogAsync(Guid sessionId, CancellationToken cancellationToken) => Task.FromResult("log");

        public Task<byte[]?> GetVideoAsync(Guid sessionId, CancellationToken cancellationToken) => Task.FromResult(VideoBytes);

        public Task RemoveAsync(Guid sessionId, CancellationToken cancellationToken)
        {
            Containers.Remove(sessionId);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeProbe : IBrowserProbe
    {
        public int PlaywrightWaits { get; private set; }

        public Task WaitUntilReadyAsync(RuntimeEndpoints endpoints, string runtimeSecret, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task WaitUntilPlaywrightReadyAsync(RuntimeEndpoints endpoints, CancellationToken cancellationToken)
        {
            PlaywrightWaits++;
            return Task.CompletedTask;
        }

        public Task<string> OpenBrowserAsync(
            RuntimeEndpoints endpoints, string runtimeSecret, SessionAssignment assignment, CancellationToken cancellationToken) =>
            Task.FromResult("driver-1");
    }
}
