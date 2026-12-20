using CrossLab.Api.Gateway;
using CrossLab.Application.Nodes;
using CrossLab.Application.Sessions;
using CrossLab.Contracts;
using CrossLab.Contracts.Sessions;
using CrossLab.Domain.Sessions;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace CrossLab.Api.Endpoints;

internal static class SessionEndpoints
{
    public static IEndpointRouteBuilder MapSessionEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet(ApiRoutes.Environments, async (SessionService sessions, CancellationToken ct) =>
                TypedResults.Ok(await sessions.ListEnvironmentsAsync(ct)))
            .WithName("ListEnvironments")
            .WithTags("Environments");

        var group = app.MapGroup(ApiRoutes.Sessions).WithTags("Sessions");
        group.MapGet("/", ListAsync).WithName("ListSessions");
        group.MapPost("/", CreateAsync).WithName("CreateSession");
        group.MapGet("/{id:guid}", GetAsync).WithName("GetSession");
        group.MapPost("/{id:guid}/stop", StopAsync).WithName("StopSession");
        group.MapGet("/{id:guid}/events", ListEventsAsync).WithName("ListSessionEvents");
        group.MapGet("/{id:guid}/artifacts", ListArtifactsAsync).WithName("ListSessionArtifacts");
        group.MapPost("/{id:guid}/artifacts", UploadClientArtifactAsync)
            .WithName("UploadSessionArtifact")
            .WithMetadata(new RequestSizeLimitAttribute(500L * 1024 * 1024));
        group.MapGet("/{id:guid}/artifacts/{artifactId:guid}", DownloadArtifactAsync).WithName("DownloadSessionArtifact");
        group.MapPost("/{id:guid}/screenshots", CaptureScreenshotAsync).WithName("CaptureScreenshot");
        group.MapGet("/{id:guid}/connection", ConnectAsync).WithName("GetSessionConnection");
        group.MapGet("/{id:guid}/viewer", ViewAsync).ExcludeFromDescription();

        app.MapPost($"{ApiRoutes.Nodes}/{{id:guid}}/sessions/sync", SyncAsync)
            .WithName("SyncNodeSessions")
            .WithTags("Nodes");
        app.MapPost($"{ApiRoutes.Nodes}/{{id:guid}}/sessions/{{sessionId:guid}}/artifacts", UploadNodeArtifactAsync)
            .WithName("UploadNodeSessionArtifact")
            .WithTags("Nodes")
            .WithMetadata(new RequestSizeLimitAttribute(500L * 1024 * 1024));

        return app;
    }

    private static async Task<Ok<IReadOnlyList<SessionDto>>> ListAsync(
        SessionService sessions,
        string? state = null,
        string? browser = null,
        string? engine = null,
        Guid? testRunId = null,
        int limit = 200,
        CancellationToken ct = default) =>
        TypedResults.Ok(await sessions.ListFilteredAsync(new SessionQuery(state, browser, engine, testRunId, limit), ct));

    private static async Task<Results<Created<CreateSessionResponse>, ValidationProblem, ProblemHttpResult>> CreateAsync(
        CreateSessionRequest request, SessionService sessions, HttpContext http, CancellationToken ct)
    {
        var result = await sessions.CreateAsync(request, ct);
        if (result.LimitReached)
        {
            return TypedResults.Problem(
                "The maximum number of active sessions is running. Stop one and try again.",
                statusCode: StatusCodes.Status429TooManyRequests);
        }

        if (result.Errors is not null)
        {
            return TypedResults.ValidationProblem(result.Errors);
        }

        http.Response.Headers.CacheControl = "no-store";
        return TypedResults.Created($"/{ApiRoutes.Sessions}/{result.Response!.Session.Id}", result.Response);
    }

    private static async Task<Results<Ok<SessionDto>, NotFound>> GetAsync(Guid id, SessionService sessions, CancellationToken ct) =>
        await sessions.GetAsync(id, ct) is { } session ? TypedResults.Ok(session) : TypedResults.NotFound();

    private static async Task<Results<Ok<SessionDto>, NotFound>> StopAsync(Guid id, SessionService sessions, CancellationToken ct) =>
        await sessions.StopAsync(id, ct) is { } session ? TypedResults.Ok(session) : TypedResults.NotFound();

    private static async Task<Results<Ok<IReadOnlyList<SessionEventDto>>, NotFound>> ListEventsAsync(
        Guid id, SessionService sessions, CancellationToken ct) =>
        await sessions.ListEventsAsync(id, ct) is { } events ? TypedResults.Ok(events) : TypedResults.NotFound();

    private static async Task<Results<Ok<IReadOnlyList<ArtifactDto>>, NotFound>> ListArtifactsAsync(
        Guid id, SessionService sessions, ArtifactService artifacts, CancellationToken ct) =>
        await sessions.GetAsync(id, ct) is null
            ? TypedResults.NotFound()
            : TypedResults.Ok(await artifacts.ListAsync(id, ct));

    private static async Task<Results<FileStreamHttpResult, NotFound>> DownloadArtifactAsync(
        Guid id, Guid artifactId, ArtifactService artifacts, HttpContext http, CancellationToken ct)
    {
        if (await artifacts.OpenAsync(id, artifactId, ct) is not { } found)
        {
            return TypedResults.NotFound();
        }

        // Evidence comes from untrusted pages: always download, never render in our origin.
        http.Response.Headers.XContentTypeOptions = "nosniff";
        return TypedResults.File(found.Content, found.Artifact.ContentType, found.Artifact.FileName);
    }

    private static async Task<Results<Ok<ArtifactDto>, NotFound, ProblemHttpResult>> CaptureScreenshotAsync(
        Guid id, SessionService sessions, IHttpClientFactory clients, CancellationToken ct)
    {
        var session = await sessions.GetAsync(id, ct);
        if (session is null)
        {
            return TypedResults.NotFound();
        }

        if (string.Equals(session.Engine, nameof(SessionEngine.Android), StringComparison.OrdinalIgnoreCase))
        {
            var target = await sessions.FindLiveTargetAsync(id, ct);
            if (target is null)
            {
                return TypedResults.Problem(
                    "No screenshot is available. The Android session must be ready on a node with a live gateway.",
                    statusCode: StatusCodes.Status409Conflict);
            }

            var png = await AndroidSessionEndpoints.TryCaptureScreenshotAsync(id, target, clients, ct);
            if (png is null)
            {
                return TypedResults.Problem(
                    "Could not capture a screenshot from the Android emulator.",
                    statusCode: StatusCodes.Status409Conflict);
            }

            return await sessions.UploadArtifactAsync(id, ArtifactKind.Screenshot, png, null, ct) is { } shot
                ? TypedResults.Ok(shot)
                : TypedResults.Problem("Could not store screenshot artifact.", statusCode: StatusCodes.Status500InternalServerError);
        }

        return await sessions.CaptureScreenshotAsync(id, ct) is { } artifact
            ? TypedResults.Ok(artifact)
            : TypedResults.Problem(
                "No screenshot is available. The session must be running and a WebDriver session must exist.",
                statusCode: StatusCodes.Status409Conflict);
    }

    private static async Task<Results<Ok<SessionConnectionDto>, NotFound, ProblemHttpResult>> ConnectAsync(
        Guid id, SessionService sessions, ViewerTickets tickets, HttpContext http, CancellationToken ct)
    {
        var session = await sessions.GetAsync(id, ct);
        if (session is null)
        {
            return TypedResults.NotFound();
        }

        // Android sessions have a gateway for automation, but no screen to watch.
        if (string.Equals(session.Engine, nameof(SessionEngine.Android), StringComparison.OrdinalIgnoreCase)
            || await sessions.FindLiveTargetAsync(id, ct) is not { } target)
        {
            return TypedResults.Problem("The session has no live browser.", statusCode: StatusCodes.Status409Conflict);
        }

        var (ticket, expires) = tickets.Issue(id);
        http.Response.Headers.CacheControl = "no-store";
        return TypedResults.Ok(new SessionConnectionDto(
            $"/{ApiRoutes.Sessions}/{id}/viewer?ticket={ticket}",
            SessionSecrets.VncPassword(target.RuntimeSecret),
            expires));
    }

    private static async Task ViewAsync(
        Guid id, string? ticket, HttpContext context, SessionService sessions, ViewerTickets tickets, GatewayForwarder forwarder)
    {
        if (!tickets.IsValid(id, ticket))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        if (await sessions.FindLiveTargetAsync(id, context.RequestAborted) is not { } target)
        {
            context.Response.StatusCode = StatusCodes.Status409Conflict;
            return;
        }

        await sessions.MarkViewedAsync(id, context.RequestAborted);
        await forwarder.ForwardAsync(context, target, GatewayRoutes.Viewer(id));
    }

    private static async Task<Results<Ok<NodeSyncResponse>, UnauthorizedHttpResult, NotFound>> SyncAsync(
        Guid id, NodeSyncRequest request, HttpContext http, NodeSessionSyncService sync, CancellationToken ct)
    {
        var result = await sync.SyncAsync(id, NodeEndpoints.ReadBearerToken(http), request, ct);
        return result.Outcome switch
        {
            HeartbeatOutcome.Accepted => TypedResults.Ok(result.Response!),
            HeartbeatOutcome.UnknownNode => TypedResults.NotFound(),
            _ => TypedResults.Unauthorized(),
        };
    }

    private static async Task<Results<Ok<ArtifactDto>, NotFound, BadRequest<ProblemDetails>>> UploadClientArtifactAsync(
        Guid id,
        string? kind,
        string? fileName,
        HttpContext http,
        SessionService sessions,
        IOptions<ArtifactOptions> artifactOptions,
        CancellationToken ct)
    {
        if (!TryParseArtifactKind(kind ?? http.Request.Headers[CrossLabHeaders.ArtifactKind].ToString(), out var parsed))
        {
            return TypedResults.BadRequest(new ProblemDetails { Detail = "Specify a valid artifact kind." });
        }

        var maxBytes = parsed is ArtifactKind.Video or ArtifactKind.PlaywrightTrace
            ? artifactOptions.Value.MaxVideoSizeBytes
            : artifactOptions.Value.MaxSizeBytes;
        var bytes = await ReadBoundedBodyAsync(http.Request.Body, maxBytes, ct);
        if (bytes is null)
        {
            return TypedResults.BadRequest(new ProblemDetails { Detail = $"Artifact exceeds maximum allowed size ({maxBytes} bytes)." });
        }

        if (bytes.Length == 0)
        {
            return TypedResults.BadRequest(new ProblemDetails { Detail = "Artifact body must not be empty." });
        }

        return await sessions.UploadArtifactAsync(id, parsed, bytes, fileName, ct) is { } artifact
            ? TypedResults.Ok(artifact)
            : TypedResults.NotFound();
    }

    private static async Task<Results<Ok<ArtifactDto>, UnauthorizedHttpResult, NotFound, BadRequest<ProblemDetails>>> UploadNodeArtifactAsync(
        Guid id,
        Guid sessionId,
        string? kind,
        string? fileName,
        HttpContext http,
        NodeSessionSyncService sync,
        IOptions<ArtifactOptions> artifactOptions,
        CancellationToken ct)
    {
        if (!TryParseArtifactKind(kind ?? http.Request.Headers[CrossLabHeaders.ArtifactKind].ToString(), out var parsed))
        {
            return TypedResults.BadRequest(new ProblemDetails { Detail = "Specify a valid artifact kind." });
        }

        var maxBytes = parsed is ArtifactKind.Video or ArtifactKind.PlaywrightTrace
            ? artifactOptions.Value.MaxVideoSizeBytes
            : artifactOptions.Value.MaxSizeBytes;
        var bytes = await ReadBoundedBodyAsync(http.Request.Body, maxBytes, ct);
        if (bytes is null || bytes.Length == 0)
        {
            return TypedResults.BadRequest(new ProblemDetails { Detail = $"Artifact must be non-empty and at most {maxBytes} bytes." });
        }

        var (outcome, artifact) = await sync.UploadArtifactAsync(
            id, NodeEndpoints.ReadBearerToken(http), sessionId, parsed, bytes, fileName, ct);
        return outcome switch
        {
            HeartbeatOutcome.Accepted when artifact is not null => TypedResults.Ok(artifact),
            HeartbeatOutcome.Accepted => TypedResults.BadRequest(new ProblemDetails { Detail = "Artifact could not be stored." }),
            HeartbeatOutcome.UnknownNode => TypedResults.NotFound(),
            _ => TypedResults.Unauthorized(),
        };
    }

    private static bool TryParseArtifactKind(string? raw, out ArtifactKind kind) =>
        Enum.TryParse(raw, ignoreCase: true, out kind) && Enum.IsDefined(kind);

    private static async Task<byte[]?> ReadBoundedBodyAsync(Stream body, int maxBytes, CancellationToken ct)
    {
        using var memory = new MemoryStream();
        var buffer = new byte[81920];
        while (true)
        {
            var read = await body.ReadAsync(buffer, ct);
            if (read == 0)
            {
                return memory.ToArray();
            }

            if (memory.Length + read > maxBytes)
            {
                return null;
            }

            memory.Write(buffer, 0, read);
        }
    }
}
