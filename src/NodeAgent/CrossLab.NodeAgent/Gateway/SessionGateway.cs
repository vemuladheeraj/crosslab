using System.Net;
using System.Security.Cryptography;
using System.Text;
using CrossLab.Contracts.Sessions;
using CrossLab.NodeAgent.Android;
using CrossLab.NodeAgent.Runtime;
using CrossLab.NodeAgent.Sessions;
using Microsoft.AspNetCore.Http.Features;
using Yarp.ReverseProxy.Forwarder;

namespace CrossLab.NodeAgent.Gateway;

/// <summary>
/// The only way into a browser container from outside this machine. Every request must carry the
/// session's runtime secret, which only the control plane has.
/// </summary>
internal static class SessionGateway
{
    private static readonly HttpMessageInvoker Client = new(new SocketsHttpHandler
    {
        UseProxy = false,
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.None,
        UseCookies = false,
        ConnectTimeout = TimeSpan.FromSeconds(10),
    });

    private static readonly ForwarderRequestConfig RequestConfig = new() { ActivityTimeout = TimeSpan.FromMinutes(6) };

    public static IEndpointRouteBuilder MapSessionGateway(this IEndpointRouteBuilder app)
    {
        app.Map("sessions/{id:guid}/wd/{**path}", ForwardWebDriverAsync);
        app.MapGet("sessions/{id:guid}/vnc", ForwardViewerAsync);
        app.MapGet("sessions/{id:guid}/pw", ForwardPlaywrightAsync);
        app.Map("sessions/{id:guid}/appium/{**path}", ForwardAppiumAsync);
        app.MapGet("sessions/{id:guid}/android/stream", StreamAndroidAsync);
        app.Map("sessions/{id:guid}/android/{**action}", HandleAndroidAsync);
        return app;
    }

    private static async Task StreamAndroidAsync(
        Guid id, HttpContext context, AndroidSessionSupervisor android, AndroidStreamService streams)
    {
        if (AuthorizeAndroid(id, context, android) is not { } live)
        {
            return;
        }

        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        if (!streams.TryAddViewer(id))
        {
            context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
            return;
        }

        try
        {
            using var socket = await context.WebSockets.AcceptWebSocketAsync();
            var request = new AndroidStreamRequest(
                CanControl: context.Request.Query["mode"] == "control",
                PngOnly: context.Request.Query["video"] == "png");
            await streams.RunAsync(socket, live, request, () => android.FindLiveSession(id) is not null, context.RequestAborted);
        }
        finally
        {
            streams.RemoveViewer(id);
        }
    }

    private static LiveAndroidSession? AuthorizeAndroid(Guid id, HttpContext context, AndroidSessionSupervisor android)
    {
        var presented = context.Request.Headers[GatewayRoutes.SessionKeyHeader].ToString();
        var live = android.FindLiveSession(id);
        if (live is null || !CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(presented), Encoding.UTF8.GetBytes(live.RuntimeSecret)))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return null;
        }

        return live;
    }

    private static async Task HandleAndroidAsync(
        Guid id,
        string? action,
        HttpContext context,
        AndroidSessionSupervisor android,
        IAndroidAppService apps,
        IAndroidEvidenceService evidence,
        IAndroidDeviceControl devices,
        Microsoft.Extensions.Options.IOptions<AndroidOptions> options)
    {
        if (AuthorizeAndroid(id, context, android) is not { } live)
        {
            return;
        }

        var segments = (action ?? string.Empty).Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0 || segments.Any(s => s is "." or ".."))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        var method = context.Request.Method;
        var ct = context.RequestAborted;

        if (segments.Length == 2 && segments[0] == "apps" && segments[1] == "install" && HttpMethods.IsPost(method))
        {
            var maxBytes = options.Value.MaxApkSizeBytes;
            if (context.Request.ContentLength is > 0 && context.Request.ContentLength.Value > maxBytes)
            {
                context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
                await context.Response.WriteAsJsonAsync(
                    new AndroidAppInstallResultDto(false, null, null, null, string.Empty, context.Request.ContentLength.Value, $"The APK exceeds the maximum allowed size of {maxBytes} bytes."),
                    ct);
                return;
            }

            // Kestrel's default of 30 MB is smaller than many APKs; the configured limit is enforced while reading.
            if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } bodySize)
            {
                bodySize.MaxRequestBodySize = null;
            }

            var bytes = await ReadBoundedBytesAsync(context.Request.Body, maxBytes, ct);
            if (bytes is null)
            {
                context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
                await context.Response.WriteAsJsonAsync(
                    new AndroidAppInstallResultDto(false, null, null, null, string.Empty, maxBytes + 1, $"The APK exceeds the maximum allowed size of {maxBytes} bytes."),
                    ct);
                return;
            }

            var installed = await apps.InstallAsync(id, live.AdbSerial, bytes, ct);
            context.Response.StatusCode = installed.Installed ? StatusCodes.Status200OK : StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(installed, ct);
            return;
        }

        if (segments.Length == 2 && segments[0] == "apps" && segments[1] == "launch" && HttpMethods.IsPost(method))
        {
            var req = await context.Request.ReadFromJsonAsync<AndroidAppActionRequest>(ct);
            if (req is null || !AndroidAppNameValidator.IsValidPackageName(req.PackageName)
                || (req.Activity is not null && !AndroidAppNameValidator.IsValidActivityName(req.Activity)))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                await context.Response.WriteAsJsonAsync(new AndroidAppActionResultDto(false, req?.PackageName ?? string.Empty, "Invalid package or activity name."), ct);
                return;
            }

            var res = await apps.LaunchAsync(live.AdbSerial, req.PackageName, req.Activity, ct);
            context.Response.StatusCode = res.Succeeded ? StatusCodes.Status200OK : StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(res, ct);
            return;
        }

        if (segments.Length == 2 && segments[0] == "apps" && segments[1] == "terminate" && HttpMethods.IsPost(method))
        {
            var req = await context.Request.ReadFromJsonAsync<AndroidAppActionRequest>(ct);
            if (req is null || !AndroidAppNameValidator.IsValidPackageName(req.PackageName))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                await context.Response.WriteAsJsonAsync(new AndroidAppActionResultDto(false, req?.PackageName ?? string.Empty, "Invalid package name."), ct);
                return;
            }

            var res = await apps.TerminateAsync(live.AdbSerial, req.PackageName, ct);
            context.Response.StatusCode = res.Succeeded ? StatusCodes.Status200OK : StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(res, ct);
            return;
        }

        if (segments.Length == 2 && segments[0] == "apps")
        {
            var packageName = segments[1];
            if (!AndroidAppNameValidator.IsValidPackageName(packageName))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            if (HttpMethods.IsGet(method))
            {
                var info = await apps.InspectAsync(live.AdbSerial, packageName, ct);
                await context.Response.WriteAsJsonAsync(info, ct);
                return;
            }

            if (HttpMethods.IsDelete(method))
            {
                var res = await apps.UninstallAsync(live.AdbSerial, packageName, ct);
                context.Response.StatusCode = res.Succeeded ? StatusCodes.Status200OK : StatusCodes.Status400BadRequest;
                await context.Response.WriteAsJsonAsync(res, ct);
                return;
            }
        }

        if (segments is ["device"] && HttpMethods.IsGet(method))
        {
            if (await devices.GetInfoAsync(live.AdbSerial, ct) is { } info)
            {
                await context.Response.WriteAsJsonAsync(info, ct);
            }
            else
            {
                context.Response.StatusCode = StatusCodes.Status502BadGateway;
            }

            return;
        }

        if (segments is ["device"] && HttpMethods.IsPut(method))
        {
            var settings = await ReadJsonAsync<AndroidDeviceSettingsRequest>(context);
            var applied = settings is null
                ? new AndroidDeviceSettingsResultDto(false, "The request body is not valid.")
                : await devices.ApplyAsync(live.AdbSerial, settings, ct);
            context.Response.StatusCode = applied.Succeeded ? StatusCodes.Status200OK : StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(applied, ct);
            return;
        }

        if (segments is ["ui"] && HttpMethods.IsGet(method))
        {
            if (await devices.GetUiHierarchyAsync(id, live.AdbSerial, ct) is { } xml)
            {
                context.Response.ContentType = "application/xml; charset=utf-8";
                await context.Response.WriteAsync(xml, ct);
            }
            else
            {
                context.Response.StatusCode = StatusCodes.Status502BadGateway;
            }

            return;
        }

        if (segments.Length == 1 && segments[0] == "screenshot" && HttpMethods.IsPost(method))
        {
            var png = await evidence.CaptureScreenshotAsync(id, live.AdbSerial, ct);
            if (png is null)
            {
                context.Response.StatusCode = StatusCodes.Status502BadGateway;
                return;
            }

            context.Response.ContentType = "image/png";
            await context.Response.Body.WriteAsync(png, ct);
            return;
        }

        if (segments.Length == 1 && segments[0] == "logcat" && HttpMethods.IsPost(method))
        {
            int? maxLines = int.TryParse(context.Request.Query["lines"], out var parsed) ? parsed : null;
            var logcat = await evidence.CaptureLogcatAsync(live.AdbSerial, maxLines, ct);
            if (logcat is null)
            {
                context.Response.StatusCode = StatusCodes.Status502BadGateway;
                return;
            }

            context.Response.ContentType = "text/plain; charset=utf-8";
            await context.Response.Body.WriteAsync(logcat, ct);
            return;
        }

        if (segments.Length == 1 && segments[0] == "recording" && HttpMethods.IsGet(method))
        {
            await context.Response.WriteAsJsonAsync(evidence.GetRecordingStatus(id), ct);
            return;
        }

        if (segments.Length == 2 && segments[0] == "recording" && segments[1] == "start" && HttpMethods.IsPost(method))
        {
            AndroidRecordingStartRequest? req = null;
            if (context.Request.ContentLength is > 0)
            {
                req = await context.Request.ReadFromJsonAsync<AndroidRecordingStartRequest>(ct);
            }

            var status = await evidence.StartRecordingAsync(id, live.AdbSerial, req?.MaxDurationSeconds, ct);
            context.Response.StatusCode = status.Recording ? StatusCodes.Status200OK : StatusCodes.Status409Conflict;
            await context.Response.WriteAsJsonAsync(status, ct);
            return;
        }

        if (segments.Length == 2 && segments[0] == "recording" && segments[1] == "stop" && HttpMethods.IsPost(method))
        {
            var (mp4, error) = await evidence.StopRecordingAsync(id, ct);
            if (mp4 is null)
            {
                context.Response.StatusCode = StatusCodes.Status409Conflict;
                await context.Response.WriteAsJsonAsync(new { error = error ?? "Recording could not be finalized." }, ct);
                return;
            }

            context.Response.ContentType = "video/mp4";
            await context.Response.Body.WriteAsync(mp4, ct);
            return;
        }

        context.Response.StatusCode = StatusCodes.Status404NotFound;
    }

    private static async Task<T?> ReadJsonAsync<T>(HttpContext context)
        where T : class
    {
        try
        {
            return await context.Request.ReadFromJsonAsync<T>(context.RequestAborted);
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    private static async Task<byte[]?> ReadBoundedBytesAsync(Stream body, long maxBytes, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        long total = 0;
        while (true)
        {
            var read = await body.ReadAsync(chunk, ct);
            if (read == 0)
            {
                return buffer.ToArray();
            }

            total += read;
            if (total > maxBytes)
            {
                return null;
            }

            await buffer.WriteAsync(chunk.AsMemory(0, read), ct);
        }
    }

    private static async Task ForwardAppiumAsync(
        Guid id,
        string? path,
        HttpContext context,
        AndroidSessionSupervisor android,
        IAppiumSessionService appiumSessions,
        IHttpForwarder forwarder)
    {
        var presented = context.Request.Headers[GatewayRoutes.SessionKeyHeader].ToString();
        var live = android.FindLiveAppium(id);
        if (live is null || !CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(presented), Encoding.UTF8.GetBytes(live.RuntimeSecret)))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        var segments = (path ?? string.Empty).Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length < 2
            || segments.Any(s => s is "." or "..")
            || !string.Equals(segments[0], "session", StringComparison.Ordinal)
            || !string.Equals(segments[1], live.AppiumSessionId, StringComparison.Ordinal)
            || !AppiumCommandGuard.IsPathAllowed(segments))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        if (HttpMethods.IsPost(context.Request.Method) && AppiumCommandGuard.NeedsBodyCheck(segments))
        {
            using var buffer = new MemoryStream();
            await context.Request.Body.CopyToAsync(buffer, context.RequestAborted);
            var body = buffer.ToArray();
            if (AppiumCommandGuard.CheckBody(segments, body) is { } refusal)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                context.Response.ContentType = "application/json; charset=utf-8";
                await context.Response.WriteAsync(
                    AppiumCommandGuard.ErrorBody("invalid argument", refusal), context.RequestAborted);
                return;
            }

            // Appium must read the body exactly as it was checked, not as another charset, encoding or form.
            context.Request.Body = new MemoryStream(body, writable: false);
            context.Request.ContentType = "application/json; charset=utf-8";
            context.Request.Headers.Remove("Content-Encoding");
        }

        var relative = string.Join('/', segments.Select(Uri.EscapeDataString));
        var destination = new Uri(appiumSessions.ServerUri, relative + context.Request.QueryString);
        var error = await forwarder.SendAsync(
            context, destination.GetLeftPart(UriPartial.Authority), Client, RequestConfig, new AppiumTransformer(destination));
        if (error != ForwarderError.None && !context.Response.HasStarted)
        {
            context.Response.StatusCode = StatusCodes.Status502BadGateway;
        }
    }

    private static async Task ForwardWebDriverAsync(
        Guid id, string? path, HttpContext context, SessionSupervisor supervisor, IHttpForwarder forwarder)
    {
        if (await AuthorizeAsync(id, context, supervisor) is not { } live)
        {
            return;
        }

        var segments = (path ?? string.Empty).Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0 || segments.Any(s => s is "." or "..") || segments[0] is not ("session" or "status"))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        var destination = new Uri(
            live.Endpoints.WebDriver, string.Join('/', segments.Select(Uri.EscapeDataString)) + context.Request.QueryString);
        await ForwardAsync(context, forwarder, destination, live, sendRouterAuth: true);
    }

    private static async Task ForwardViewerAsync(Guid id, HttpContext context, SessionSupervisor supervisor, IHttpForwarder forwarder)
    {
        if (await AuthorizeAsync(id, context, supervisor) is { } live)
        {
            await ForwardAsync(context, forwarder, new Uri(live.Endpoints.Viewer, "websockify"), live, sendRouterAuth: true);
        }
    }

    private static async Task ForwardPlaywrightAsync(Guid id, HttpContext context, SessionSupervisor supervisor, IHttpForwarder forwarder)
    {
        if (await AuthorizeAsync(id, context, supervisor) is { } live)
        {
            var destination = live.Endpoints.Playwright ?? live.Endpoints.WebDriver;
            await ForwardAsync(context, forwarder, destination, live, sendRouterAuth: false);
        }
    }

    private static async Task<LiveSession?> AuthorizeAsync(Guid id, HttpContext context, SessionSupervisor supervisor)
    {
        var presented = context.Request.Headers[GatewayRoutes.SessionKeyHeader].ToString();
        var live = await supervisor.FindLiveAsync(id, context.RequestAborted);
        // Unknown sessions and wrong keys look the same.
        if (live is null || !CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(presented), Encoding.UTF8.GetBytes(live.RuntimeSecret)))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return null;
        }

        return live;
    }

    private static async Task ForwardAsync(HttpContext context, IHttpForwarder forwarder, Uri destination, LiveSession live, bool sendRouterAuth)
    {
        var error = await forwarder.SendAsync(
            context, destination.GetLeftPart(UriPartial.Authority), Client, RequestConfig, new Transformer(destination, live, sendRouterAuth));
        if (error != ForwarderError.None && !context.Response.HasStarted)
        {
            context.Response.StatusCode = StatusCodes.Status502BadGateway;
        }
    }

    private sealed class Transformer(Uri destination, LiveSession live, bool sendRouterAuth) : HttpTransformer
    {
        public override async ValueTask TransformRequestAsync(
            HttpContext httpContext, HttpRequestMessage proxyRequest, string destinationPrefix, CancellationToken cancellationToken)
        {
            await base.TransformRequestAsync(httpContext, proxyRequest, destinationPrefix, cancellationToken);
            proxyRequest.RequestUri = destination;
            proxyRequest.Headers.Host = null;
            proxyRequest.Headers.Remove(GatewayRoutes.SessionKeyHeader);
            if (sendRouterAuth)
            {
                proxyRequest.Headers.Authorization = BrowserProbe.RouterAuthorization(live.RuntimeSecret);
            }
            else
            {
                proxyRequest.Headers.Authorization = null;
            }
        }
    }

    private sealed class AppiumTransformer(Uri destination) : HttpTransformer
    {
        public override async ValueTask TransformRequestAsync(
            HttpContext httpContext, HttpRequestMessage proxyRequest, string destinationPrefix, CancellationToken cancellationToken)
        {
            await base.TransformRequestAsync(httpContext, proxyRequest, destinationPrefix, cancellationToken);
            proxyRequest.RequestUri = destination;
            proxyRequest.Headers.Host = null;
            proxyRequest.Headers.Remove(GatewayRoutes.SessionKeyHeader);
            proxyRequest.Headers.Remove("X-HTTP-Method-Override");
            proxyRequest.Headers.Authorization = null;
            proxyRequest.Headers.AcceptEncoding.Clear();
        }

        public override async ValueTask<bool> TransformResponseAsync(
            HttpContext httpContext, HttpResponseMessage? proxyResponse, CancellationToken cancellationToken)
        {
            var copyBody = await base.TransformResponseAsync(httpContext, proxyResponse, cancellationToken);
            if (proxyResponse is null || (int)proxyResponse.StatusCode < StatusCodes.Status400BadRequest)
            {
                return copyBody;
            }

            // Appium errors carry stack traces with paths of this host.
            var error = AppiumCommandGuard.SanitizeError(await proxyResponse.Content.ReadAsStringAsync(cancellationToken));
            httpContext.Response.ContentLength = null;
            httpContext.Response.ContentType = "application/json; charset=utf-8";
            await httpContext.Response.WriteAsync(error, cancellationToken);
            return false;
        }
    }
}
