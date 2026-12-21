using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using CrossLab.Application.Abstractions;
using CrossLab.Contracts;
using CrossLab.Contracts.Nodes;
using CrossLab.Infrastructure.Gateway;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;

namespace CrossLab.Api.IntegrationTests;

/// <summary>Which node gateways the control plane talks to, over real TLS connections.</summary>
public sealed class NodeTransportTests : IDisposable
{
    private readonly NodeConnections _connections = new();

    public void Dispose() => _connections.Dispose();

    [Fact]
    public async Task Only_the_reported_certificate_is_accepted()
    {
        using var certificate = Certificate(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        using var other = Certificate(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        await using var gateway = await StartAsync(() => certificate);

        Assert.Equal("ok", await GetAsync(gateway, Pin(certificate)));

        // Somebody else's certificate, and one that no fingerprint vouches for: a self-signed one is not trusted by itself.
        await Assert.ThrowsAsync<HttpRequestException>(() => GetAsync(gateway, Pin(other)));
        await Assert.ThrowsAsync<HttpRequestException>(() => GetAsync(gateway));
    }

    [Fact]
    public async Task Expired_certificates_are_refused_even_when_reported()
    {
        using var expired = Certificate(DateTimeOffset.UtcNow.AddDays(-3), DateTimeOffset.UtcNow.AddMinutes(-1));
        using var early = Certificate(DateTimeOffset.UtcNow.AddHours(1), DateTimeOffset.UtcNow.AddDays(1));
        await using var gateway = await StartAsync(() => expired);
        await Assert.ThrowsAsync<HttpRequestException>(() => GetAsync(gateway, Pin(expired)));
        await using var second = await StartAsync(() => early);
        await Assert.ThrowsAsync<HttpRequestException>(() => GetAsync(second, Pin(early)));
    }

    [Fact]
    public async Task Replacing_a_certificate_has_no_gap_and_ends_the_old_one()
    {
        using var old = Certificate(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        using var next = Certificate(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        var current = old;
        await using var gateway = await StartAsync(() => current);
        Assert.Equal("ok", await GetAsync(gateway, Pin(old)));
        Assert.Equal("ok", await GetAsync(gateway, Pin(old), Pin(next)));
        current = next;
        Assert.Equal("ok", await GetAsync(gateway, Pin(old), Pin(next)));
        Assert.Equal("ok", await GetAsync(gateway, Pin(next)));

        // The replaced certificate is worthless to whoever stole it.
        current = old;
        using var fresh = new NodeConnections();
        await Assert.ThrowsAsync<HttpRequestException>(() => GetAsync(gateway, fresh, Pin(next)));
    }

    [Theory]
    [InlineData("169.254.169.254", true)]
    [InlineData("::ffff:169.254.169.254", true)]
    [InlineData("fe80::1", true)]
    [InlineData("10.0.0.5", false)]
    [InlineData("127.0.0.1", false)]
    public void Metadata_addresses_are_never_a_node(string address, bool refused) =>
        Assert.Equal(refused, NodeConnections.IsLinkLocal(IPAddress.Parse(address)));

    [Fact]
    public async Task Metadata_addresses_are_refused_when_connecting()
    {
        using var client = _connections.CreateClient(new GatewayTarget(new Uri("http://169.254.169.254/"), Guid.NewGuid(), "s", []), TimeSpan.FromSeconds(5));
        var error = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync(new Uri("http://169.254.169.254/latest")));
        Assert.Contains("not allowed", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Nodes_show_how_they_are_reached_and_plain_http_can_be_ruled_out()
    {
        using var factory = new CrossLabApiFactory();
        using var strict = factory.WithWebHostBuilder(b => b.UseSetting("Nodes:RequireTls", "true"));
        using var owner = factory.CreateClient();
        var pin = new string('a', 64);
        string[] tags = ["browser:chrome", "android:ready", "container"];

        await RegisterAsync(strict.CreateClient(), new("pinned", "Linux", "X64", "1", 8, 16_000, tags, "https://node:5090", [pin, "junk", pin.ToUpperInvariant(), pin]));
        await RegisterAsync(strict.CreateClient(), new("plain", "Linux", "X64", "1", 8, 16_000, tags, "http://node:5090", [pin]));
        await RegisterAsync(factory.CreateAnonymousClient(), new("lenient", "Linux", "X64", "1", 8, 16_000, tags, "http://node:5090"));

        var nodes = (await owner.GetFromJsonAsync<List<NodeDto>>(ApiRoutes.Nodes))!.ToDictionary(n => n.Name);
        Assert.Equal("PinnedTls", nodes["pinned"].Transport);
        Assert.Contains("browser:chrome", nodes["pinned"].Capabilities);
        Assert.Equal("Http", nodes["lenient"].Transport);
        Assert.Null(nodes["plain"].Transport);
        Assert.Equal(["container", "problem:tls-required"], nodes["plain"].Capabilities);
    }

    [Fact]
    public async Task A_node_proves_itself_before_its_upload_is_read()
    {
        using var factory = new CrossLabApiFactory();
        using var client = factory.CreateAnonymousClient();
        using var body = new CountingContent();
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{ApiRoutes.NodeSessionArtifacts(Guid.NewGuid(), Guid.NewGuid())}?kind=Video") { Content = body };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "wrong");
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.True(body.Sent < 20 * 1024 * 1024, $"{body.Sent} bytes were taken from a stranger.");
    }

    private static async Task RegisterAsync(HttpClient client, RegisterNodeRequest registration)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, ApiRoutes.RegisterNode) { Content = JsonContent.Create(registration) };
        request.Headers.Add(CrossLabHeaders.RegistrationToken, CrossLabApiFactory.RegistrationToken);
        using var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        client.Dispose();
    }

    private Task<string> GetAsync(WebApplication gateway, params string[] pins) => GetAsync(gateway, _connections, pins);

    private static async Task<string> GetAsync(WebApplication gateway, NodeConnections connections, params string[] pins)
    {
        var url = new Uri(gateway.Urls.Single());
        using var client = connections.CreateClient(new GatewayTarget(url, Guid.NewGuid(), "secret", pins), TimeSpan.FromSeconds(10));
        return await client.GetStringAsync(url);
    }

    private static string Pin(X509Certificate2 certificate) => certificate.GetCertHashString(HashAlgorithmName.SHA256);

    private static X509Certificate2 Certificate(DateTimeOffset from, DateTimeOffset to)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var created = new CertificateRequest("CN=crosslab-node", key, HashAlgorithmName.SHA256).CreateSelfSigned(from, to);
        return X509CertificateLoader.LoadPkcs12(created.Export(X509ContentType.Pkcs12), null);
    }

    private static async Task<WebApplication> StartAsync(Func<X509Certificate2> certificate)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("https://127.0.0.1:0");
        builder.WebHost.ConfigureKestrel(k => k.ConfigureHttpsDefaults(h => h.ServerCertificateSelector = (_, _) => certificate()));
        var app = builder.Build();
        app.MapGet("/", () => "ok");
        await app.StartAsync();
        return app;
    }

    private sealed class CountingContent : HttpContent
    {
        public long Sent { get; private set; }

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            var block = new byte[1024 * 1024];
            for (var i = 0; i < 90; i++)
            {
                try
                {
                    await stream.WriteAsync(block);
                }
                catch (Exception ex) when (ex is IOException or InvalidOperationException or OperationCanceledException)
                {
                    return;
                }

                Sent += block.Length;
            }
        }

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }
}
