using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using CrossLab.Contracts;
using CrossLab.Contracts.Sessions;

namespace CrossLab.Api.IntegrationTests;

/// <summary>Clients send files with whatever type fits them. Describing the body must not make the server refuse the others.</summary>
public sealed class UploadContentTypeTests : IDisposable
{
    private readonly CrossLabApiFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    [Theory]
    [InlineData("application/xml")]
    [InlineData("application/octet-stream")]
    [InlineData("application/x-www-form-urlencoded")] // What curl sends without a header.
    [InlineData(null)]
    public async Task Reports_and_evidence_are_accepted_with_any_content_type(string? type)
    {
        using var client = _factory.CreateClient();
        var run = await client.PostAsJsonAsync(ApiRoutes.Runs, new CreateTestRunRequest("nightly")).ReadAsync<TestRunDto>();
        using var report = Body("<testsuite name='s'><testcase name='a'/></testsuite>", type);
        using var imported = await client.PostAsync($"{ApiRoutes.Runs}/{run.Id}/results", report);
        Assert.Equal(HttpStatusCode.OK, imported.StatusCode);

        // The session is not running, but its evidence is not refused for its type.
        var session = await client.CreateSessionAsync();
        using var trace = Body("PK", type);
        using var uploaded = await client.PostAsync($"{ApiRoutes.Sessions}/{session.Id}/artifacts?kind=PlaywrightTrace&fileName=trace.zip", trace);
        Assert.NotEqual(HttpStatusCode.UnsupportedMediaType, uploaded.StatusCode);
    }

    private static ByteArrayContent Body(string text, string? type)
    {
        var content = new ByteArrayContent(Encoding.UTF8.GetBytes(text));
        content.Headers.ContentType = type is null ? null : new MediaTypeHeaderValue(type);
        return content;
    }
}
