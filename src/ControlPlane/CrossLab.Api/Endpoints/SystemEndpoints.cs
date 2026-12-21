using System.Reflection;
using CrossLab.Api.Access;
using CrossLab.Contracts;
using CrossLab.Contracts.System;

namespace CrossLab.Api.Endpoints;

internal static class SystemEndpoints
{
    private static readonly string Version =
        typeof(SystemEndpoints).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? "0.0.0";

    public static IEndpointRouteBuilder MapSystemEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet(ApiRoutes.SystemInfo, (IHostEnvironment env, TimeProvider clock) =>
                TypedResults.Ok(new SystemInfoDto("CrossLab", Version, env.EnvironmentName, clock.GetUtcNow())))
            .WithName("GetSystemInfo")
            .WithTags("System")
            .Allow(AccessKind.Public);
        return app;
    }
}
