using System.Net;
using System.Net.Http.Json;
using System.Threading.Channels;
using CrossLab.Contracts.Sessions;
using CrossLab.NodeAgent;
using CrossLab.NodeAgent.Android;
using CrossLab.NodeAgent.ControlPlane;
using CrossLab.NodeAgent.Runtime;
using CrossLab.NodeAgent.Sessions;
using CrossLab.NodeAgent.State;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CrossLab.UnitTests;

public sealed class SessionSyncWorkerTests
{
    [Fact]
    public async Task Browser_sessions_run_next_to_android_even_if_android_fails()
    {
        await using var harness = new EmulatorReadinessHarness();
        var emulators = new BrokenEmulators();
        var options = harness.Settings;
        var androidCapabilities = new AndroidCapabilities(
            new NoDiscovery(), options, NullLogger<AndroidCapabilities>.Instance, harness.Avds);
        var android = new AndroidSessionSupervisor(
            emulators, harness.Readiness, harness.Avds, androidCapabilities,
            new AndroidResourceReservations(harness.Environment), options, harness.Clock,
            NullLogger<AndroidSessionSupervisor>.Instance);
        var runtime = new RecordingRuntime();
        using var browsers = new SessionSupervisor(runtime, new ReadyProbe(), NullLogger<SessionSupervisor>.Instance);

        var browser = Assignment("chrome", "Selenium");
        using var handler = new ControlPlane([Assignment("android", "Android"), browser]);
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://control-plane/") };
        using var worker = new SessionSyncWorker(
            new ControlPlaneClient(http),
            new AgentIdentity { Current = new AgentState(Guid.NewGuid(), "secret", new Uri("http://control-plane/")) },
            new RuntimeCapabilities(runtime), browsers, android, androidCapabilities,
            Options.Create(new RuntimeOptions()), TimeProvider.System, NullLogger<SessionSyncWorker>.Instance);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await worker.StartAsync(timeout.Token);
        var started = await runtime.Started.Reader.ReadAsync(timeout.Token);
        await worker.StopAsync(timeout.Token);

        // Only the browser session reached Docker, and the Android fault did not stop it.
        Assert.Equal(browser.SessionId, started);
        Assert.True(emulators.Recoveries > 0);
        Assert.False(runtime.Started.Reader.TryRead(out _));
    }

    private static SessionAssignment Assignment(string browser, string engine) => new(
        Guid.NewGuid(), SessionActions.Run, false, browser, "selenium/standalone-chrome:1", "Automated", 2, 2048,
        DateTimeOffset.UtcNow.AddMinutes(30), "secret", engine, AvdName: engine == "Android" ? "crosslab_a" : null);

    private sealed class ControlPlane(IReadOnlyList<SessionAssignment> sessions) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new NodeSyncResponse(sessions, 1)) });
    }

    private sealed class NoDiscovery : IAndroidHostDiscovery
    {
        public Task<AndroidHostReport> DiscoverAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class BrokenEmulators : IEmulatorProcessService
    {
        public event EventHandler<EmulatorStateChangedEventArgs>? StateChanged
        {
            add { }
            remove { }
        }

        public int Recoveries { get; private set; }

        public Task<EmulatorStartResult> StartAsync(EmulatorLaunchOptions options, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<EmulatorStopResult> StopAsync(Guid instanceId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public EmulatorInstance? Find(Guid instanceId) => null;

        public IReadOnlyList<EmulatorInstance> List() => [];

        public Task<IReadOnlyList<EmulatorRecoveryResult>> RecoverOrphansAsync(CancellationToken cancellationToken)
        {
            Recoveries++;
            throw new IOException("The emulator records cannot be read.");
        }
    }

    private sealed class ReadyProbe : IBrowserProbe
    {
        public Task WaitUntilReadyAsync(RuntimeEndpoints endpoints, string runtimeSecret, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task WaitUntilPlaywrightReadyAsync(RuntimeEndpoints endpoints, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task<string> OpenBrowserAsync(
            RuntimeEndpoints endpoints, string runtimeSecret, SessionAssignment assignment, CancellationToken cancellationToken) =>
            Task.FromResult("wd");
    }

    internal sealed class RecordingRuntime : IBrowserRuntime
    {
        private readonly List<Guid> _running = [];

        public Channel<Guid> Started { get; } = Channel.CreateUnbounded<Guid>();

        public Task<IReadOnlyList<string>> DiscoverAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<string>>(["docker"]);

        public Task StartAsync(SessionAssignment assignment, CancellationToken cancellationToken)
        {
            lock (_running)
            {
                _running.Add(assignment.SessionId);
            }

            Started.Writer.TryWrite(assignment.SessionId);
            return Task.CompletedTask;
        }

        public Task<RuntimeEndpoints?> GetEndpointsAsync(Guid sessionId, CancellationToken cancellationToken) =>
            Task.FromResult<RuntimeEndpoints?>(new RuntimeEndpoints(new Uri("http://c:4444/"), new Uri("http://c:7900/")));

        public Task<IReadOnlyList<RuntimeInstance>> ListAsync(CancellationToken cancellationToken)
        {
            lock (_running)
            {
                return Task.FromResult<IReadOnlyList<RuntimeInstance>>([.. _running.Select(id => new RuntimeInstance(id, true))]);
            }
        }

        public Task<string> GetLogAsync(Guid sessionId, CancellationToken cancellationToken) => Task.FromResult("log");

        public Task RemoveAsync(Guid sessionId, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
