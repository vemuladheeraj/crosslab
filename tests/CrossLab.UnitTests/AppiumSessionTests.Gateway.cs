using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using CrossLab.Contracts.Sessions;
using CrossLab.NodeAgent.Android;
using CrossLab.NodeAgent.Gateway;
using CrossLab.NodeAgent.Sessions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CrossLab.UnitTests;

/// <summary>The node gateway on a real server, in front of a fake Appium server.</summary>
public sealed partial class AppiumSessionTests
{
    [Fact]
    public async Task Gateway_forwards_only_this_sessions_safe_commands()
    {
        await using var gateway = await GatewayHarness.StartAsync();

        using (var noKey = await gateway.SendAsync(HttpMethod.Get, "session/app-session-1/window/rect", key: null))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, noKey.StatusCode);
        }

        using (var wrongKey = await gateway.SendAsync(HttpMethod.Get, "session/app-session-1/window/rect", key: "other"))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, wrongKey.StatusCode);
        }

        foreach (var path in new[]
        {
            "session/app-session-2/window/rect",
            "session",
            "status",
            "session/app-session-1/shutdown",
            "session/app-session-1/appium/capabilities",
            "session/app-session-1/Appium/Device/Install_App",
        })
        {
            using var refused = await gateway.SendAsync(HttpMethod.Get, path);
            Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
        }

        using (var install = await gateway.SendAsync(
            HttpMethod.Post, "session/app-session-1/execute/sync", Json("""{"script":"mobile: installApp","args":[]}""")))
        {
            Assert.Equal(HttpStatusCode.BadRequest, install.StatusCode);
            Assert.Contains("invalid argument", await install.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        Assert.Empty(gateway.Received);

        using var ok = await gateway.SendAsync(
            HttpMethod.Post, "session/app-session-1/execute/sync", Json("""{"script":"mobile: deviceInfo","args":[]}"""));
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal("""POST /session/app-session-1/execute/sync {"script":"mobile: deviceInfo","args":[]}""", Assert.Single(gateway.Received));
    }

    [Fact]
    public async Task Gateway_makes_appium_read_the_body_it_checked()
    {
        await using var gateway = await GatewayHarness.StartAsync();
        var content = Json("""{"script":"mobile: deviceInfo","args":[]}""");
        content.Headers.ContentType = new MediaTypeHeaderValue("application/x-www-form-urlencoded");
        content.Headers.ContentEncoding.Add("gzip");

        using var response = await gateway.SendAsync(
            HttpMethod.Post, "session/app-session-1/execute/sync", content, headers: ("X-HTTP-Method-Override", "DELETE"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var seen = gateway.LastHeaders!;
        Assert.Equal("application/json; charset=utf-8", seen["Content-Type"]);
        Assert.False(seen.ContainsKey("Content-Encoding"));
        Assert.False(seen.ContainsKey("X-HTTP-Method-Override"));
        Assert.False(seen.ContainsKey(GatewayRoutes.SessionKeyHeader));
    }

    [Fact]
    public async Task Gateway_hides_stack_traces_and_host_paths_in_appium_errors()
    {
        await using var gateway = await GatewayHarness.StartAsync();

        using var response = await gateway.SendAsync(HttpMethod.Get, "session/app-session-1/fail");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("no such element", body, StringComparison.Ordinal);
        Assert.DoesNotContain("/opt/", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Gateway_accepts_apks_above_the_servers_default_body_limit()
    {
        await using var gateway = await GatewayHarness.StartAsync();

        using var accepted = await gateway.SendAsync(
            HttpMethod.Post, "apps/install", new ByteArrayContent(new byte[31_000_000]), area: "android");
        using var refused = await gateway.SendAsync(
            HttpMethod.Post, "apps/install", new ByteArrayContent(new byte[GatewayHarness.MaxApkBytes + 1]), area: "android");

        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        Assert.Equal(31_000_000, (await accepted.Content.ReadFromJsonAsync<AndroidAppInstallResultDto>())!.SizeBytes);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, refused.StatusCode);
    }

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    private sealed class GatewayHarness : IAsyncDisposable
    {
        public const int MaxApkBytes = 32_000_000;
        private readonly HttpClient _http = new();
        private readonly Guid _sessionId = Guid.NewGuid();
        private WebApplication _appium = null!;
        private WebApplication _node = null!;
        private EmulatorReadinessHarness _emulators = null!;

        public List<string> Received { get; } = [];

        public Dictionary<string, string>? LastHeaders { get; private set; }

        public static async Task<GatewayHarness> StartAsync()
        {
            var harness = new GatewayHarness();
            harness._appium = Server();
            harness._appium.Map("/{**path}", harness.AnswerAsync);
            await harness._appium.StartAsync();

            var options = Opts(8200, 8210);
            options.MaxApkSizeBytes = MaxApkBytes;
            harness._emulators = new EmulatorReadinessHarness(settings: options);
            var sessions = new TrackingAppiumSessionService([]) { ServerUri = new Uri(harness._appium.Urls.First() + "/") };
            var supervisor = await harness.StartSessionAsync(options, sessions);

            harness._node = Server(services =>
            {
                services.AddHttpForwarder();
                services.AddSingleton(supervisor);
                services.AddSingleton(new SessionSupervisor(null!, null!, NullLogger<SessionSupervisor>.Instance)); // Only the browser routes use it.
                services.AddSingleton<IAppiumSessionService>(sessions);
                services.AddSingleton<IAndroidAppService>(new AcceptingAppService());
                services.AddSingleton<IAndroidEvidenceService>(new NoEvidence());
                services.AddSingleton<IAndroidDeviceControl>(new AndroidDeviceControl(
                    harness._emulators.Environment, harness._emulators.Adb, sessions, null!, Options.Create(options)));
                services.AddSingleton(new AndroidStreamService(
                    harness._emulators.Environment, harness._emulators.Adb, Options.Create(options), NullLogger<AndroidStreamService>.Instance));
                services.AddSingleton(Options.Create(options));
            });
            harness._node.MapSessionGateway();
            await harness._node.StartAsync();
            return harness;
        }

        public async Task<HttpResponseMessage> SendAsync(
            HttpMethod method, string path, HttpContent? content = null, string? key = "runtime-secret",
            string area = "appium", (string Name, string Value)? headers = null)
        {
            using var request = new HttpRequestMessage(method, $"{_node.Urls.First()}/sessions/{_sessionId}/{area}/{path}") { Content = content };
            if (key is not null)
            {
                request.Headers.Add(GatewayRoutes.SessionKeyHeader, key);
            }

            // An early refusal must arrive before the client starts sending a large body.
            request.Headers.ExpectContinue = area == "android";
            if (headers is { } extra)
            {
                request.Headers.Add(extra.Name, extra.Value);
            }

            return await _http.SendAsync(request);
        }

        public async ValueTask DisposeAsync()
        {
            _http.Dispose();
            await _node.DisposeAsync();
            await _appium.DisposeAsync();
            await _emulators.DisposeAsync();
        }

        private static WebApplication Server(Action<IServiceCollection>? configure = null)
        {
            var builder = WebApplication.CreateSlimBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            configure?.Invoke(builder.Services);
            return builder.Build();
        }

        private async Task AnswerAsync(HttpContext context)
        {
            using var reader = new StreamReader(context.Request.Body);
            Received.Add($"{context.Request.Method} {context.Request.Path} {await reader.ReadToEndAsync()}".TrimEnd());
            LastHeaders = context.Request.Headers.ToDictionary(h => h.Key, h => h.Value.ToString(), StringComparer.OrdinalIgnoreCase);
            context.Response.ContentType = "application/json";
            if (context.Request.Path.Value!.EndsWith("/fail", StringComparison.Ordinal))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                await context.Response.WriteAsync(
                    """{"value":{"error":"no such element","message":"See /opt/appium/log","stacktrace":"at /opt/appium/x.js:1"}}""");
                return;
            }

            await context.Response.WriteAsync("""{"value":null}""");
        }

        private async Task<AndroidSessionSupervisor> StartSessionAsync(AndroidOptions options, TrackingAppiumSessionService sessions)
        {
            var emu = _emulators;
            emu.Processes.StateChanged += (_, e) =>
            {
                if (e.Instance.State == EmulatorProcessState.Running)
                {
                    emu.Adb.Devices[EmulatorReadinessHarness.SerialOf(e.Instance)] = FakeDevice.Booted(e.Instance.AvdName);
                }
            };
            var capabilities = new AndroidCapabilities(
                new FakeAndroidDiscovery(), Options.Create(options), NullLogger<AndroidCapabilities>.Instance, emu.Avds);
            await capabilities.RefreshAsync(default);
            var supervisor = new AndroidSessionSupervisor(
                emu.Processes, emu.Readiness, emu.Avds, capabilities, new AndroidResourceReservations(emu.Environment),
                Options.Create(options), emu.Clock, NullLogger<AndroidSessionSupervisor>.Instance, sessions,
                new FakeAppiumServer { IsRunning = true });
            await supervisor.ReconcileAsync(
                [new SessionAssignment(
                    _sessionId, SessionActions.Run, false, "android", string.Empty, "Automated", 2, 2048,
                    Now.AddMinutes(30), "runtime-secret", "Android", AvdName: "crosslab_a")],
                default);
            for (var i = 0; i < 500 && supervisor.FindLiveAppium(_sessionId) is null; i++)
            {
                await Task.Delay(5);
                emu.Clock.Advance(TimeSpan.FromSeconds(1));
            }

            Assert.NotNull(supervisor.FindLiveAppium(_sessionId));
            return supervisor;
        }
    }

    private sealed class AcceptingAppService : IAndroidAppService
    {
        public Task<AndroidAppInstallResultDto> InstallAsync(Guid sessionId, string adbSerial, byte[] apkBytes, CancellationToken cancellationToken) =>
            Task.FromResult(new AndroidAppInstallResultDto(true, "a.b", "1", "1", string.Empty, apkBytes.Length));

        public Task<AndroidAppActionResultDto> LaunchAsync(string adbSerial, string packageName, string? activity, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<AndroidAppActionResultDto> TerminateAsync(string adbSerial, string packageName, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<AndroidAppInfoDto> InspectAsync(string adbSerial, string packageName, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<AndroidAppActionResultDto> UninstallAsync(string adbSerial, string packageName, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public void CleanupSessionTempFiles(Guid sessionId)
        {
        }
    }

    private sealed class NoEvidence : IAndroidEvidenceService
    {
        public Task<byte[]?> CaptureScreenshotAsync(Guid sessionId, string adbSerial, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<byte[]?> CaptureLogcatAsync(string adbSerial, int? maxLines, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<AndroidRecordingStatusDto> StartRecordingAsync(
            Guid sessionId, string adbSerial, int? maxDurationSeconds, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<(byte[]? Mp4Bytes, string? Error)> StopRecordingAsync(Guid sessionId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public AndroidRecordingStatusDto GetRecordingStatus(Guid sessionId) => throw new NotSupportedException();

        public Task CleanupSessionAsync(Guid sessionId, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
