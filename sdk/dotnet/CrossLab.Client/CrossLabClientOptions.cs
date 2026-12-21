namespace CrossLab.Client;

/// <summary>Where CrossLab is and how to sign in.</summary>
public sealed class CrossLabClientOptions
{
    /// <summary>The address people open the dashboard at, e.g. <c>https://crosslab.example.com</c>. Required.</summary>
    public Uri? BaseUrl { get; set; }

    /// <summary>
    /// An API key (<c>clk_…</c>). Leave it empty to sign in with <see cref="AuthClient.SignInAsync"/>. The client never
    /// writes it to logs or exceptions.
    /// </summary>
    public string? ApiKey { get; set; }

    /// <summary>The organization to act in, for people who belong to several. An API key belongs to one and ignores it.</summary>
    public Guid? OrganizationId { get; set; }

    /// <summary>Longest time for one request. Uploads, downloads and long waits have their own cancellation tokens.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(100);

    /// <summary>How often a read is repeated after "too many requests", "unavailable" or a broken connection. Changes are never repeated.</summary>
    public int MaxRetries { get; set; } = 3;

    /// <summary>
    /// The options of the environment variables <c>CROSSLAB_URL</c>, <c>CROSSLAB_API_KEY</c> and
    /// <c>CROSSLAB_ORGANIZATION</c>, which the CLI and the other SDKs also use.
    /// </summary>
    public static CrossLabClientOptions FromEnvironment() => new()
    {
        BaseUrl = Uri.TryCreate(Environment.GetEnvironmentVariable("CROSSLAB_URL"), UriKind.Absolute, out var url)
            ? url
            : throw new InvalidOperationException("Set CROSSLAB_URL to the address of CrossLab, e.g. https://crosslab.example.com."),
        ApiKey = Environment.GetEnvironmentVariable("CROSSLAB_API_KEY"),
        OrganizationId = Guid.TryParse(Environment.GetEnvironmentVariable("CROSSLAB_ORGANIZATION"), out var id) ? id : null,
    };

    internal void Validate()
    {
        if (BaseUrl is not { IsAbsoluteUri: true } url || (url.Scheme != Uri.UriSchemeHttps && url.Scheme != Uri.UriSchemeHttp))
        {
            throw new ArgumentException("BaseUrl must be the http or https address of CrossLab.");
        }

        if (url.UserInfo.Length > 0)
        {
            throw new ArgumentException("BaseUrl must not contain credentials. Use ApiKey.");
        }
    }
}
