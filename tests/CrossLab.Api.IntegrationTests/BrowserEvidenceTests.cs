using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using CrossLab.Api.Gateway;
using CrossLab.Contracts;
using CrossLab.Contracts.Sessions;
using CrossLab.Infrastructure.Gateway;

namespace CrossLab.Api.IntegrationTests;

public sealed class BrowserEvidenceTests : IDisposable
{
    private readonly CrossLabApiFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    [Theory]
    [InlineData("chrome", false, """{"capabilities":{}}""", """{"capabilities":{"alwaysMatch":{"goog:loggingPrefs":{"browser":"ALL"}}}}""")]
    [InlineData("chrome", true, """{"capabilities":{"alwaysMatch":{"goog:loggingPrefs":{"browser":"SEVERE"}}}}""", """{"capabilities":{"alwaysMatch":{"goog:loggingPrefs":{"browser":"SEVERE","performance":"ALL"}}}}""")]
    [InlineData("chrome", true, """{"capabilities":{"firstMatch":[{"goog:loggingPrefs":{"driver":"ALL"}}]}}""", """{"capabilities":{"firstMatch":[{"goog:loggingPrefs":{"driver":"ALL","performance":"ALL"}}]}}""")]
    [InlineData("edge", true, """{"capabilities":{}}""", """{"capabilities":{"alwaysMatch":{"ms:loggingPrefs":{"browser":"ALL","performance":"ALL"}}}}""")]
    [InlineData("edge", false, """{"capabilities":{}}""", """{"capabilities":{}}""")]
    [InlineData("firefox", true, """{"capabilities":{}}""", """{"capabilities":{}}""")]
    public void Log_preferences_respect_what_the_client_asked_for(string browser, bool capture, string request, string expected)
    {
        var root = JsonNode.Parse(request)!.AsObject();
        WebDriverGateway.AddLoggingPreferences(root, browser, capture);
        Assert.Equal(expected, root.ToJsonString());
    }

    [Fact]
    public async Task Downloads_are_unpacked_with_a_size_limit()
    {
        Assert.Equal([1, 2, 3], await HttpNodeGateway.UnzipFirstAsync(Zip([1, 2, 3]), CancellationToken.None));
        Assert.Null(await HttpNodeGateway.UnzipFirstAsync(Zip(new byte[26 * 1024 * 1024]), CancellationToken.None));
        Assert.Null(await HttpNodeGateway.UnzipFirstAsync([1, 2, 3], CancellationToken.None));
    }

    [Fact]
    public async Task Network_options_are_checked_against_the_browser()
    {
        using var client = _factory.CreateClient();
        await CreateAsync(client, "chrome", "slow-3g").ExpectAsync(HttpStatusCode.Created);
        await CreateAsync(client, "chrome", "warp").ExpectAsync(HttpStatusCode.BadRequest);
        await CreateAsync(client, "firefox", "slow-3g").ExpectAsync(HttpStatusCode.BadRequest);
        await CreateAsync(client, "playwright-webkit", null).ExpectAsync(HttpStatusCode.Created);

        var session = await client.CreateSessionAsync();
        await client.PutAsJsonAsync($"{ApiRoutes.Sessions}/{session.Id}/network", new SetNetworkProfileRequest("warp")).ExpectAsync(HttpStatusCode.BadRequest);
        await client.PutAsJsonAsync($"{ApiRoutes.Sessions}/{session.Id}/network", new SetNetworkProfileRequest("offline")).ExpectAsync(HttpStatusCode.Conflict);
        var (viewer, _) = await _factory.AddMemberAsync("Viewer", [session.ProjectId!.Value]);
        using (viewer)
        {
            await viewer.PutAsJsonAsync($"{ApiRoutes.Sessions}/{session.Id}/network", new SetNetworkProfileRequest("offline")).ExpectAsync(HttpStatusCode.Forbidden);
        }
    }

    private static Task<HttpResponseMessage> CreateAsync(HttpClient client, string environment, string? profile) =>
        client.PostAsJsonAsync(ApiRoutes.Sessions, new CreateSessionRequest(environment, "Automated", NetworkProfile: profile));

    private static byte[] Zip(byte[] content)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            using var entry = archive.CreateEntry("file.bin").Open();
            entry.Write(content);
        }

        return stream.ToArray();
    }
}
