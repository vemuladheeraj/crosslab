using CrossLab.Client;
using Microsoft.Extensions.Options;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Registers the client with dependency injection.</summary>
public static class CrossLabServiceCollectionExtensions
{
    private const string Name = "CrossLab";

    /// <summary>
    /// Adds a singleton <see cref="CrossLabClient"/>. The returned builder configures its <see cref="HttpClient"/>, for
    /// example with a proxy or your own handlers.
    /// </summary>
    public static IHttpClientBuilder AddCrossLabClient(this IServiceCollection services, Action<CrossLabClientOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);
        services.Configure(configure);
        services.AddSingleton(provider => new CrossLabClient(
            provider.GetRequiredService<IHttpClientFactory>().CreateClient(Name),
            provider.GetRequiredService<IOptions<CrossLabClientOptions>>().Value));
        return services.AddHttpClient(Name, http => http.Timeout = Timeout.InfiniteTimeSpan)
            .UseSocketsHttpHandler((handler, _) =>
            {
                handler.AllowAutoRedirect = false;
                handler.PooledConnectionLifetime = TimeSpan.FromMinutes(5);
            })

            // The client is a singleton, so the factory must not replace the handler below it.
            .SetHandlerLifetime(Timeout.InfiniteTimeSpan);
    }
}
