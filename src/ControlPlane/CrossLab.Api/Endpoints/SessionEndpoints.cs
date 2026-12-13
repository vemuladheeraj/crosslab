using CrossLab.Api.Gateway;
using CrossLab.Application.Nodes;
using CrossLab.Application.Sessions;
using CrossLab.Contracts;
using CrossLab.Contracts.Sessions;
using Microsoft.AspNetCore.Http.HttpResults;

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
        group.MapGet("/{id:guid}/artifacts/{artifactId:guid}", DownloadArtifactAsync).WithName("DownloadSessionArtifact");
        group.MapPost("/{id:guid}/screenshots", CaptureScreenshotAsync).WithName("CaptureScreenshot");
        group.MapGet("/{id:guid}/connection", ConnectAsync).WithName("GetSessionConnection");
        group.MapGet("/{id:guid}/viewer", ViewAsync).ExcludeFromDescription();

        app.MapPost($"{ApiRoutes.Nodes}/{{id:guid}}/sessions/sync", SyncAsync)
            .WithName("SyncNodeSessions")
            .WithTags("Nodes");

        return app;
    }

    private static async Task<Ok<IReadOnlyList<SessionDto>>> ListAsync(SessionService sessions, CancellationToken ct) =>
        TypedResults.Ok(await sessions.ListAsync(ct));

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
        Guid id, SessionService sessions, CancellationToken ct)
    {
        if (await sessions.GetAsync(id, ct) is null)
        {
            return TypedResults.NotFound();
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
        if (await sessions.GetAsync(id, ct) is null)
        {
            return TypedResults.NotFound();
        }

        if (await sessions.FindLiveTargetAsync(id, ct) is not { } target)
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
}
