using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using CrossLab.Api.Access;
using CrossLab.Api.Gateway;
using CrossLab.Application;
using CrossLab.Application.Abstractions;
using CrossLab.Application.Sessions;
using CrossLab.Contracts;
using CrossLab.Contracts.Sessions;
using CrossLab.Domain.Identity;
using CrossLab.Domain.Sessions;
using CrossLab.Infrastructure.Gateway;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace CrossLab.Api.Endpoints;

internal static class AndroidSessionEndpoints
{
    private static readonly TimeSpan NodeTimeout = TimeSpan.FromMinutes(3);

    public static IEndpointRouteBuilder MapAndroidSessionEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup($"{ApiRoutes.Sessions}/{{id:guid}}/android").WithTags("Android").Require(Permissions.SessionsView);
        group.MapPost("/apps", InstallApkAsync)
            .WithName("InstallAndroidApk").Accepts<IFormFile>("multipart/form-data").Produces<AndroidAppInstallResultDto>()
            .WithMetadata(new RequestSizeLimitAttribute(500L * 1024 * 1024));
        group.MapPost("/apps/launch", LaunchAppAsync).WithName("LaunchAndroidApp").Produces<AndroidAppActionResultDto>();
        group.MapPost("/apps/terminate", TerminateAppAsync).WithName("TerminateAndroidApp").Produces<AndroidAppActionResultDto>();
        group.MapGet("/apps/{packageName}", InspectAppAsync).WithName("InspectAndroidApp").Produces<AndroidAppInfoDto>();
        group.MapDelete("/apps/{packageName}", UninstallAppAsync).WithName("UninstallAndroidApp").Produces<AndroidAppActionResultDto>();
        group.MapPost("/logcat", CaptureLogcatAsync).WithName("CaptureAndroidLogcat").Produces<ArtifactDto>();
        group.MapGet("/recording", GetRecordingStatusAsync).WithName("GetAndroidRecordingStatus").Produces<AndroidRecordingStatusDto>();
        group.MapPost("/recording/start", StartRecordingAsync).WithName("StartAndroidRecording").Produces<AndroidRecordingStatusDto>();
        group.MapPost("/recording/stop", StopRecordingAsync).WithName("StopAndroidRecording").Produces<ArtifactDto>();
        group.MapPost("/stream", ConnectStreamAsync).WithName("ConnectAndroidStream").Produces<AndroidStreamConnectionDto>();
        group.MapGet("/device", GetDeviceAsync).WithName("GetAndroidDevice").Produces<AndroidDeviceInfoDto>();
        group.MapPut("/device", ChangeDeviceAsync).WithName("ChangeAndroidDevice").Produces<AndroidDeviceSettingsResultDto>();
        group.MapGet("/ui", GetUiHierarchyAsync).WithName("GetAndroidUiHierarchy").Produces<string>(contentType: "application/xml");
        group.MapPost("/ui", SaveUiHierarchyAsync).WithName("SaveAndroidUiHierarchy").Produces<ArtifactDto>();

        // The browser cannot add headers to a WebSocket, so the signed ticket in the address is the credential.
        app.MapGet($"{ApiRoutes.Sessions}/{{id:guid}}/android/stream", StreamAsync)
            .WithTags("Android").ExcludeFromDescription().Allow(AccessKind.OwnSecret);
        return app;
    }

    internal static async Task<byte[]?> TryCaptureScreenshotAsync(
        Guid id,
        GatewayTarget target,
        NodeConnections nodes,
        CancellationToken ct)
    {
        using var request = CreateRequest(HttpMethod.Post, target, "screenshot");
        using var client = nodes.CreateClient(target, NodeTimeout);
        try
        {
            using var response = await client.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var bytes = await response.Content.ReadAsByteArrayAsync(ct);
            return bytes.Length >= 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47
                ? bytes
                : null;
        }
        catch (HttpRequestException)
        {
            return null;
        }
    }

    private static async Task<IResult> InstallApkAsync(
        Guid id,
        HttpContext http,
        SessionService sessions,
        NodeConnections nodes,
        IOptions<ArtifactOptions> artifactOptions,
        CancellationToken ct)
    {
        var (target, error) = await ResolveLiveAndroidAsync(id, sessions, ct);
        if (error is not null)
        {
            return error.ToHttp();
        }

        var maxBytes = artifactOptions.Value.MaxApkSizeBytes;
        byte[]? apkBytes;
        if (http.Request.HasFormContentType)
        {
            IFormCollection form;
            try
            {
                // The default form limit of 128 MB is smaller than the APK limit.
                form = await http.Request.ReadFormAsync(new FormOptions { MultipartBodyLengthLimit = maxBytes }, ct);
            }
            catch (InvalidDataException)
            {
                return TypedResults.BadRequest(new ProblemDetails { Detail = $"APK must be a valid upload of at most {maxBytes} bytes." });
            }

            var file = form.Files.GetFile("file") ?? (form.Files.Count > 0 ? form.Files[0] : null);
            if (file is null)
            {
                return TypedResults.BadRequest(new ProblemDetails { Detail = "Upload an APK in the 'file' form field." });
            }

            if (file.Length == 0 || file.Length > maxBytes)
            {
                return TypedResults.BadRequest(new ProblemDetails { Detail = $"APK must be non-empty and at most {maxBytes} bytes." });
            }

            if (!string.IsNullOrWhiteSpace(file.FileName) && !file.FileName.EndsWith(".apk", StringComparison.OrdinalIgnoreCase))
            {
                return TypedResults.BadRequest(new ProblemDetails { Detail = "Only .apk files are accepted." });
            }

            await using var stream = file.OpenReadStream();
            apkBytes = await ReadBoundedAsync(stream, maxBytes, ct);
        }
        else
        {
            if (http.Request.ContentLength > maxBytes)
            {
                return TypedResults.BadRequest(new ProblemDetails { Detail = $"APK must be non-empty and at most {maxBytes} bytes." });
            }

            apkBytes = await ReadBoundedAsync(http.Request.Body, maxBytes, ct);
        }

        if (apkBytes is null || apkBytes.Length == 0)
        {
            return TypedResults.BadRequest(new ProblemDetails { Detail = $"APK must be non-empty and at most {maxBytes} bytes." });
        }

        if (apkBytes.Length < 4 || apkBytes[0] != 0x50 || apkBytes[1] != 0x4B || apkBytes[2] != 0x03 || apkBytes[3] != 0x04)
        {
            return TypedResults.BadRequest(new ProblemDetails { Detail = "The uploaded file is not a valid APK/ZIP archive." });
        }

        var sha256 = Convert.ToHexStringLower(SHA256.HashData(apkBytes));
        using var request = CreateRequest(HttpMethod.Post, target!, "apps/install");
        request.Content = new ByteArrayContent(apkBytes);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");

        using var client = nodes.CreateClient(target!, NodeTimeout);
        using var response = await client.SendAsync(request, ct);
        var body = await response.Content.ReadFromJsonAsync<AndroidAppInstallResultDto>(ct);
        if (response.IsSuccessStatusCode && body is not null)
        {
            return TypedResults.Ok(body);
        }

        return TypedResults.BadRequest(new ProblemDetails
        {
            Detail = body?.Message ?? $"APK installation failed (HTTP {(int)response.StatusCode}, sha256={sha256}).",
        });
    }

    private static async Task<IResult> LaunchAppAsync(
        Guid id,
        AndroidAppActionRequest request,
        SessionService sessions,
        NodeConnections nodes,
        CancellationToken ct)
    {
        if (!AndroidAppNameValidator.IsValidPackageName(request.PackageName)
            || (request.Activity is not null && !AndroidAppNameValidator.IsValidActivityName(request.Activity)))
        {
            return TypedResults.BadRequest(new ProblemDetails { Detail = "Invalid Android package or activity name." });
        }

        var (target, error) = await ResolveLiveAndroidAsync(id, sessions, ct);
        if (error is not null)
        {
            return error.ToHttp();
        }

        using var msg = CreateRequest(HttpMethod.Post, target!, "apps/launch");
        msg.Content = JsonContent.Create(request);
        return await SendActionAsync(msg, target!, nodes, ct);
    }

    private static async Task<IResult> TerminateAppAsync(
        Guid id,
        AndroidAppActionRequest request,
        SessionService sessions,
        NodeConnections nodes,
        CancellationToken ct)
    {
        if (!AndroidAppNameValidator.IsValidPackageName(request.PackageName))
        {
            return TypedResults.BadRequest(new ProblemDetails { Detail = "Invalid Android package name." });
        }

        var (target, error) = await ResolveLiveAndroidAsync(id, sessions, ct);
        if (error is not null)
        {
            return error.ToHttp();
        }

        using var msg = CreateRequest(HttpMethod.Post, target!, "apps/terminate");
        msg.Content = JsonContent.Create(request);
        return await SendActionAsync(msg, target!, nodes, ct);
    }

    private static async Task<IResult> InspectAppAsync(
        Guid id,
        string packageName,
        SessionService sessions,
        NodeConnections nodes,
        CancellationToken ct)
    {
        if (!AndroidAppNameValidator.IsValidPackageName(packageName))
        {
            return TypedResults.BadRequest(new ProblemDetails { Detail = "Invalid Android package name." });
        }

        var (target, error) = await ResolveLiveAndroidAsync(id, sessions, ct);
        if (error is not null)
        {
            return error.ToHttp();
        }

        using var msg = CreateRequest(HttpMethod.Get, target!, $"apps/{Uri.EscapeDataString(packageName)}");
        using var client = nodes.CreateClient(target!, NodeTimeout);
        using var response = await client.SendAsync(msg, ct);
        if (!response.IsSuccessStatusCode)
        {
            return TypedResults.Problem("Could not inspect Android package.", statusCode: StatusCodes.Status502BadGateway);
        }

        var info = await response.Content.ReadFromJsonAsync<AndroidAppInfoDto>(ct);
        return info is not null
            ? TypedResults.Ok(info)
            : TypedResults.Problem("Empty response from node agent.", statusCode: StatusCodes.Status502BadGateway);
    }

    private static async Task<IResult> UninstallAppAsync(
        Guid id,
        string packageName,
        SessionService sessions,
        NodeConnections nodes,
        CancellationToken ct)
    {
        if (!AndroidAppNameValidator.IsValidPackageName(packageName))
        {
            return TypedResults.BadRequest(new ProblemDetails { Detail = "Invalid Android package name." });
        }

        var (target, error) = await ResolveLiveAndroidAsync(id, sessions, ct);
        if (error is not null)
        {
            return error.ToHttp();
        }

        using var msg = CreateRequest(HttpMethod.Delete, target!, $"apps/{Uri.EscapeDataString(packageName)}");
        return await SendActionAsync(msg, target!, nodes, ct);
    }

    private static async Task<IResult> CaptureLogcatAsync(
        Guid id,
        int? lines,
        SessionService sessions,
        NodeConnections nodes,
        CancellationToken ct)
    {
        var (target, error) = await ResolveLiveAndroidAsync(id, sessions, ct);
        if (error is not null)
        {
            return error.ToHttp();
        }

        var action = lines is > 0 ? $"logcat?lines={Math.Clamp(lines.Value, 100, 20000)}" : "logcat";
        using var msg = CreateRequest(HttpMethod.Post, target!, action);
        using var client = nodes.CreateClient(target!, NodeTimeout);
        using var response = await client.SendAsync(msg, ct);
        if (!response.IsSuccessStatusCode)
        {
            return TypedResults.Problem("Could not capture Logcat from the Android emulator.", statusCode: StatusCodes.Status409Conflict);
        }

        var bytes = await response.Content.ReadAsByteArrayAsync(ct);
        if (bytes.Length == 0)
        {
            return TypedResults.Problem("Logcat output was empty.", statusCode: StatusCodes.Status409Conflict);
        }

        var artifact = await sessions.UploadArtifactAsync(id, ArtifactKind.Logcat, bytes, "logcat.txt", ct);
        return artifact is not null
            ? TypedResults.Ok(artifact)
            : TypedResults.Problem("Could not store Logcat artifact.", statusCode: StatusCodes.Status500InternalServerError);
    }

    private static async Task<IResult> GetRecordingStatusAsync(
        Guid id,
        SessionService sessions,
        NodeConnections nodes,
        CancellationToken ct)
    {
        var (target, error) = await ResolveLiveAndroidAsync(id, sessions, ct);
        if (error is not null)
        {
            return error.ToHttp();
        }

        using var msg = CreateRequest(HttpMethod.Get, target!, "recording");
        using var client = nodes.CreateClient(target!, NodeTimeout);
        using var response = await client.SendAsync(msg, ct);
        if (!response.IsSuccessStatusCode)
        {
            return TypedResults.Problem("Could not query recording status.", statusCode: StatusCodes.Status502BadGateway);
        }

        var status = await response.Content.ReadFromJsonAsync<AndroidRecordingStatusDto>(ct);
        return status is not null
            ? TypedResults.Ok(status)
            : TypedResults.Problem("Empty response from node agent.", statusCode: StatusCodes.Status502BadGateway);
    }

    private static async Task<IResult> StartRecordingAsync(
        Guid id,
        AndroidRecordingStartRequest? request,
        SessionService sessions,
        NodeConnections nodes,
        CancellationToken ct)
    {
        var (target, error) = await ResolveLiveAndroidAsync(id, sessions, ct);
        if (error is not null)
        {
            return error.ToHttp();
        }

        using var msg = CreateRequest(HttpMethod.Post, target!, "recording/start");
        msg.Content = JsonContent.Create(request ?? new AndroidRecordingStartRequest());
        using var client = nodes.CreateClient(target!, NodeTimeout);
        using var response = await client.SendAsync(msg, ct);
        var status = await response.Content.ReadFromJsonAsync<AndroidRecordingStatusDto>(ct);
        return response.IsSuccessStatusCode && status is not null
            ? TypedResults.Ok(status)
            : TypedResults.Problem(
                $"Could not start Android screen recording ({status?.State ?? response.StatusCode.ToString()}).",
                statusCode: StatusCodes.Status409Conflict);
    }

    private static async Task<IResult> StopRecordingAsync(
        Guid id,
        SessionService sessions,
        NodeConnections nodes,
        CancellationToken ct)
    {
        var (target, error) = await ResolveLiveAndroidAsync(id, sessions, ct);
        if (error is not null)
        {
            return error.ToHttp();
        }

        using var msg = CreateRequest(HttpMethod.Post, target!, "recording/stop");
        using var client = nodes.CreateClient(target!, NodeTimeout);
        using var response = await client.SendAsync(msg, ct);
        if (!response.IsSuccessStatusCode)
        {
            var failure = response.StatusCode == HttpStatusCode.Conflict
                ? await response.Content.ReadFromJsonAsync<Dictionary<string, string>>(ct)
                : null;
            return TypedResults.Problem(
                failure?.GetValueOrDefault("error") ?? "Could not stop or finalize the Android recording.",
                statusCode: StatusCodes.Status409Conflict);
        }

        var mp4 = await response.Content.ReadAsByteArrayAsync(ct);
        if (mp4.Length == 0)
        {
            return TypedResults.Problem("The recorded MP4 was empty.", statusCode: StatusCodes.Status409Conflict);
        }

        var artifact = await sessions.UploadArtifactAsync(id, ArtifactKind.Video, mp4, "android-recording.mp4", ct);
        return artifact is not null
            ? TypedResults.Ok(artifact)
            : TypedResults.Problem("Could not store Android recording artifact.", statusCode: StatusCodes.Status500InternalServerError);
    }

    /// <summary>
    /// Issues a ticket for the live view. People who may control the session get a control ticket; people
    /// who may only see it get a view ticket, and the node ignores their input.
    /// </summary>
    private static async Task<IResult> ConnectStreamAsync(
        Guid id, bool? pngOnly, SessionService sessions, ViewerTickets tickets, HttpContext http, CancellationToken ct)
    {
        if (await sessions.GetAsync(id, ct) is not { } visible)
        {
            return TypedResults.NotFound();
        }

        if (visible.Engine != nameof(SessionEngine.Android) || await sessions.FindLiveTargetAsync(id, ct) is null)
        {
            return TypedResults.Problem("The session has no live Android device.", statusCode: StatusCodes.Status409Conflict);
        }

        var mode = (await sessions.FindControllableAsync(id, ct)).Error is null ? StreamControl : StreamView;
        var (ticket, expires) = tickets.Issue(id, StreamPurpose(mode));
        http.Response.Headers.CacheControl = "no-store";
        var video = pngOnly == true ? "png" : "h264";
        return TypedResults.Ok(new AndroidStreamConnectionDto(
            $"/{ApiRoutes.Sessions}/{id}/android/stream?ticket={ticket}&mode={mode}&video={video}", mode, expires));
    }

    private static async Task StreamAsync(
        Guid id, string? ticket, string? mode, string? video, HttpContext context, SessionService sessions,
        ViewerTickets tickets, GatewayForwarder forwarder)
    {
        if (mode is not (StreamControl or StreamView) || !tickets.IsValid(id, ticket, StreamPurpose(mode)))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        if (await sessions.FindLiveTargetAsync(id, context.RequestAborted) is not { } target)
        {
            context.Response.StatusCode = StatusCodes.Status409Conflict;
            return;
        }

        // The ticket travels no further: the node gets the session key and the mode the ticket was signed for.
        context.Request.QueryString = QueryString.Empty;
        await forwarder.ForwardAsync(context, target, GatewayRoutes.AndroidStream(id, mode, video == "png"));
    }

    private const string StreamControl = "control";
    private const string StreamView = "view";

    private static string StreamPurpose(string mode) => $"android-{mode}";

    private static async Task<IResult> GetDeviceAsync(Guid id, SessionService sessions, NodeConnections nodes, CancellationToken ct)
    {
        if (await sessions.GetAsync(id, ct) is null)
        {
            return TypedResults.NotFound();
        }

        if (await sessions.FindLiveTargetAsync(id, ct) is not { } target)
        {
            return TypedResults.Problem("The Android session is not running.", statusCode: StatusCodes.Status409Conflict);
        }

        using var msg = CreateRequest(HttpMethod.Get, target, "device");
        using var client = nodes.CreateClient(target!, NodeTimeout);
        using var response = await client.SendAsync(msg, ct);
        return response.IsSuccessStatusCode && await response.Content.ReadFromJsonAsync<AndroidDeviceInfoDto>(ct) is { } info
            ? TypedResults.Ok(info)
            : TypedResults.Problem("The device did not report its state.", statusCode: StatusCodes.Status502BadGateway);
    }

    private static async Task<IResult> ChangeDeviceAsync(
        Guid id, AndroidDeviceSettingsRequest request, SessionService sessions, NodeConnections nodes, CancellationToken ct)
    {
        if (AndroidDeviceSettings.Validate(request) is { } problem)
        {
            return TypedResults.BadRequest(new ProblemDetails { Detail = problem });
        }

        var (target, error) = await ResolveLiveAndroidAsync(id, sessions, ct);
        if (error is not null)
        {
            return error.ToHttp();
        }

        using var msg = CreateRequest(HttpMethod.Put, target!, "device");
        msg.Content = JsonContent.Create(request);
        using var client = nodes.CreateClient(target!, NodeTimeout);
        using var response = await client.SendAsync(msg, ct);
        var result = await response.Content.ReadFromJsonAsync<AndroidDeviceSettingsResultDto>(ct);
        if (!response.IsSuccessStatusCode || result is not { Succeeded: true })
        {
            return TypedResults.BadRequest(new ProblemDetails { Detail = result?.Message ?? "The device did not accept the change." });
        }

        await sessions.RecordEventAsync(id, "DeviceChanged", Describe(request), ct);
        return TypedResults.Ok(result);
    }

    internal static string Describe(AndroidDeviceSettingsRequest request)
    {
        List<string> changes = [];
        if (request.Rotation is { } rotation)
        {
            changes.Add($"rotation {rotation * 90}°");
        }

        if (request.NetworkProfile is { } network)
        {
            changes.Add($"network {network}");
        }

        if (request.Latitude is not null)
        {
            changes.Add("location");
        }

        if (request.TimeZone is { } zone)
        {
            changes.Add($"time zone {zone}");
        }

        if (request.Locale is { } locale)
        {
            changes.Add($"language {locale} for {request.PackageName}");
        }

        return $"Device changed: {string.Join(", ", changes)}.";
    }

    private static async Task<IResult> GetUiHierarchyAsync(Guid id, SessionService sessions, NodeConnections nodes, CancellationToken ct)
    {
        var xml = await ReadUiHierarchyAsync(id, sessions, nodes, ct);
        return xml.Error is not null ? xml.Error.ToHttp() : TypedResults.Text(xml.Value!, "application/xml; charset=utf-8");
    }

    private static async Task<IResult> SaveUiHierarchyAsync(Guid id, SessionService sessions, NodeConnections nodes, CancellationToken ct)
    {
        var xml = await ReadUiHierarchyAsync(id, sessions, nodes, ct);
        if (xml.Error is not null)
        {
            return xml.Error.ToHttp();
        }

        var artifact = await sessions.UploadArtifactAsync(id, ArtifactKind.UiHierarchy, System.Text.Encoding.UTF8.GetBytes(xml.Value!), "ui-hierarchy.xml", ct);
        return artifact is not null
            ? TypedResults.Ok(artifact)
            : TypedResults.Problem("Could not store the UI hierarchy.", statusCode: StatusCodes.Status500InternalServerError);
    }

    /// <summary>The element tree can hold what is typed on screen, so reading it needs control of the session.</summary>
    private static async Task<Result<string>> ReadUiHierarchyAsync(Guid id, SessionService sessions, NodeConnections nodes, CancellationToken ct)
    {
        var (target, error) = await ResolveLiveAndroidAsync(id, sessions, ct);
        if (error is not null)
        {
            return error;
        }

        using var msg = CreateRequest(HttpMethod.Get, target!, "ui");
        using var client = nodes.CreateClient(target!, NodeTimeout);
        using var response = await client.SendAsync(msg, ct);
        return response.IsSuccessStatusCode
            ? await response.Content.ReadAsStringAsync(ct)
            : Error.Conflict("The device did not report its screen elements.");
    }

    private static async Task<IResult> SendActionAsync(
        HttpRequestMessage msg,
        GatewayTarget target,
        NodeConnections nodes,
        CancellationToken ct)
    {
        using var client = nodes.CreateClient(target, NodeTimeout);
        using var response = await client.SendAsync(msg, ct);
        var result = await response.Content.ReadFromJsonAsync<AndroidAppActionResultDto>(ct);
        if (response.IsSuccessStatusCode && result is not null)
        {
            return TypedResults.Ok(result);
        }

        return response.StatusCode == HttpStatusCode.BadRequest
            ? TypedResults.BadRequest(new ProblemDetails { Detail = result?.Message ?? "Android app operation failed." })
            : TypedResults.Problem(result?.Message ?? "Node agent rejected the operation.", statusCode: (int)response.StatusCode);
    }

    /// <summary>Every operation on a device needs control of its session; seeing the session is not enough.</summary>
    private static async Task<(GatewayTarget? Target, Error? Error)> ResolveLiveAndroidAsync(
        Guid id,
        SessionService sessions,
        CancellationToken ct)
    {
        var session = await sessions.FindControllableAsync(id, ct);
        if (session.Error is not null)
        {
            return (null, session.Error);
        }

        if (session.Value!.Engine != SessionEngine.Android)
        {
            return (null, Error.Invalid("id", "This endpoint is only supported for Android sessions."));
        }

        var target = await sessions.FindLiveTargetAsync(id, ct);
        return target is null
            ? (null, Error.Conflict("The Android session is not ready or has no live node gateway."))
            : (target, null);
    }

    private static HttpRequestMessage CreateRequest(HttpMethod method, GatewayTarget target, string action)
    {
        var msg = new HttpRequestMessage(method, GatewayForwarder.Destination(target, GatewayRoutes.Android(target.SessionId, action)));
        msg.Headers.Add(GatewayRoutes.SessionKeyHeader, target.RuntimeSecret);
        return msg;
    }

    private static async Task<byte[]?> ReadBoundedAsync(Stream stream, long maxBytes, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        long total = 0;
        while (true)
        {
            var read = await stream.ReadAsync(chunk, ct);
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
}
