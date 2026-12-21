using CrossLab.Api.Access;
using CrossLab.Application.Sessions;
using CrossLab.Contracts;
using CrossLab.Contracts.Sessions;
using CrossLab.Domain.Identity;
using Microsoft.AspNetCore.Http.HttpResults;

namespace CrossLab.Api.Endpoints;

internal static class TestRunEndpoints
{
    public static IEndpointRouteBuilder MapTestRunEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup(ApiRoutes.Runs).WithTags("Test Runs");
        group.MapGet("/", ListAsync).WithName("ListTestRuns").Require(Permissions.RunsView);
        group.MapPost("/", CreateAsync).WithName("CreateTestRun").Require(Permissions.RunsWrite);
        group.MapGet("/{id:guid}", GetAsync).WithName("GetTestRun").Require(Permissions.RunsView);
        group.MapPost("/{id:guid}/complete", CompleteAsync).WithName("CompleteTestRun").Require(Permissions.RunsWrite);
        return app;
    }

    private static async Task<Ok<IReadOnlyList<TestRunDto>>> ListAsync(
        TestRunService runs, int limit = 50, CancellationToken ct = default) =>
        TypedResults.Ok(await runs.ListAsync(limit, ct));

    private static async Task<Results<Created<TestRunDto>, ValidationProblem>> CreateAsync(
        CreateTestRunRequest request, TestRunService runs, CancellationToken ct)
    {
        var result = await runs.CreateAsync(request, ct);
        if (result.Errors is not null)
        {
            return TypedResults.ValidationProblem(result.Errors);
        }

        return TypedResults.Created($"/{ApiRoutes.Runs}/{result.Run!.Id}", result.Run);
    }

    private static async Task<Results<Ok<TestRunDetailDto>, NotFound>> GetAsync(
        Guid id, TestRunService runs, CancellationToken ct) =>
        await runs.GetAsync(id, ct) is { } run ? TypedResults.Ok(run) : TypedResults.NotFound();

    private static async Task<Results<Ok<TestRunDto>, NotFound>> CompleteAsync(
        Guid id, CompleteTestRunRequest? request, TestRunService runs, CancellationToken ct) =>
        await runs.CompleteAsync(id, request, ct) is { } run ? TypedResults.Ok(run) : TypedResults.NotFound();
}
