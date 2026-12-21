using CrossLab.Api.Access;
using CrossLab.Application.Operations;
using CrossLab.Application.Sessions;
using CrossLab.Contracts;
using CrossLab.Contracts.Operations;
using CrossLab.Domain.Identity;
using Microsoft.AspNetCore.Http.HttpResults;

namespace CrossLab.Api.Endpoints;

/// <summary>Session templates, diagnostics and extensions.</summary>
internal static class OperationsEndpoints
{
    public static IEndpointRouteBuilder MapOperationsEndpoints(this IEndpointRouteBuilder app)
    {
        var templates = app.MapGroup(ApiRoutes.Templates).WithTags("Templates");
        templates.MapGet("/", async (TemplateService service, CancellationToken ct) => TypedResults.Ok(await service.ListAsync(ct)))
            .WithName("ListTemplates").Require(Permissions.SessionsView);
        templates.MapGet("/{name}", GetAsync).WithName("GetTemplate").Require(Permissions.SessionsView);
        templates.MapGet("/{name}/versions", async (string name, TemplateService service, CancellationToken ct) =>
                TypedResults.Ok(await service.ListVersionsAsync(name, ct)))
            .WithName("ListTemplateVersions").Require(Permissions.SessionsView);
        templates.MapPut("/{name}", async (string name, SaveTemplateRequest request, TemplateService service, CancellationToken ct) =>
                (await service.SaveAsync(name, request, ct)).ToHttp())
            .WithName("SaveTemplate").Require(Permissions.TemplatesManage);
        templates.MapDelete("/{name}", async (string name, TemplateService service, CancellationToken ct) =>
                (await service.DeleteAsync(name, ct)).ToHttp())
            .WithName("DeleteTemplate").Require(Permissions.TemplatesManage);

        app.MapGet(ApiRoutes.Diagnostics, async (DiagnosticsService diagnostics, CancellationToken ct) =>
                TypedResults.Ok(await diagnostics.CheckAsync(ct)))
            .WithName("GetDiagnostics").WithTags("Operations").Require(Permissions.NodesView);
        app.MapGet(ApiRoutes.SupportBundle, async (SupportBundleService bundles, TimeProvider clock, HttpContext http, CancellationToken ct) =>
            {
                http.Response.Headers.CacheControl = "no-store";
                return TypedResults.File(await bundles.CreateAsync(ct), "application/zip", $"crosslab-support-{clock.GetUtcNow():yyyyMMdd-HHmmss}.zip");
            })
            .WithName("GetSupportBundle").WithTags("Operations").Require(Permissions.OrganizationManage)
            .Produces<Stream>(StatusCodes.Status200OK, "application/zip");

        app.MapGet(ApiRoutes.Extensions, (ExtensionCatalogue extensions) => TypedResults.Ok(extensions.List()))
            .WithName("ListExtensions").WithTags("Operations").Allow(AccessKind.PlatformAdmin);
        return app;
    }

    /// <param name="name"><c>name</c> or <c>name@version</c>.</param>
    private static async Task<Results<Ok<TemplateDto>, NotFound>> GetAsync(string name, TemplateService service, CancellationToken ct) =>
        await service.ResolveAsync(name, ct) is { } template ? TypedResults.Ok(template) : TypedResults.NotFound();
}
