using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using CrossLab.Application.Sessions;
using CrossLab.Contracts;
using CrossLab.Contracts.Nodes;
using CrossLab.Contracts.Sessions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace CrossLab.Api.IntegrationTests;

public sealed class AndroidAppAndEvidenceApiTests : IDisposable
{
    private static readonly byte[] SamplePng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D];
    private static readonly byte[] SampleMp4 = [0x00, 0x00, 0x00, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'i', (byte)'s', (byte)'o', (byte)'m'];

    private readonly CrossLabApiFactory _factory = new();
    private readonly HttpClient _client;

    public AndroidAppAndEvidenceApiTests() => _client = _factory.CreateClient();

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [Fact]
    public async Task Android_app_and_evidence_endpoints_work_and_enforce_validation_and_artifact_download()
    {
        await using var fakeNode = await StartFakeNodeGatewayAsync();
        var node = await RegisterAsync(fakeNode.Url);
        var sessionId = await CreateReadyAndroidAsync(node, "crosslab_demo");

        // Reject shell injection package names before reaching the node.
        using (var badLaunch = await _client.PostAsJsonAsync(
            $"{ApiRoutes.Sessions}/{sessionId}/android/apps/launch",
            new AndroidAppActionRequest("com.crosslab.demo;id")))
        {
            Assert.Equal(HttpStatusCode.BadRequest, badLaunch.StatusCode);
        }

        // Reject non-APK uploads.
        using (var form = new MultipartFormDataContent())
        {
            form.Add(new ByteArrayContent("not-an-apk"u8.ToArray()), "file", "evil.exe");
            using var badUpload = await _client.PostAsync($"{ApiRoutes.Sessions}/{sessionId}/android/apps", form);
            Assert.Equal(HttpStatusCode.BadRequest, badUpload.StatusCode);
        }

        // Reject unknown session.
        using (var missing = await _client.GetAsync(new Uri($"{ApiRoutes.Sessions}/{Guid.NewGuid()}/android/apps/com.crosslab.demo", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        }

        // Upload valid APK bytes.
        var apk = MakeValidApk();
        using (var form = new MultipartFormDataContent())
        {
            form.Add(new ByteArrayContent(apk), "file", "demo.apk");
            using var okUpload = await _client.PostAsync($"{ApiRoutes.Sessions}/{sessionId}/android/apps", form);
            Assert.Equal(HttpStatusCode.OK, okUpload.StatusCode);
            var installed = (await okUpload.Content.ReadFromJsonAsync<AndroidAppInstallResultDto>())!;
            Assert.True(installed.Installed);
            Assert.Equal("com.crosslab.demo", installed.PackageName);
        }

        // Inspect, launch, terminate, uninstall.
        var info = (await _client.GetFromJsonAsync<AndroidAppInfoDto>($"{ApiRoutes.Sessions}/{sessionId}/android/apps/com.crosslab.demo"))!;
        Assert.True(info.Installed);
        Assert.Equal("1.0.0", info.VersionName);

        using (var launch = await _client.PostAsJsonAsync(
            $"{ApiRoutes.Sessions}/{sessionId}/android/apps/launch",
            new AndroidAppActionRequest("com.crosslab.demo", ".MainActivity")))
        {
            Assert.Equal(HttpStatusCode.OK, launch.StatusCode);
        }

        using (var term = await _client.PostAsJsonAsync(
            $"{ApiRoutes.Sessions}/{sessionId}/android/apps/terminate",
            new AndroidAppActionRequest("com.crosslab.demo")))
        {
            Assert.Equal(HttpStatusCode.OK, term.StatusCode);
        }

        using (var uninstall = await _client.DeleteAsync($"{ApiRoutes.Sessions}/{sessionId}/android/apps/com.crosslab.demo"))
        {
            Assert.Equal(HttpStatusCode.OK, uninstall.StatusCode);
        }

        // Capture screenshot, logcat, and recording -> download artifacts with nosniff.
        using var shotRes = await _client.PostAsync($"{ApiRoutes.Sessions}/{sessionId}/screenshots", null);
        Assert.Equal(HttpStatusCode.OK, shotRes.StatusCode);
        var shot = (await shotRes.Content.ReadFromJsonAsync<ArtifactDto>())!;
        Assert.Equal("Screenshot", shot.Kind);

        using var logRes = await _client.PostAsync($"{ApiRoutes.Sessions}/{sessionId}/android/logcat", null);
        Assert.Equal(HttpStatusCode.OK, logRes.StatusCode);
        var log = (await logRes.Content.ReadFromJsonAsync<ArtifactDto>())!;
        Assert.Equal("Logcat", log.Kind);

        using var startRec = await _client.PostAsJsonAsync($"{ApiRoutes.Sessions}/{sessionId}/android/recording/start", new AndroidRecordingStartRequest(30));
        Assert.Equal(HttpStatusCode.OK, startRec.StatusCode);

        using var stopRec = await _client.PostAsync($"{ApiRoutes.Sessions}/{sessionId}/android/recording/stop", null);
        Assert.Equal(HttpStatusCode.OK, stopRec.StatusCode);
        var video = (await stopRec.Content.ReadFromJsonAsync<ArtifactDto>())!;
        Assert.Equal("Video", video.Kind);

        // A recording that fails says why.
        fakeNode.RecordingError = "The recording has no frames.";
        using var failedRec = await _client.PostAsync($"{ApiRoutes.Sessions}/{sessionId}/android/recording/stop", null);
        Assert.Equal(HttpStatusCode.Conflict, failedRec.StatusCode);
        Assert.Contains("no frames", await failedRec.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        // Cross-session artifact isolation: downloading with another session ID returns 404.
        using var wrongDownload = await _client.GetAsync(new Uri($"{ApiRoutes.Sessions}/{Guid.NewGuid()}/artifacts/{log.Id}", UriKind.Relative));
        Assert.Equal(HttpStatusCode.NotFound, wrongDownload.StatusCode);

        // Authorized artifact download includes X-Content-Type-Options: nosniff.
        using var download = await _client.GetAsync(new Uri($"{ApiRoutes.Sessions}/{sessionId}/artifacts/{log.Id}", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal("nosniff", download.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Contains("CrossLabDemo", await download.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        // Browser-only rejection check on Android endpoint using another session is unnecessary since no browser node is registered,
        // and non-empty session key header was asserted inside fake node gateway.
        Assert.True(fakeNode.ReceivedSessionKey);
    }

    [Theory]
    [InlineData(129, "not a valid APK")] // Over ASP.NET's 128 MB form default, within the APK limit.
    [InlineData(201, "at most")]
    public async Task Large_uploads_are_judged_by_the_apk_limit(int megabytes, string expected)
    {
        await using var fakeNode = await StartFakeNodeGatewayAsync();
        var sessionId = await CreateReadyAndroidAsync(await RegisterAsync(fakeNode.Url), "crosslab_demo");
        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(new byte[megabytes * 1024 * 1024]), "file", "big.apk");

        using var response = await _client.PostAsync($"{ApiRoutes.Sessions}/{sessionId}/android/apps", form);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(expected, await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Live_view_tickets_carry_the_holder_s_rights()
    {
        await using var fakeNode = await StartFakeNodeGatewayAsync();
        var sessionId = await CreateReadyAndroidAsync(await RegisterAsync(fakeNode.Url), "crosslab_demo");
        var session = await _client.GetJsonAsync<SessionDto>($"{ApiRoutes.Sessions}/{sessionId}");
        var stream = $"{ApiRoutes.Sessions}/{sessionId}/android/stream";

        var control = await _client.PostAsync(stream.Relative(), null).ReadAsync<AndroidStreamConnectionDto>();
        Assert.Equal("control", control.Mode);
        using var anonymous = _factory.CreateAnonymousClient();
        var forwarded = await anonymous.GetStringAsync(control.Url.TrimStart('/').Relative());
        Assert.Equal("?mode=control&video=h264|1", forwarded);

        // A view ticket cannot be turned into a control ticket, and tickets are bound to their session.
        var (viewer, _) = await _factory.AddMemberAsync("Viewer", [session.ProjectId!.Value]);
        using (viewer)
        {
            var view = await viewer.PostAsync($"{stream}?pngOnly=true".Relative(), null).ReadAsync<AndroidStreamConnectionDto>();
            Assert.Equal("view", view.Mode);
            Assert.Equal("?mode=view&video=png|1", await anonymous.GetStringAsync(view.Url.TrimStart('/').Relative()));
            await anonymous.GetAsync(view.Url.TrimStart('/').Replace("mode=view", "mode=control", StringComparison.Ordinal).Relative())
                .ExpectAsync(HttpStatusCode.Unauthorized);
            await anonymous.GetAsync(view.Url.TrimStart('/').Replace(sessionId.ToString(), Guid.NewGuid().ToString(), StringComparison.Ordinal).Relative())
                .ExpectAsync(HttpStatusCode.Unauthorized);

            // Viewers see the device, but changing it or reading what is on screen needs control.
            Assert.Equal("Pixel", (await viewer.GetJsonAsync<AndroidDeviceInfoDto>($"{ApiRoutes.Sessions}/{sessionId}/android/device")).Model);
            await viewer.PutAsJsonAsync($"{ApiRoutes.Sessions}/{sessionId}/android/device", new AndroidDeviceSettingsRequest(Rotation: 1))
                .ExpectAsync(HttpStatusCode.Forbidden);
            await viewer.GetAsync($"{ApiRoutes.Sessions}/{sessionId}/android/ui".Relative()).ExpectAsync(HttpStatusCode.Forbidden);
        }

        await anonymous.GetAsync($"{stream}?ticket=1.ABC&mode=control".Relative()).ExpectAsync(HttpStatusCode.Unauthorized);
        var (outsider, _) = await _factory.AddOutsiderAsync();
        using (outsider)
        {
            await outsider.PostAsync(stream.Relative(), null).ExpectAsync(HttpStatusCode.NotFound);
        }
    }

    [Fact]
    public async Task Device_changes_are_checked_and_recorded()
    {
        await using var fakeNode = await StartFakeNodeGatewayAsync();
        var sessionId = await CreateReadyAndroidAsync(await RegisterAsync(fakeNode.Url), "crosslab_demo");
        var device = $"{ApiRoutes.Sessions}/{sessionId}/android/device";

        await _client.PutAsJsonAsync(device, new AndroidDeviceSettingsRequest(TimeZone: "UTC; reboot")).ExpectAsync(HttpStatusCode.BadRequest);
        await _client.PutAsJsonAsync(device, new AndroidDeviceSettingsRequest()).ExpectAsync(HttpStatusCode.BadRequest);
        await _client.PutAsJsonAsync(device, new AndroidDeviceSettingsRequest(Rotation: 1, NetworkProfile: "slow-3g", Latitude: 52.5, Longitude: 13.4))
            .ExpectAsync(HttpStatusCode.OK);
        var events = await _client.GetJsonAsync<List<SessionEventDto>>($"{ApiRoutes.Sessions}/{sessionId}/events");
        Assert.Contains(events, e => e.Message == "Device changed: rotation 90°, network slow-3g, location.");

        Assert.StartsWith("<hierarchy", await _client.GetStringAsync($"{ApiRoutes.Sessions}/{sessionId}/android/ui"), StringComparison.Ordinal);
        var saved = await _client.PostAsync($"{ApiRoutes.Sessions}/{sessionId}/android/ui".Relative(), null).ReadAsync<ArtifactDto>();
        Assert.Equal("UiHierarchy", saved.Kind);
    }

    private static byte[] MakeValidApk()
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = zip.CreateEntry("AndroidManifest.xml");
            using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
            writer.Write("manifest");
        }

        return ms.ToArray();
    }

    private async Task<RegisterNodeResponse> RegisterAsync(string gatewayUrl)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, ApiRoutes.RegisterNode)
        {
            Content = JsonContent.Create(new RegisterNodeRequest(
                "android-full-node", "Windows", "X64", "0.1.0", 8, 16_000,
                ["android:ready", "android:avd:crosslab_demo", "android:appium:enabled", "android:appium:server:running"],
                gatewayUrl)),
        };
        request.Headers.Add(CrossLabHeaders.RegistrationToken, CrossLabApiFactory.RegistrationToken);
        using var response = await _client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<RegisterNodeResponse>())!;
    }

    private async Task<Guid> CreateReadyAndroidAsync(RegisterNodeResponse node, string avd)
    {
        using var resp = await _client.PostAsJsonAsync(
            ApiRoutes.Sessions, new CreateSessionRequest("android", "Automated", AvdName: avd));
        resp.EnsureSuccessStatusCode();
        var created = (await resp.Content.ReadFromJsonAsync<CreateSessionResponse>())!;
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<CrossLab.Application.Identity.AccessContext>().UseSystem();
            await scope.ServiceProvider.GetRequiredService<SessionCoordinator>().TickAsync(CancellationToken.None);
        }

        await SyncAsync(node);
        await SyncAsync(node, new SessionReport(
            created.Session.Id,
            SessionPhases.Ready,
            Android: new AndroidSessionInfo(avd, Guid.NewGuid(), "emulator-5554", "appium-demo", "Ready"),
            SystemPort: 8222));
        return created.Session.Id;
    }

    private async Task SyncAsync(RegisterNodeResponse node, params SessionReport[] reports)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, ApiRoutes.NodeSessionSync(node.NodeId))
        {
            Content = JsonContent.Create(new NodeSyncRequest(reports)),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", node.NodeSecret);
        using var response = await _client.SendAsync(request);
        response.EnsureSuccessStatusCode();
    }

    private sealed class FakeNodeGateway(WebApplication app, string url) : IAsyncDisposable
    {
        public string Url { get; } = url;
        public bool ReceivedSessionKey { get; set; }
        public string? RecordingError { get; set; }
        public ValueTask DisposeAsync() => app.DisposeAsync();
    }

    private static async Task<FakeNodeGateway> StartFakeNodeGatewayAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var app = builder.Build();
        FakeNodeGateway? holder = null;

        app.MapGet("sessions/{id:guid}/android/stream", (HttpContext ctx) =>
            Results.Text($"{ctx.Request.QueryString}|{ctx.Request.Headers[GatewayRoutes.SessionKeyHeader].Count}"));
        app.Map("sessions/{id:guid}/android/{**action}", async (Guid id, string? action, HttpContext ctx) =>
        {
            if (string.IsNullOrWhiteSpace(ctx.Request.Headers[GatewayRoutes.SessionKeyHeader]))
            {
                ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }

            holder!.ReceivedSessionKey = true;
            switch (action)
            {
                case "apps/install":
                    await ctx.Response.WriteAsJsonAsync(new AndroidAppInstallResultDto(true, "com.crosslab.demo", "1.0.0", "1", "abc", 100, "APK installed."));
                    break;
                case "apps/launch":
                case "apps/terminate":
                    await ctx.Response.WriteAsJsonAsync(new AndroidAppActionResultDto(true, "com.crosslab.demo", "ok"));
                    break;
                case "apps/com.crosslab.demo" when HttpMethods.IsGet(ctx.Request.Method):
                    await ctx.Response.WriteAsJsonAsync(new AndroidAppInfoDto("com.crosslab.demo", true, "1.0.0", "1", "/data/app/base.apk"));
                    break;
                case "apps/com.crosslab.demo" when HttpMethods.IsDelete(ctx.Request.Method):
                    await ctx.Response.WriteAsJsonAsync(new AndroidAppActionResultDto(true, "com.crosslab.demo", "Uninstalled."));
                    break;
                case "screenshot":
                    ctx.Response.ContentType = "image/png";
                    await ctx.Response.Body.WriteAsync(SamplePng);
                    break;
                case "logcat":
                    ctx.Response.ContentType = "text/plain";
                    await ctx.Response.WriteAsync("2026-12-20 I/CrossLabDemo: MainActivity started\n");
                    break;
                case "recording/start":
                    await ctx.Response.WriteAsJsonAsync(new AndroidRecordingStatusDto(true, "Recording", "rec.mp4", DateTimeOffset.UtcNow));
                    break;
                case "recording/stop" when holder.RecordingError is { } error:
                    ctx.Response.StatusCode = StatusCodes.Status409Conflict;
                    await ctx.Response.WriteAsJsonAsync(new { error });
                    break;
                case "device" when HttpMethods.IsGet(ctx.Request.Method):
                    await ctx.Response.WriteAsJsonAsync(new AndroidDeviceInfoDto(
                        "Pixel", "16", "36", "x86_64", 1080, 2400, 420, 0, false, false, "Etc/UTC", "en-US", 100, null, []));
                    break;
                case "device":
                    await ctx.Response.WriteAsJsonAsync(new AndroidDeviceSettingsResultDto(true, "Device updated."));
                    break;
                case "ui":
                    await ctx.Response.WriteAsync("<hierarchy rotation=\"0\"/>");
                    break;
                case "recording/stop":
                    ctx.Response.ContentType = "video/mp4";
                    await ctx.Response.Body.WriteAsync(SampleMp4);
                    break;
                default:
                    ctx.Response.StatusCode = StatusCodes.Status404NotFound;
                    break;
            }
        });

        await app.StartAsync();
        var address = app.Urls.First();
        holder = new FakeNodeGateway(app, address);
        return holder;
    }
}
