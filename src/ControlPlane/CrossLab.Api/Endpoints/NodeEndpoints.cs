using CrossLab.Api.Access;
using CrossLab.Application.Nodes;
using CrossLab.Contracts;
using CrossLab.Contracts.Nodes;
using CrossLab.Domain.Identity;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace CrossLab.Api.Endpoints;

internal static class NodeEndpoints
{
    public static IEndpointRouteBuilder MapNodeEndpoints(this IEndpointRouteBuilder app)
    {
        var agent = app.MapGroup(ApiRoutes.Nodes).WithTags("Nodes").Allow(AccessKind.OwnSecret);
        agent.MapPost("/register", RegisterNodeAsync).WithName("RegisterNode");
        agent.MapPost("/{id:guid}/heartbeat", HeartbeatAsync).WithName("NodeHeartbeat");
        agent.MapPost("/{id:guid}/secret", RotateSecretAsync).WithName("RotateNodeSecret");

        var view = app.MapGroup(ApiRoutes.Nodes).WithTags("Nodes").Require(Permissions.NodesView);
        view.MapGet("/", async (NodeAdminService nodes, CancellationToken ct) => TypedResults.Ok(await nodes.ListAsync(ct))).WithName("ListNodes");
        view.MapGet("/{id:guid}", GetNodeAsync).WithName("GetNode");

        var manage = app.MapGroup(ApiRoutes.Nodes).WithTags("Nodes").Require(Permissions.NodesManage);
        manage.MapPost("/pairing-codes", async (NodeAdminService nodes, CancellationToken ct) =>
            TypedResults.Ok(await nodes.CreatePairingCodeAsync(ct))).WithName("CreatePairingCode");
        manage.MapPatch("/{id:guid}", async (Guid id, UpdateNodeRequest request, NodeAdminService nodes, CancellationToken ct) =>
            (await nodes.UpdateAsync(id, request, ct)).ToHttp()).WithName("UpdateNode");
        manage.MapPost("/{id:guid}/drain", async (Guid id, NodeAdminService nodes, CancellationToken ct) =>
            (await nodes.DrainAsync(id, ct)).ToHttp()).WithName("DrainNode");
        manage.MapPost("/{id:guid}/undrain", async (Guid id, NodeAdminService nodes, CancellationToken ct) =>
            (await nodes.UndrainAsync(id, ct)).ToHttp()).WithName("UndrainNode");
        manage.MapPost("/{id:guid}/maintenance", async (Guid id, NodeAdminService nodes, CancellationToken ct) =>
            (await nodes.StartMaintenanceAsync(id, ct)).ToHttp()).WithName("StartNodeMaintenance");
        manage.MapPost("/{id:guid}/rotate", async (Guid id, NodeAdminService nodes, CancellationToken ct) =>
            (await nodes.RotateAsync(id, ct)).ToHttp()).WithName("RequestNodeSecretRotation");
        manage.MapPost("/{id:guid}/revoke", async (Guid id, NodeAdminService nodes, CancellationToken ct) =>
            (await nodes.RevokeAsync(id, ct)).ToHttp()).WithName("RevokeNode");
        return app;
    }

    private static async Task<Results<Ok<NodeDto>, NotFound>> GetNodeAsync(Guid id, NodeAdminService nodes, CancellationToken ct) =>
        await nodes.GetAsync(id, ct) is { } node ? TypedResults.Ok(node) : TypedResults.NotFound();

    private static async Task<IResult> RegisterNodeAsync(
        [FromHeader(Name = CrossLabHeaders.RegistrationToken)] string? registrationToken,
        RegisterNodeRequest request,
        NodeService nodes,
        HttpContext http,
        CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        var errors = RegisterNodeRequestValidator.Validate(request);
        return errors.Count > 0 && !string.IsNullOrEmpty(registrationToken)
            ? TypedResults.ValidationProblem(errors)
            : (await nodes.RegisterAsync(request, registrationToken, ct)).ToHttp();
    }

    private static async Task<Results<Ok<NodeHeartbeatResponse>, UnauthorizedHttpResult, NotFound>> HeartbeatAsync(
        Guid id,
        NodeHeartbeatRequest request,
        HttpContext http,
        NodeService nodes,
        CancellationToken ct)
    {
        var result = await nodes.HeartbeatAsync(id, ReadBearerToken(http), request, ct);
        return result.Outcome switch
        {
            HeartbeatOutcome.Accepted => TypedResults.Ok(result.Response!),
            HeartbeatOutcome.UnknownNode => TypedResults.NotFound(),
            _ => TypedResults.Unauthorized(),
        };
    }

    private static async Task<Results<Ok<RotateNodeSecretResponse>, UnauthorizedHttpResult, NotFound>> RotateSecretAsync(
        Guid id, HttpContext http, NodeService nodes, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        var (outcome, response) = await nodes.RotateSecretAsync(id, ReadBearerToken(http), ct);
        return outcome switch
        {
            HeartbeatOutcome.Accepted => TypedResults.Ok(response!),
            HeartbeatOutcome.UnknownNode => TypedResults.NotFound(),
            _ => TypedResults.Unauthorized(),
        };
    }

    internal static string? ReadBearerToken(HttpContext http) => AccessMiddleware.ReadBearer(http);
}
