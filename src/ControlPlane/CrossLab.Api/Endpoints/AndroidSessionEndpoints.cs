using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using CrossLab.Api.Gateway;
using CrossLab.Application.Abstractions;
using CrossLab.Application.Sessions;
using CrossLab.Contracts;
using CrossLab.Contracts.Sessions;
using CrossLab.Domain.Sessions;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace CrossLab.Api.Endpoints;

internal static class AndroidSessionEndpoints
{
    internal const string HttpClientName = "AndroidNodeGateway";

    private sealed record LookupError(int StatusCode, string? Detail);

    public static IEndpointRouteBuilder MapAndroidSessionEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup($"{ApiRoutes.Sessions}/{{id:guid}}/android").WithTags("Android");
        group.MapPost("/apps", InstallApkAsync)
            .WithName("InstallAndroidApk")
            .WithMetadata(new RequestSizeLimitAttribute(500L * 1024 * 1024));
        group.MapPost("/apps/launch", LaunchAppAsync).WithName("LaunchAndroidApp");
        group.MapPost("/apps/terminate", TerminateAppAsync).WithName("TerminateAndroidApp");
        group.MapGet("/apps/{packageName}", InspectAppAsync).WithName("InspectAndroidApp");
        group.MapDelete("/apps/{packageName}", UninstallAppAsync).WithName("UninstallAndroidApp");
        group.MapPost("/logcat", CaptureLogcatAsync).WithName("CaptureAndroidLogcat");
        group.MapGet("/recording", GetRecordingStatusAsync).WithName("GetAndroidRecordingStatus");
        group.MapPost("/recording/start", StartRecordingAsync).WithName("StartAndroidRecording");
        group.MapPost("/recording/stop", StopRecordingAsync).WithName("StopAndroidRecording");
        return app;
    }

    internal static async Task<byte[]?> TryCaptureScreenshotAsync(
        Guid id,
        GatewayTarget target,
        IHttpClientFactory clients,
        CancellationToken ct)
    {
        using var request = CreateRequest(HttpMethod.Post, target, "screenshot");
        using var client = clients.CreateClient(HttpClientName);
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
        IHttpClientFactory clients,
        IOptions<ArtifactOptions> artifactOptions,
        CancellationToken ct)
    {
        var (target, error) = await ResolveLiveAndroidAsync(id, sessions, ct);
        if (error is not null)
        {
            return ToResult(error);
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

        using var client = clients.CreateClient(HttpClientName);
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
        IHttpClientFactory clients,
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
            return ToResult(error);
        }

        using var msg = CreateRequest(HttpMethod.Post, target!, "apps/launch");
        msg.Content = JsonContent.Create(request);
        return await SendActionAsync(msg, clients, ct);
    }

    private static async Task<IResult> TerminateAppAsync(
        Guid id,
        AndroidAppActionRequest request,
        SessionService sessions,
        IHttpClientFactory clients,
        CancellationToken ct)
    {
        if (!AndroidAppNameValidator.IsValidPackageName(request.PackageName))
        {
            return TypedResults.BadRequest(new ProblemDetails { Detail = "Invalid Android package name." });
        }

        var (target, error) = await ResolveLiveAndroidAsync(id, sessions, ct);
        if (error is not null)
        {
            return ToResult(error);
        }

        using var msg = CreateRequest(HttpMethod.Post, target!, "apps/terminate");
        msg.Content = JsonContent.Create(request);
        return await SendActionAsync(msg, clients, ct);
    }

    private static async Task<IResult> InspectAppAsync(
        Guid id,
        string packageName,
        SessionService sessions,
        IHttpClientFactory clients,
        CancellationToken ct)
    {
        if (!AndroidAppNameValidator.IsValidPackageName(packageName))
        {
            return TypedResults.BadRequest(new ProblemDetails { Detail = "Invalid Android package name." });
        }

        var (target, error) = await ResolveLiveAndroidAsync(id, sessions, ct);
        if (error is not null)
        {
            return ToResult(error);
        }

        using var msg = CreateRequest(HttpMethod.Get, target!, $"apps/{Uri.EscapeDataString(packageName)}");
        using var client = clients.CreateClient(HttpClientName);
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
        IHttpClientFactory clients,
        CancellationToken ct)
    {
        if (!AndroidAppNameValidator.IsValidPackageName(packageName))
        {
            return TypedResults.BadRequest(new ProblemDetails { Detail = "Invalid Android package name." });
        }

        var (target, error) = await ResolveLiveAndroidAsync(id, sessions, ct);
        if (error is not null)
        {
            return ToResult(error);
        }

        using var msg = CreateRequest(HttpMethod.Delete, target!, $"apps/{Uri.EscapeDataString(packageName)}");
        return await SendActionAsync(msg, clients, ct);
    }

    private static async Task<IResult> CaptureLogcatAsync(
        Guid id,
        int? lines,
        SessionService sessions,
        IHttpClientFactory clients,
        CancellationToken ct)
    {
        var (target, error) = await ResolveLiveAndroidAsync(id, sessions, ct);
        if (error is not null)
        {
            return ToResult(error);
        }

        var action = lines is > 0 ? $"logcat?lines={Math.Clamp(lines.Value, 100, 20000)}" : "logcat";
        using var msg = CreateRequest(HttpMethod.Post, target!, action);
        using var client = clients.CreateClient(HttpClientName);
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
        IHttpClientFactory clients,
        CancellationToken ct)
    {
        var (target, error) = await ResolveLiveAndroidAsync(id, sessions, ct);
        if (error is not null)
        {
            return ToResult(error);
        }

        using var msg = CreateRequest(HttpMethod.Get, target!, "recording");
        using var client = clients.CreateClient(HttpClientName);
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
        IHttpClientFactory clients,
        CancellationToken ct)
    {
        var (target, error) = await ResolveLiveAndroidAsync(id, sessions, ct);
        if (error is not null)
        {
            return ToResult(error);
        }

        using var msg = CreateRequest(HttpMethod.Post, target!, "recording/start");
        msg.Content = JsonContent.Create(request ?? new AndroidRecordingStartRequest());
        using var client = clients.CreateClient(HttpClientName);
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
        IHttpClientFactory clients,
        CancellationToken ct)
    {
        var (target, error) = await ResolveLiveAndroidAsync(id, sessions, ct);
        if (error is not null)
        {
            return ToResult(error);
        }

        using var msg = CreateRequest(HttpMethod.Post, target!, "recording/stop");
        using var client = clients.CreateClient(HttpClientName);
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

    private static async Task<IResult> SendActionAsync(
        HttpRequestMessage msg,
        IHttpClientFactory clients,
        CancellationToken ct)
    {
        using var client = clients.CreateClient(HttpClientName);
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

    private static async Task<(GatewayTarget? Target, LookupError? Error)> ResolveLiveAndroidAsync(
        Guid id,
        SessionService sessions,
        CancellationToken ct)
    {
        var session = await sessions.GetAsync(id, ct);
        if (session is null)
        {
            return (null, new LookupError(StatusCodes.Status404NotFound, null));
        }

        if (!string.Equals(session.Engine, nameof(SessionEngine.Android), StringComparison.OrdinalIgnoreCase))
        {
            return (null, new LookupError(StatusCodes.Status400BadRequest, "This endpoint is only supported for Android sessions."));
        }

        var target = await sessions.FindLiveTargetAsync(id, ct);
        if (target is null)
        {
            return (null, new LookupError(StatusCodes.Status409Conflict, "The Android session is not ready or has no live node gateway."));
        }

        return (target, null);
    }

    private static IResult ToResult(LookupError error) => error.StatusCode switch
    {
        StatusCodes.Status404NotFound => TypedResults.NotFound(),
        StatusCodes.Status400BadRequest => TypedResults.BadRequest(new ProblemDetails { Detail = error.Detail }),
        _ => TypedResults.Problem(error.Detail, statusCode: error.StatusCode),
    };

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
