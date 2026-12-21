using CrossLab.Api.Access;
using CrossLab.Application.Sessions;
using CrossLab.Contracts;
using CrossLab.Contracts.Sessions;
using CrossLab.Domain.Identity;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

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
        group.MapPost("/{id:guid}/results", ImportAsync).WithName("ImportTestResults").Require(Permissions.RunsWrite)
            .Accepts<Stream>("application/octet-stream", "*/*")
            .WithMetadata(new RequestSizeLimitAttribute(TestReportParser.MaxBytes));
        group.MapGet("/{id:guid}/results", ListResultsAsync).WithName("ListTestResults").Require(Permissions.RunsView);
        group.MapGet("/{id:guid}/compare/{baseId:guid}", async (Guid id, Guid baseId, TestResultService results, CancellationToken ct) =>
                (await results.CompareAsync(baseId, id, ct)).ToHttp())
            .WithName("CompareTestRuns").Require(Permissions.RunsView);
        return app;
    }

    /// <summary>The body is the report file itself, so CI can send it with one curl command.</summary>
    private static async Task<ApiResult<ImportResultsResponse>> ImportAsync(
        Guid id, HttpContext http, TestResultService results, string? format = null, string? fileName = null, CancellationToken ct = default)
    {
        using var content = new MemoryStream();
        await http.Request.Body.CopyToAsync(content, ct);
        return (await results.ImportAsync(id, content.GetBuffer().AsMemory(0, (int)content.Length), format, fileName, ct)).ToHttp();
    }

    private static async Task<Results<Ok<TestResultPageDto>, NotFound>> ListResultsAsync(
        Guid id, TestResultService results, string? outcome = null, string? category = null, string? search = null,
        int offset = 0, int limit = 100, CancellationToken ct = default) =>
        await results.ListAsync(id, outcome, category, search, offset, limit, ct) is { } page ? TypedResults.Ok(page) : TypedResults.NotFound();

    private static async Task<Ok<IReadOnlyList<TestRunDto>>> ListAsync(
        TestRunService runs, int limit = 50, string? status = null, string? branch = null, string? search = null,
        Guid? projectId = null, DateTimeOffset? before = null, CancellationToken ct = default) =>
        TypedResults.Ok(await runs.ListAsync(new TestRunQuery(status, branch, search, projectId, before, limit), ct));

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
