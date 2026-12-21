using System.Globalization;
using System.Reflection;
using CrossLab.Contracts;
using CrossLab.Contracts.System;

namespace CrossLab.Client;

/// <summary>
/// The CrossLab API. It manages sessions, evidence and test runs; the browsers and devices themselves are driven with
/// Selenium, Playwright or Appium, using the address that starting a session returns.
/// <para>Safe to use from several threads. Create one and keep it.</para>
/// </summary>
/// <example><code>
/// using var crosslab = new CrossLabClient(CrossLabClientOptions.FromEnvironment());
/// await using var session = await crosslab.Sessions.StartAsync(new("chrome", "Automated", TestName: "checkout"));
/// using var driver = new RemoteWebDriver(new Uri(session.WebDriverUrl), new ChromeOptions());
/// </code></example>
public sealed class CrossLabClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly HttpClient? _owned;
    private readonly Transport _transport;

    /// <summary>Creates a client with its own connections, which <see cref="Dispose"/> closes.</summary>
    public CrossLabClient(CrossLabClientOptions options)
        : this(CreateHttpClient(), options, TimeProvider.System) => _owned = _http;

    /// <summary>
    /// Uses your <see cref="HttpClient"/>, for example with a proxy or a private certificate authority. You dispose it.
    /// Its own timeout also applies, so set that to at least the longest upload or download.
    /// </summary>
    public CrossLabClient(HttpClient http, CrossLabClientOptions options, TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(options);
        _http = http;
        _transport = new Transport(http, options, clock ?? TimeProvider.System) { OrganizationId = options.OrganizationId };
        Auth = new AuthClient(_transport);
        Organizations = new OrganizationsClient(_transport);
        Projects = new ProjectsClient(_transport);
        ApiKeys = new ApiKeysClient(_transport);
        Environments = new EnvironmentsClient(_transport);
        Templates = new TemplatesClient(_transport);
        Nodes = new NodesClient(_transport);
        Reservations = new ReservationsClient(_transport);
        Sessions = new SessionsClient(_transport, clock ?? TimeProvider.System);
        Android = new AndroidClient(_transport);
        Artifacts = new ArtifactsClient(_transport);
        Runs = new RunsClient(_transport);
        Diagnostics = new DiagnosticsClient(_transport);
    }

    /// <summary>The version of this package.</summary>
    public static string Version { get; } =
        typeof(CrossLabClient).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";

    public AuthClient Auth { get; }

    public OrganizationsClient Organizations { get; }

    public ProjectsClient Projects { get; }

    public ApiKeysClient ApiKeys { get; }

    /// <summary>Which browsers and engines this installation offers.</summary>
    public EnvironmentsClient Environments { get; }

    public TemplatesClient Templates { get; }

    public NodesClient Nodes { get; }

    public ReservationsClient Reservations { get; }

    /// <summary>Browser and Android sessions.</summary>
    public SessionsClient Sessions { get; }

    /// <summary>Apps and settings of the device behind an Android session.</summary>
    public AndroidClient Android { get; }

    /// <summary>Screenshots, videos, logs and other evidence.</summary>
    public ArtifactsClient Artifacts { get; }

    /// <summary>Test runs and their results.</summary>
    public RunsClient Runs { get; }

    public DiagnosticsClient Diagnostics { get; }

    /// <summary>The organization that requests act in. Null uses the person's default.</summary>
    public Guid? OrganizationId
    {
        get => _transport.OrganizationId;
        set => _transport.OrganizationId = value;
    }

    /// <summary>Name and version of the installation.</summary>
    public Task<SystemInfoDto> GetServerInfoAsync(CancellationToken cancellationToken = default) =>
        _transport.GetAsync<SystemInfoDto>(ApiRoutes.SystemInfo, cancellationToken);

    /// <summary>
    /// Checks that the installation is not older than this package: before 1.0, both must have the same major and
    /// minor version or the installation a newer minor one.
    /// </summary>
    /// <exception cref="CrossLabException">The installation is too old, or its major version differs.</exception>
    public async Task<SystemInfoDto> EnsureCompatibleAsync(CancellationToken cancellationToken = default)
    {
        var server = await GetServerInfoAsync(cancellationToken).ConfigureAwait(false);
        var (own, theirs) = (MajorMinor(Version), MajorMinor(server.Version));
        return own.Major == theirs.Major && theirs.Minor >= own.Minor
            ? server
            : throw new CrossLabException($"CrossLab.Client {Version} does not support CrossLab {server.Version}. Use the package version that matches it.");
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _transport.Dispose();
        _owned?.Dispose();
    }

    private static (int Major, int Minor) MajorMinor(string version)
    {
        var parts = version.Split('-', '+')[0].Split('.');
        return parts.Length >= 2
            && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var major)
            && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var minor)
            ? (major, minor)
            : (0, 0);
    }

    private static HttpClient CreateHttpClient() => new(new SocketsHttpHandler
    {
        // Credentials are in a header, which must not follow a redirect to another host.
        AllowAutoRedirect = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    })
    {
        Timeout = Timeout.InfiniteTimeSpan,
    };
}
