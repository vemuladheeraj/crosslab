using System.Net;
using System.Net.Http.Json;
using CrossLab.Contracts;
using CrossLab.Contracts.Nodes;
using CrossLab.NodeAgent;
using CrossLab.NodeAgent.ControlPlane;
using CrossLab.NodeAgent.Host;
using CrossLab.NodeAgent.Runtime;
using CrossLab.NodeAgent.State;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CrossLab.UnitTests;

public sealed class AgentIdentityTests : IDisposable
{
    private static readonly Uri Url = new("http://control-plane/");
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"crosslab-agent-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public async Task Saved_secret_is_readable_again_and_not_stored_in_plain_text_on_windows()
    {
        var store = Store();
        await store.SaveAsync(new AgentState(Guid.NewGuid(), "top-secret", Url), CancellationToken.None);

        Assert.Equal("top-secret", (await store.LoadAsync(CancellationToken.None))!.NodeSecret);
        if (OperatingSystem.IsWindows())
        {
            Assert.DoesNotContain("top-secret", await File.ReadAllTextAsync(store.FilePath), StringComparison.Ordinal);
        }
        else
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(store.FilePath));
        }
    }

    [Fact]
    public async Task File_from_an_earlier_version_is_still_read_and_a_damaged_one_ignored()
    {
        var store = Store();
        Directory.CreateDirectory(_directory);
        var id = Guid.NewGuid();
        await File.WriteAllTextAsync(store.FilePath, $$"""{"nodeId":"{{id}}","nodeSecret":"plain","controlPlaneUrl":"{{Url}}"}""");
        Assert.Equal(new AgentState(id, "plain", Url), await store.LoadAsync(CancellationToken.None));

        await File.WriteAllTextAsync(store.FilePath, "{ not json");
        Assert.Null(await store.LoadAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Agent_replaces_its_secret_when_asked()
    {
        var store = Store();
        var id = Guid.NewGuid();
        await store.SaveAsync(new AgentState(id, "old", Url), CancellationToken.None);
        using var handler = new Server(request =>
            request.RequestUri!.AbsolutePath.EndsWith("/secret", StringComparison.Ordinal)
                ? Json(new RotateNodeSecretResponse("new"))
                : Json(new NodeHeartbeatResponse("Online", 1, RotateSecret: request.Headers.Authorization!.Parameter == "old")));

        await RunUntilAsync(store, handler, () => handler.Secrets.Contains("new"));

        Assert.Equal("new", (await store.LoadAsync(CancellationToken.None))!.NodeSecret);
    }

    [Fact]
    public async Task Rejected_agent_keeps_its_identity_until_a_new_registration_succeeds()
    {
        var store = Store();
        var id = Guid.NewGuid();
        await store.SaveAsync(new AgentState(id, "saved", Url), CancellationToken.None);
        var heartbeats = 0;
        using var handler = new Server(request =>
            request.RequestUri!.AbsolutePath == "/" + ApiRoutes.RegisterNode ? new HttpResponseMessage(HttpStatusCode.Unauthorized)
            : ++heartbeats == 1 ? new HttpResponseMessage(HttpStatusCode.NotFound)
            : Json(new NodeHeartbeatResponse("Online", 1)));

        // The pairing code is used up, so registering fails; the control plane comes back and knows the node again.
        await RunUntilAsync(store, handler, () => heartbeats >= 2);

        Assert.Equal(new AgentState(id, "saved", Url), await store.LoadAsync(CancellationToken.None));
    }

    [Fact]
    public void Usage_is_read_from_proc_files()
    {
        Assert.Equal((850L, 1000L), HostUsage.ParseCpuTimes(["cpu  100 0 50 800 50 0 0 0 0 0", "cpu0 1 2 3 4"]));
        Assert.Null(HostUsage.ParseCpuTimes([]));
        Assert.Equal(1536, HostUsage.ParseMemoryUsedMb(["MemTotal:        2097152 kB", "MemFree: 1 kB", "MemAvailable:     524288 kB"]));
        Assert.Null(HostUsage.ParseMemoryUsedMb(["MemTotal: 5 kB"]));
    }

    [Fact]
    public void This_machine_reports_memory_and_disk()
    {
        Assert.True(HostUsage.MemoryUsedMb() > 0);
        Assert.True(new HostUsage(Store()).DiskFreeMb() > 0);
    }

    private AgentStateStore Store() => new(Options.Create(new AgentOptions { StateDirectory = _directory }));

    private static HttpResponseMessage Json<T>(T body) => new(HttpStatusCode.OK) { Content = JsonContent.Create(body) };

    private static async Task RunUntilAsync(AgentStateStore store, Server server, Func<bool> done)
    {
        var options = Options.Create(new AgentOptions { ControlPlaneUrl = Url, RegistrationToken = "used-code", MaxRetryDelaySeconds = 1 });
        using var http = new HttpClient(server, disposeHandler: false) { BaseAddress = Url };
        var host = new HostInfoProvider(options, Options.Create(new GatewayOptions()), new RuntimeCapabilities(new SessionSyncWorkerTests.RecordingRuntime()), new HostUsage(store));
        using var worker = new AgentWorker(
            new ControlPlaneClient(http), store, host, new AgentIdentity(), options, NullLogger<AgentWorker>.Instance);
        await worker.StartAsync(CancellationToken.None);
        for (var i = 0; i < 200 && !done(); i++)
        {
            await Task.Delay(50);
        }

        await worker.StopAsync(CancellationToken.None);
        Assert.True(done());
    }

    private sealed class Server(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<string?> Secrets { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Secrets.Add(request.Headers.Authorization?.Parameter);
            return Task.FromResult(answer(request));
        }
    }
}
