using CrossLab.Api.Access;

namespace CrossLab.Api.Mcp;

internal static class McpEndpoints
{
    public const string Path = "/mcp";

    public static IServiceCollection AddCrossLabMcp(this IServiceCollection services)
    {
        services
            .AddMcpServer(options => options.ServerInfo = new() { Name = "CrossLab", Version = typeof(McpEndpoints).Assembly.GetName().Version?.ToString(3) ?? "0.1.0" })
            .WithHttpTransport(http =>
            {
                // Every request carries its own credential and is handled on its own, like the REST API, so
                // a call cannot run with another request's identity and nothing is kept between calls.
                http.Stateless = true;
            })
            .WithTools<CrossLabTools>();
        return services;
    }

    /// <summary>
    /// Signed-in callers only (an API key in practice). The browser cookie is accepted only with the CSRF
    /// header, as everywhere else, so a web page cannot make a signed-in person's browser call tools.
    /// </summary>
    public static void MapCrossLabMcp(this IEndpointRouteBuilder app) =>
        app.MapMcp(Path).Allow(AccessKind.SignedIn);
}
