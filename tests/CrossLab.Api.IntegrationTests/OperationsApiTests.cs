using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CrossLab.Contracts;
using CrossLab.Contracts.Extensions;
using CrossLab.Contracts.Identity;
using CrossLab.Contracts.Operations;
using CrossLab.Contracts.Sessions;
using CrossLab.Infrastructure.Extensions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace CrossLab.Api.IntegrationTests;

/// <summary>Templates, imported results, diagnostics, support bundles, extensions and the OpenAPI document.</summary>
public sealed class OperationsApiTests : IDisposable
{
    private static readonly string[] OneEvent = ["session.ended"];

    private readonly CrossLabApiFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task Templates_are_versioned_and_start_sessions_that_record_their_configuration()
    {
        using var client = _factory.CreateClient();
        var path = $"{ApiRoutes.Templates}/checkout-de";
        var german = new SaveTemplateRequest("chrome", "German checkout", TimeoutMinutes: 10, Settings: new SessionSettings(1600, 900, "de-DE", "Europe/Berlin"));
        Assert.Equal(1, (await client.PutAsJsonAsync(path, german).ReadAsync<TemplateDto>()).Version);
        Assert.Equal(1, (await client.PutAsJsonAsync(path, german).ReadAsync<TemplateDto>()).Version); // Unchanged.
        Assert.Equal(2, (await client.PutAsJsonAsync(path, german with { MemoryMb = 3072 }).ReadAsync<TemplateDto>()).Version);
        Assert.Equal([2, 1], (await client.GetJsonAsync<List<TemplateDto>>(path + "/versions")).Select(t => t.Version));
        Assert.Equal(2, Assert.Single(await client.GetJsonAsync<List<TemplateDto>>(ApiRoutes.Templates)).Version);

        var pinned = (await client.PostAsJsonAsync(ApiRoutes.Sessions, new CreateSessionRequest(Template: "checkout-de@1", MemoryMb: 4096))
            .ReadAsync<CreateSessionResponse>()).Session;
        Assert.Equal(("chrome", 4096, "checkout-de@1"), (pinned.EnvironmentId, pinned.MemoryMb, pinned.Configuration!.Template));
        Assert.Equal(("de-DE", 1600), (pinned.Configuration.Settings!.Locale, pinned.Configuration.Settings.ScreenWidth));

        await client.PostAsJsonAsync(ApiRoutes.Sessions, new CreateSessionRequest(Template: "missing")).ExpectAsync(HttpStatusCode.BadRequest);
        await client.PutAsJsonAsync(path, new SaveTemplateRequest("firefox", Settings: new SessionSettings(Locale: "de-DE"))).ExpectAsync(HttpStatusCode.BadRequest);
        await client.PutAsJsonAsync(ApiRoutes.Templates + "/Bad%20Name", german).ExpectAsync(HttpStatusCode.BadRequest);

        // Deleting takes the name out of use; numbers go on, so that "@1" never changes its meaning.
        await client.DeletePathAsync(path).ExpectAsync(HttpStatusCode.NoContent);
        await client.GetAsync(path.Relative()).ExpectAsync(HttpStatusCode.NotFound);
        Assert.Equal(3, (await client.PutAsJsonAsync(path, german).ReadAsync<TemplateDto>()).Version);
    }

    [Fact]
    public async Task Templates_belong_to_one_organization_and_testers_only_use_them()
    {
        using var owner = _factory.CreateClient();
        await owner.PutAsJsonAsync($"{ApiRoutes.Templates}/mine", new SaveTemplateRequest("chrome")).ExpectAsync(HttpStatusCode.OK);
        var (tester, _) = await _factory.AddMemberAsync("Tester");
        var (outsider, _) = await _factory.AddOutsiderAsync();
        using (tester)
        using (outsider)
        {
            Assert.Single(await tester.GetJsonAsync<List<TemplateDto>>(ApiRoutes.Templates));
            await tester.PutAsJsonAsync($"{ApiRoutes.Templates}/other", new SaveTemplateRequest("chrome")).ExpectAsync(HttpStatusCode.Forbidden);
            Assert.Empty(await outsider.GetJsonAsync<List<TemplateDto>>(ApiRoutes.Templates));
            await outsider.PostAsJsonAsync(ApiRoutes.Sessions, new CreateSessionRequest(Template: "mine")).ExpectAsync(HttpStatusCode.BadRequest);
        }
    }

    [Fact]
    public async Task Results_are_imported_once_linked_filtered_and_compared()
    {
        using var client = _factory.CreateClient();
        var first = await RunAsync(client, "main", "main");
        var second = await RunAsync(client, "change", "feature/x");
        var session = (await client.PostAsJsonAsync(ApiRoutes.Sessions, new CreateSessionRequest("chrome", "Automated", TestRunId: second.Id, TestName: "pays"))
            .ReadAsync<CreateSessionResponse>()).Session;
        var foreign = await client.CreateSessionAsync();

        await ImportAsync(client, first.Id, Case("adds"), Case("pays"), Case("ships", "<failure message=\"Timed out\"/>"), Case("gone"))
            .ReadAsync<ImportResultsResponse>();
        var file = new[] { Case("adds", $"<system-out>crosslab-session: {foreign.Id}</system-out>"), Case("pays", "<failure message=\"no such element: #a\"/>"), Case("ships"), Case("new") };
        var imported = await ImportAsync(client, second.Id, file).ReadAsync<ImportResultsResponse>();
        Assert.Equal((false, 4, 3, 1), (imported.AlreadyImported, imported.Report.Counts.Total, imported.Report.Counts.Passed, imported.Report.Counts.Failed));
        Assert.True((await ImportAsync(client, second.Id, file).ReadAsync<ImportResultsResponse>()).AlreadyImported);

        var page = await client.GetJsonAsync<TestResultPageDto>($"{ApiRoutes.Runs}/{second.Id}/results");
        Assert.Equal((4, "pays", "Failed", "ElementNotFound"), (page.Total, page.Items[0].Name, page.Items[0].Outcome, page.Items[0].Category));
        Assert.Equal(session.Id, page.Items[0].SessionId);
        Assert.Null(page.Items.Single(r => r.Name == "adds").SessionId); // A session of another run is not evidence for this one.
        Assert.Equal("ships", Assert.Single((await client.GetJsonAsync<TestResultPageDto>($"{ApiRoutes.Runs}/{second.Id}/results?search=SHIP")).Items).Name);

        var diff = await client.GetJsonAsync<TestRunComparisonDto>($"{ApiRoutes.Runs}/{second.Id}/compare/{first.Id}");
        Assert.Equal(("pays", "ships", "new", "gone", 1), (
            Assert.Single(diff.NewFailures).Name, Assert.Single(diff.Fixed).Name, Assert.Single(diff.Added).Name, Assert.Single(diff.Removed).Name, diff.Unchanged));

        // A run whose tests failed is not reported as passed, although no session failed.
        var completed = await client.PostAsJsonAsync($"{ApiRoutes.Runs}/{second.Id}/complete", new { }).ReadAsync<TestRunDto>();
        Assert.Equal(("Failed", 4), (completed.Status, completed.Results!.Total));
        Assert.Equal(second.Id, Assert.Single(await client.GetJsonAsync<List<TestRunDto>>($"{ApiRoutes.Runs}?branch=feature/x&status=failed")).Id);
        Assert.Equal(first.Id, Assert.Single(await client.GetJsonAsync<List<TestRunDto>>($"{ApiRoutes.Runs}?search=MAIN")).Id);
        Assert.Equal(first.Id, Assert.Single(await client.GetJsonAsync<List<TestRunDto>>($"{ApiRoutes.Runs}?before={Uri.EscapeDataString(second.StartedAt.ToString("O"))}")).Id);
    }

    [Fact]
    public async Task Results_are_refused_without_permission_or_with_a_bad_file()
    {
        using var client = _factory.CreateClient();
        var run = await RunAsync(client, "r", "main");
        var other = await RunAsync(client, "s", "main");
        await PostReportAsync(client, run.Id, "<html/>").ExpectAsync(HttpStatusCode.BadRequest);
        await ImportAsync(client, Guid.NewGuid(), Case("a")).ExpectAsync(HttpStatusCode.NotFound);
        await client.GetAsync($"{ApiRoutes.Runs}/{run.Id}/compare/{other.Id}".Relative()).ExpectAsync(HttpStatusCode.BadRequest);
        var (outsider, _) = await _factory.AddOutsiderAsync();
        var (viewer, _) = await _factory.AddMemberAsync("Viewer");
        using (outsider)
        using (viewer)
        {
            await ImportAsync(outsider, run.Id, Case("a")).ExpectAsync(HttpStatusCode.NotFound);
            await outsider.GetAsync($"{ApiRoutes.Runs}/{run.Id}/results".Relative()).ExpectAsync(HttpStatusCode.NotFound);
            await ImportAsync(viewer, run.Id, Case("a")).ExpectAsync(HttpStatusCode.Forbidden);
        }
    }

    [Fact]
    public async Task Diagnostics_show_the_installation_to_its_administrator_only()
    {
        using var owner = _factory.CreateClient();
        var empty = await owner.GetJsonAsync<DiagnosticsDto>(ApiRoutes.Diagnostics);
        Assert.Equal(DiagnosticStatus.Error, empty.Status);
        Assert.Contains(empty.Checks, c => c.Id == "nodes.none" && c.Action!.Contains("pairing code", StringComparison.Ordinal));
        Assert.Equal(DiagnosticStatus.Ok, empty.Checks.Single(c => c.Id == "storage").Status);
        Assert.Contains(empty.Checks, c => c.Id == "database");

        using var anonymous = _factory.CreateAnonymousClient();
        await anonymous.RegisterNodeAsync(CrossLabApiFactory.RegistrationToken, "n1", "docker", "browser:chrome").ExpectAsync(HttpStatusCode.OK);
        var (developer, _) = await _factory.AddMemberAsync("Developer");
        using (developer)
        {
            var seen = await developer.GetJsonAsync<DiagnosticsDto>(ApiRoutes.Diagnostics);
            Assert.Contains(seen.Checks, c => c.Id == "node.heartbeat" && c.Subject == "n1");
            Assert.DoesNotContain(seen.Checks, c => c.Id is "database" or "storage" || c.Area == "Configuration");
            await developer.GetAsync(ApiRoutes.SupportBundle.Relative()).ExpectAsync(HttpStatusCode.Forbidden);
            await developer.GetAsync(ApiRoutes.Extensions.Relative()).ExpectAsync(HttpStatusCode.Forbidden);
        }
    }

    [Fact]
    public async Task Support_bundle_holds_no_secret_name_or_address()
    {
        using var owner = _factory.CreateClient();
        await owner.RegisterNodeAsync(CrossLabApiFactory.RegistrationToken, "n1", "docker", "browser:chrome").ExpectAsync(HttpStatusCode.OK);
        await owner.PostAsJsonAsync(ApiRoutes.Sessions, new CreateSessionRequest("chrome", "Automated", TestName: "secret-project-name")).ExpectAsync(HttpStatusCode.Created);
        var bytes = await owner.GetByteArrayAsync(ApiRoutes.SupportBundle.Relative());
        using var zip = new ZipArchive(new MemoryStream(bytes));
        Assert.Equal(
            ["about.json", "configuration.json", "diagnostics.json", "environments.json", "failed-sessions.json", "nodes.json"],
            zip.Entries.Select(e => e.FullName).Order());
        var text = new StringBuilder();
        foreach (var entry in zip.Entries)
        {
            using var reader = new StreamReader(await entry.OpenAsync());
            text.Append(await reader.ReadToEndAsync());
        }

        foreach (var secret in new[]
                 {
                     CrossLabApiFactory.RegistrationToken, CrossLabApiFactory.SetupToken, CrossLabApiFactory.OwnerEmail, "secret-project-name", "127.0.0.1",
                 })
        {
            Assert.DoesNotContain(secret, text.ToString(), StringComparison.OrdinalIgnoreCase);
        }

        Assert.Contains(await owner.GetJsonAsync<List<AuditEventDto>>(ApiRoutes.Audit + "?action=support.bundle"), e => e.Action == "support.bundle");
    }

    [Fact]
    public async Task Extension_webhooks_are_signed_and_retried()
    {
        var folder = Directory.CreateTempSubdirectory("crosslab-ext-").FullName;
        const string secret = "integration-extension-secret";
        var received = new TaskCompletionSource<(string Body, IReadOnlyDictionary<string, string> Headers)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = 0;
        await using var receiver = WebApplication.CreateSlimBuilder().Build();
        receiver.Urls.Add("http://127.0.0.1:0");
        receiver.MapPost("/hook", async (HttpContext http) =>
        {
            if (Interlocked.Increment(ref attempts) == 1)
            {
                return Results.StatusCode(503);
            }

            using var reader = new StreamReader(http.Request.Body);
            received.TrySetResult((await reader.ReadToEndAsync(), http.Request.Headers.ToDictionary(h => h.Key, h => h.Value.ToString(), StringComparer.OrdinalIgnoreCase)));
            return Results.Ok();
        });
        await receiver.StartAsync();
        var url = receiver.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        await File.WriteAllTextAsync(Path.Combine(folder, "hook.json"), JsonSerializer.Serialize(new
        {
            manifestVersion = 1,
            id = "acme.hook",
            version = "1.0.0",
            minCrossLab = "0.2.0",
            webhooks = new[] { new { name = "hook", url = url + "/hook", events = OneEvent } },
        }));
        try
        {
            WebhookDispatcher.RetryDelays = [TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(50)];
            await using var app = _factory.WithWebHostBuilder(b => b
                .UseSetting("Extensions:Directory", folder)
                .UseSetting("Extensions:AllowHttpWebhooks", "true")
                .UseSetting("Extensions:Secrets:acme.hook", secret));
            using var client = app.CreateClient();
            Assert.Equal("Active", Assert.Single(await client.GetJsonAsync<List<ExtensionDto>>(ApiRoutes.Extensions)).Status);
            var session = await client.CreateSessionAsync();
            await client.StopSessionAsync(session.Id).ExpectAsync(HttpStatusCode.OK);

            var (body, headers) = await received.Task.WaitAsync(TimeSpan.FromSeconds(20));
            Assert.Equal(
                WebhookDispatcher.Sign(Encoding.UTF8.GetBytes(secret), headers[IntegrationEvents.TimestampHeader], body),
                headers[IntegrationEvents.SignatureHeader]);
            var sent = JsonSerializer.Deserialize<IntegrationEventDto>(body, JsonSerializerOptions.Web)!;
            Assert.Equal(("session.ended", session.Id.ToString(), "Cancelled"), (sent.Type, sent.Data["sessionId"], sent.Data["state"]));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task OpenApi_document_is_complete_current_and_not_public()
    {
        using var anonymous = _factory.CreateAnonymousClient();
        await anonymous.GetAsync("/openapi/v1.json".Relative()).ExpectAsync(HttpStatusCode.Unauthorized);
        using var client = _factory.CreateClient();
        var document = JsonNode.Parse(await client.GetStringAsync("/openapi/v1.json".Relative()))!;
        var operations = document["paths"]!.AsObject().SelectMany(p => p.Value!.AsObject().Select(o => (Path: p.Key, Verb: o.Key, Value: o.Value!))).ToList();

        Assert.DoesNotContain(operations, o => o.Path.Contains("/nodes/register", StringComparison.Ordinal) || o.Path.EndsWith("/sync", StringComparison.Ordinal)
            || o.Path.EndsWith("/heartbeat", StringComparison.Ordinal));
        Assert.All(operations, o =>
        {
            var name = $"{o.Verb} {o.Path}";
            Assert.True(o.Value["operationId"] is not null, name);
            Assert.True(o.Value["tags"] is JsonArray { Count: > 0 }, name);
            var ok = o.Value["responses"]!.AsObject().Where(r => r.Key[0] == '2').ToList();
            Assert.True(ok.Count > 0 && ok.All(r => r.Key is "202" or "204" || r.Value!["content"] is not null), $"{name} does not describe its result");
        });
        Assert.Contains(operations, o => o.Value["operationId"]!.GetValue<string>() == "CreateSession" && o.Value["responses"]!["201"] is not null
            && o.Value["description"]!.GetValue<string>().Contains("sessions:create", StringComparison.Ordinal));

        // SDK tests and the published reference use this copy. After a change: CROSSLAB_UPDATE_OPENAPI=1 dotnet test
        var file = Path.Combine(Repository(), "docs", "api", "openapi.v1.json");
        var text = document.ToJsonString(new JsonSerializerOptions { WriteIndented = true, NewLine = "\n", Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) + "\n";
        if (Environment.GetEnvironmentVariable("CROSSLAB_UPDATE_OPENAPI") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            await File.WriteAllTextAsync(file, text);
        }

        Assert.True(
            File.Exists(file) && (await File.ReadAllTextAsync(file)).ReplaceLineEndings("\n") == text,
            "docs/api/openapi.v1.json is out of date. Run this test with CROSSLAB_UPDATE_OPENAPI=1 and commit the file.");
    }

    internal static string Repository()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "CrossLab.slnx")))
        {
            folder = folder.Parent ?? throw new InvalidOperationException("The repository was not found.");
        }

        return folder.FullName;
    }

    private static string Case(string name, string inner = "") => $"<testcase classname=\"shop\" name=\"{name}\" time=\"1\">{inner}</testcase>";

    private static Task<TestRunDto> RunAsync(HttpClient client, string name, string branch) =>
        client.PostAsJsonAsync(ApiRoutes.Runs, new CreateTestRunRequest(name, Branch: branch)).ReadAsync<TestRunDto>();

    private static Task<HttpResponseMessage> ImportAsync(HttpClient client, Guid run, params string[] cases) =>
        PostReportAsync(client, run, $"<testsuite name=\"s\">{string.Concat(cases)}</testsuite>");

    private static async Task<HttpResponseMessage> PostReportAsync(HttpClient client, Guid run, string xml)
    {
        using var content = new StringContent(xml);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        return await client.PostAsync($"{ApiRoutes.Runs}/{run}/results?fileName=r.xml".Relative(), content);
    }
}
