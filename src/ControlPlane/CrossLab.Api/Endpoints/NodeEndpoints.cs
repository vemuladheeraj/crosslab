using CrossLab.Application.Nodes;
using CrossLab.Contracts;
using CrossLab.Contracts.Nodes;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace CrossLab.Api.Endpoints;

internal static class NodeEndpoints
{
    public static IEndpointRouteBuilder MapNodeEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup(ApiRoutes.Nodes).WithTags("Nodes");

        group.MapGet("/", ListNodesAsync).WithName("ListNodes");
        group.MapGet("/{id:guid}", GetNodeAsync).WithName("GetNode");
        group.MapPost("/register", RegisterNodeAsync).WithName("RegisterNode");
        group.MapPost("/{id:guid}/heartbeat", HeartbeatAsync).WithName("NodeHeartbeat");
        group.MapPost("/{id:guid}/drain", DrainNodeAsync).WithName("DrainNode");
        group.MapPost("/{id:guid}/undrain", UndrainNodeAsync).WithName("UndrainNode");

        return app;
    }

    private static async Task<Ok<IReadOnlyList<NodeDto>>> ListNodesAsync(NodeService nodes, CancellationToken ct) =>
        TypedResults.Ok(await nodes.ListAsync(ct));

    private static async Task<Results<Ok<NodeDto>, NotFound>> GetNodeAsync(Guid id, NodeService nodes, CancellationToken ct) =>
        await nodes.GetAsync(id, ct) is { } node ? TypedResults.Ok(node) : TypedResults.NotFound();

    private static async Task<Results<Ok<RegisterNodeResponse>, UnauthorizedHttpResult, ValidationProblem>> RegisterNodeAsync(
        [FromHeader(Name = CrossLabHeaders.RegistrationToken)] string? registrationToken,
        RegisterNodeRequest request,
        NodeService nodes,
        CancellationToken ct)
    {
        if (!nodes.IsValidRegistrationToken(registrationToken))
        {
            return TypedResults.Unauthorized();
        }

        var errors = RegisterNodeRequestValidator.Validate(request);
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        return TypedResults.Ok(await nodes.RegisterAsync(request, ct));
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

    private static async Task<Results<Ok<NodeDto>, NotFound>> DrainNodeAsync(Guid id, NodeService nodes, CancellationToken ct) =>
        await nodes.DrainAsync(id, ct) is { } node ? TypedResults.Ok(node) : TypedResults.NotFound();

    private static async Task<Results<Ok<NodeDto>, NotFound>> UndrainNodeAsync(Guid id, NodeService nodes, CancellationToken ct) =>
        await nodes.UndrainAsync(id, ct) is { } node ? TypedResults.Ok(node) : TypedResults.NotFound();

    internal static string? ReadBearerToken(HttpContext http)
    {
        const string prefix = "Bearer ";
        var header = http.Request.Headers.Authorization.ToString();
        return header.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? header[prefix.Length..].Trim() : null;
    }
}
