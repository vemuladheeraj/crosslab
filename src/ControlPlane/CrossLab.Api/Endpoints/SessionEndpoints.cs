using CrossLab.Api.Access;
using CrossLab.Api.Gateway;
using CrossLab.Application;
using CrossLab.Application.Abstractions;
using CrossLab.Application.Nodes;
using CrossLab.Application.Sessions;
using CrossLab.Contracts;
using CrossLab.Contracts.Sessions;
using CrossLab.Domain.Identity;
using CrossLab.Domain.Sessions;
using CrossLab.Infrastructure.Gateway;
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
            .WithName("ListEnvironments").Require(Permissions.SessionsView)
            .WithTags("Environments");

        var group = app.MapGroup(ApiRoutes.Sessions).WithTags("Sessions");
        group.MapGet("/", ListAsync).WithName("ListSessions").Require(Permissions.SessionsView);
        group.MapPost("/", CreateAsync).WithName("CreateSession").Require(Permissions.SessionsCreate)
            .Produces<CreateSessionResponse>(StatusCodes.Status201Created);
        group.MapGet("/{id:guid}", GetAsync).WithName("GetSession").Require(Permissions.SessionsView);
        group.MapPut("/{id:guid}/network", SetNetworkAsync).WithName("SetSessionNetwork").Require(Permissions.SessionsControl)
            .Produces<SessionDto>();
        group.MapPost("/{id:guid}/stop", StopAsync).WithName("StopSession").Require(Permissions.SessionsControl);
        group.MapGet("/{id:guid}/events", ListEventsAsync).WithName("ListSessionEvents").Require(Permissions.SessionsView);
        group.MapGet("/{id:guid}/artifacts", ListArtifactsAsync).WithName("ListSessionArtifacts").Require(Permissions.SessionsView);
        group.MapPost("/{id:guid}/artifacts", UploadClientArtifactAsync)
            .WithName("UploadSessionArtifact").Require(Permissions.SessionsControl)
            .Accepts<Stream>("application/octet-stream", "*/*").Produces<ArtifactDto>()
            .WithMetadata(new RequestSizeLimitAttribute(500L * 1024 * 1024));
        group.MapGet("/{id:guid}/artifacts/{artifactId:guid}", DownloadArtifactAsync).WithName("DownloadSessionArtifact").Require(Permissions.SessionsView)
            .Produces<Stream>(StatusCodes.Status200OK, "application/octet-stream");
        group.MapPost("/{id:guid}/screenshots", CaptureScreenshotAsync).WithName("CaptureScreenshot").Require(Permissions.SessionsControl)
            .Produces<ArtifactDto>();
        group.MapGet("/{id:guid}/connection", ConnectAsync).WithName("GetSessionConnection").Require(Permissions.SessionsControl)
            .Produces<SessionConnectionDto>();
        group.MapGet("/{id:guid}/viewer", ViewAsync).ExcludeFromDescription().Allow(AccessKind.OwnSecret);

        app.MapPost($"{ApiRoutes.Nodes}/{{id:guid}}/sessions/sync", SyncAsync)
            .WithName("SyncNodeSessions").Allow(AccessKind.OwnSecret)
            .WithTags("Nodes");
        app.MapPost($"{ApiRoutes.Nodes}/{{id:guid}}/sessions/{{sessionId:guid}}/artifacts", UploadNodeArtifactAsync)
            .WithName("UploadNodeSessionArtifact").Allow(AccessKind.OwnSecret)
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
        Guid? projectId = null,
        DateTimeOffset? before = null,
        CancellationToken ct = default) =>
        TypedResults.Ok(await sessions.ListFilteredAsync(new SessionQuery(state, browser, engine, testRunId, limit, projectId, before), ct));

    private static async Task<IResult> CreateAsync(
        CreateSessionRequest request, SessionService sessions, HttpContext http, CancellationToken ct)
    {
        var result = await sessions.CreateAsync(request, ct);
        if (result.Error is { } error)
        {
            return error.ToHttp();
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

    private static async Task<IResult> SetNetworkAsync(
        Guid id, SetNetworkProfileRequest request, SessionService sessions, CancellationToken ct)
    {
        var profile = NetworkProfiles.Find(request.Profile);
        return profile is null && !string.IsNullOrWhiteSpace(request.Profile) && request.Profile != NetworkProfiles.None
            ? Error.Invalid("profile", $"Choose from: {string.Join(", ", NetworkProfiles.All.Select(p => p.Name))}, {NetworkProfiles.None}.").ToHttp()
            : (await sessions.SetNetworkProfileAsync(id, profile, ct)).ToHttp();
    }

    private static async Task<ApiResult<SessionDto>> StopAsync(Guid id, SessionService sessions, CancellationToken ct) =>
        (await sessions.StopAsync(id, ct)).ToHttp();

    private static async Task<Results<Ok<IReadOnlyList<SessionEventDto>>, NotFound>> ListEventsAsync(
        Guid id, SessionService sessions, CancellationToken ct) =>
        await sessions.ListEventsAsync(id, ct) is { } events ? TypedResults.Ok(events) : TypedResults.NotFound();

    private static async Task<Results<Ok<IReadOnlyList<ArtifactDto>>, NotFound>> ListArtifactsAsync(
        Guid id, SessionService sessions, ArtifactService artifacts, CancellationToken ct) =>
        await sessions.GetAsync(id, ct) is null
            ? TypedResults.NotFound()
            : TypedResults.Ok(await artifacts.ListAsync(id, ct));

    private static async Task<Results<FileStreamHttpResult, NotFound, ProblemHttpResult>> DownloadArtifactAsync(
        Guid id, Guid artifactId, ArtifactService artifacts, HttpContext http, CancellationToken ct)
    {
        try
        {
            if (await artifacts.OpenAsync(id, artifactId, ct) is not { } found)
            {
                return TypedResults.NotFound();
            }

            // Evidence comes from untrusted pages: always download, never render in our origin.
            http.Response.Headers.XContentTypeOptions = "nosniff";
            return TypedResults.File(found.Content, found.Artifact.ContentType, found.Artifact.FileName);
        }
        catch (ArtifactUnreadableException ex)
        {
            return TypedResults.Problem(ex.Message, statusCode: StatusCodes.Status500InternalServerError);
        }
    }

    private static async Task<IResult> CaptureScreenshotAsync(
        Guid id, SessionService sessions, NodeConnections nodes, CancellationToken ct)
    {
        var session = await sessions.FindControllableAsync(id, ct);
        if (session.Error is { } error)
        {
            return error.ToHttp();
        }

        if (session.Value!.Engine == SessionEngine.Android)
        {
            var target = await sessions.FindLiveTargetAsync(id, ct);
            if (target is null)
            {
                return TypedResults.Problem(
                    "No screenshot is available. The Android session must be ready on a node with a live gateway.",
                    statusCode: StatusCodes.Status409Conflict);
            }

            var png = await AndroidSessionEndpoints.TryCaptureScreenshotAsync(id, target, nodes, ct);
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

    private static async Task<IResult> ConnectAsync(
        Guid id, SessionService sessions, ViewerTickets tickets, HttpContext http, CancellationToken ct)
    {
        // VNC has one password that also allows input, so watching needs the right to control.
        var session = await sessions.FindControllableAsync(id, ct);
        if (session.Error is { } error)
        {
            return error.ToHttp();
        }

        // Android devices stream through their own endpoint, see AndroidStreamEndpoints.
        if (session.Value!.Engine == SessionEngine.Android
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

    private static async Task<IResult> UploadClientArtifactAsync(
        Guid id,
        string? kind,
        string? fileName,
        HttpContext http,
        SessionService sessions,
        ArtifactService artifacts,
        CancellationToken ct)
    {
        if (!TryParseArtifactKind(kind ?? http.Request.Headers[CrossLabHeaders.ArtifactKind].ToString(), out var parsed))
        {
            return TypedResults.BadRequest(new ProblemDetails { Detail = "Specify a valid artifact kind." });
        }

        // Checked before the body is read, so that nobody can send evidence that will be refused.
        if ((await sessions.FindControllableAsync(id, ct)).Error is { } error)
        {
            return error.ToHttp();
        }

        return await sessions.UploadArtifactAsync(id, parsed, http.Request.Body, fileName, ct) is { } artifact
            ? TypedResults.Ok(artifact)
            : TypedResults.BadRequest(new ProblemDetails { Detail = SizeProblem(artifacts, parsed) });
    }

    private static async Task<Results<Ok<ArtifactDto>, UnauthorizedHttpResult, NotFound, BadRequest<ProblemDetails>>> UploadNodeArtifactAsync(
        Guid id,
        Guid sessionId,
        string? kind,
        string? fileName,
        HttpContext http,
        NodeSessionSyncService sync,
        ArtifactService artifacts,
        CancellationToken ct)
    {
        if (!TryParseArtifactKind(kind ?? http.Request.Headers[CrossLabHeaders.ArtifactKind].ToString(), out var parsed))
        {
            return TypedResults.BadRequest(new ProblemDetails { Detail = "Specify a valid artifact kind." });
        }

        // The node proves itself before a single byte of the body is read.
        var (outcome, artifact) = await sync.UploadArtifactAsync(
            id, NodeEndpoints.ReadBearerToken(http), sessionId, parsed, http.Request.Body, fileName, ct);
        return outcome switch
        {
            HeartbeatOutcome.Accepted when artifact is not null => TypedResults.Ok(artifact),
            HeartbeatOutcome.Accepted => TypedResults.BadRequest(new ProblemDetails { Detail = SizeProblem(artifacts, parsed) }),
            HeartbeatOutcome.UnknownNode => TypedResults.NotFound(),
            _ => TypedResults.Unauthorized(),
        };
    }

    private static bool TryParseArtifactKind(string? raw, out ArtifactKind kind) =>
        Enum.TryParse(raw, ignoreCase: true, out kind) && Enum.IsDefined(kind);

    private static string SizeProblem(ArtifactService artifacts, ArtifactKind kind) =>
        $"Artifact must not be empty and must not exceed {artifacts.MaxBytesFor(kind)} bytes.";
}
