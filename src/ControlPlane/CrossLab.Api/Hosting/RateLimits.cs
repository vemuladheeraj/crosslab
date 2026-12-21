using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using CrossLab.Api.Access;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace CrossLab.Api.Hosting;

public sealed class RateLimitOptions
{
    public const string SectionName = "RateLimits";

    /// <summary>Sign-in, registration and reset attempts per client address and minute.</summary>
    [Range(1, 10000)]
    public int CredentialsPerMinute { get; set; } = 20;

    /// <summary>
    /// Other API requests per credential, or per address without one, and minute. WebDriver, Playwright and
    /// viewer traffic is not counted: one page object can legitimately send hundreds of commands.
    /// </summary>
    [Range(10, 1000000)]
    public int RequestsPerMinute { get; set; } = 1200;
}

internal static class RateLimits
{
    public const string Credentials = "credentials";

    public static IServiceCollection AddCrossLabRateLimits(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<RateLimitOptions>()
            .Bind(configuration.GetSection(RateLimitOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        return services.AddRateLimiter(limiter =>
        {
            limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            limiter.OnRejected = async (rejected, ct) =>
            {
                if (rejected.Lease.TryGetMetadata(MetadataName.RetryAfter, out var wait))
                {
                    rejected.HttpContext.Response.Headers.RetryAfter =
                        Math.Max(1, (int)wait.TotalSeconds).ToString(CultureInfo.InvariantCulture);
                }

                await TypedResults.Problem("Too many requests. Wait a moment and try again.", statusCode: StatusCodes.Status429TooManyRequests)
                    .ExecuteAsync(rejected.HttpContext);
            };
            limiter.AddPolicy(Credentials, http => Window($"credentials:{Address(http)}", Options(http).CredentialsPerMinute));
            limiter.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(http =>
                http.GetEndpoint()?.Metadata.GetMetadata<AccessRule>()?.Kind is AccessKind.OwnSecret or null
                    ? RateLimitPartition.GetNoLimiter(string.Empty)
                    : Window(Caller(http), Options(http).RequestsPerMinute));
        });
    }

    private static RateLimitOptions Options(HttpContext http) =>
        http.RequestServices.GetRequiredService<IOptions<RateLimitOptions>>().Value;

    private static RateLimitPartition<string> Window(string key, int permits) =>
        RateLimitPartition.GetFixedWindowLimiter(
            key, _ => new FixedWindowRateLimiterOptions { PermitLimit = permits, Window = TimeSpan.FromMinutes(1) });

    private static string Address(HttpContext http) => http.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    /// <summary>
    /// By credential, so that users behind one company address do not share a limit. The credential is not
    /// verified yet, so each address can only have a share of the partitions.
    /// </summary>
    private static string Caller(HttpContext http)
    {
        var credential = AccessMiddleware.ReadBearer(http) ?? http.Request.Cookies[AuthCookies.Access];
        return credential is null
            ? $"address:{Address(http)}"
            : $"address:{Address(http)}:{SHA256.HashData(Encoding.UTF8.GetBytes(credential))[0] % 16}";
    }
}
