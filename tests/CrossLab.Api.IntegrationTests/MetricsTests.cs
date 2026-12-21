using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Hosting;

namespace CrossLab.Api.IntegrationTests;

public sealed class MetricsTests : IDisposable
{
    private const string Token = "metrics-test-token-0123456789";
    private readonly CrossLabApiFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task Metrics_are_off_without_a_token()
    {
        using var client = _factory.CreateAnonymousClient();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("metrics".Relative())).StatusCode);
    }

    [Fact]
    public async Task Scrapers_need_the_token_and_get_installation_wide_numbers_without_names_of_tenants()
    {
        using var configured = _factory.WithWebHostBuilder(b => b.UseSetting("Metrics:Token", Token));
        using var owner = configured.CreateClient();
        _ = await owner.CreateSessionAsync();
        using var agent = configured.CreateClient(new() { AllowAutoRedirect = false });
        (await agent.RegisterNodeAsync(CrossLabApiFactory.RegistrationToken, "metrics-node")).EnsureSuccessStatusCode();

        using var scraper = configured.CreateClient();
        scraper.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "wrong");
        Assert.Equal(HttpStatusCode.Unauthorized, (await scraper.GetAsync("metrics".Relative())).StatusCode);

        scraper.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token);
        using var response = await scraper.GetAsync("metrics".Relative());
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.StartsWith("text/plain", response.Content.Headers.ContentType!.MediaType, StringComparison.Ordinal);
        var text = await response.Content.ReadAsStringAsync();
        Assert.Contains("crosslab_queue_depth 1\n", text, StringComparison.Ordinal);
        Assert.Contains("# TYPE crosslab_node_up gauge", text, StringComparison.Ordinal);
        Assert.Contains("crosslab_node_up{node=", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Default", text, StringComparison.Ordinal);
    }
}
