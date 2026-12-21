using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using CrossLab.Client;
using CrossLab.Contracts;
using CrossLab.Contracts.Identity;
using CrossLab.Contracts.Operations;
using CrossLab.Contracts.Sessions;
using Microsoft.Extensions.DependencyInjection;

namespace CrossLab.Api.IntegrationTests;

/// <summary>The .NET client against the real API, and its handling of failures against a scripted server.</summary>
public sealed class DotnetSdkTests : IDisposable
{
    private static readonly string[] CiScopes = ["sessions:view", "sessions:create", "sessions:control", "runs:view", "runs:write"];

    private readonly CrossLabApiFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task A_key_runs_sessions_and_reports_results_within_its_scopes()
    {
        using var client = await KeyClientAsync(CiScopes);
        Assert.StartsWith(CrossLabClient.Version, (await client.EnsureCompatibleAsync()).Version, StringComparison.Ordinal);
        Assert.Contains("sessions:create", (await client.Auth.GetCurrentAsync()).Permissions);
        Assert.Contains(await client.Environments.ListAsync(), e => e.Id == "chrome");

        var run = await client.Runs.CreateAsync(new CreateTestRunRequest("SDK", Branch: "main"));
        var created = await client.Sessions.CreateAsync(new CreateSessionRequest("chrome", "Automated", TestRunId: run.Id, TestName: "adds"));
        Assert.StartsWith("http", created.WebDriverUrl, StringComparison.Ordinal);
        Assert.NotEmpty(await client.Sessions.ListEventsAsync(created.Session.Id));

        using var trace = new MemoryStream([0x50, 0x4B, 3, 4, 5]);
        var artifact = await client.Artifacts.UploadAsync(created.Session.Id, "PlaywrightTrace", "trace.zip", trace);
        using var copy = new MemoryStream();
        await client.Artifacts.DownloadAsync(created.Session.Id, artifact.Id, copy);
        Assert.Equal(trace.ToArray(), copy.ToArray());
        Assert.Equal(artifact.Id, Assert.Single(await client.Artifacts.ListRecentAsync(limit: 5)).Artifact.Id);

        using var report = new MemoryStream(Encoding.UTF8.GetBytes("<testsuite><testcase name=\"adds\"/></testsuite>"));
        Assert.Equal(1, (await client.Runs.ImportResultsAsync(run.Id, report, "r & s.xml")).Report.Counts.Passed);
        Assert.Equal(created.Session.Id, Assert.Single((await client.Runs.ListResultsAsync(run.Id)).Items).SessionId);
        Assert.Equal("Cancelled", (await client.Sessions.StopAsync(created.Session.Id)).State);
        Assert.Equal("Completed", (await client.Runs.CompleteAsync(run.Id)).Status);
        Assert.Equal(run.Id, (await client.Runs.GetAsync(run.Id)).Run.Id);

        await Assert.ThrowsAsync<CrossLabPermissionException>(() => client.Nodes.ListAsync());
        await Assert.ThrowsAsync<CrossLabPermissionException>(() => client.ApiKeys.ListAsync());
        await Assert.ThrowsAsync<CrossLabNotFoundException>(() => client.Sessions.GetAsync(Guid.NewGuid()));
        var invalid = await Assert.ThrowsAsync<CrossLabValidationException>(() => client.Sessions.CreateAsync(new CreateSessionRequest("netscape", "Automated")));
        Assert.Contains("EnvironmentId", invalid.Errors.Keys);
    }

    [Fact]
    public async Task A_person_signs_in_and_manages_the_organization()
    {
        _factory.CreateClient().Dispose(); // Creates the owner.
        using var client = Create(_factory.Server.CreateHandler());
        await Assert.ThrowsAsync<CrossLabAuthenticationException>(() => client.Auth.SignInAsync(CrossLabApiFactory.OwnerEmail, "wrong password!"));
        var signIn = await client.Auth.SignInAsync(CrossLabApiFactory.OwnerEmail, CrossLabApiFactory.Password);

        var organization = Assert.Single(await client.Organizations.ListAsync());
        Assert.Equal(organization.OrganizationId, (await client.Organizations.GetCurrentAsync()).Id);
        var project = await client.Projects.CreateAsync(new SaveProjectRequest("Mobile"));
        Assert.Contains(await client.Projects.ListAsync(), p => p.Id == project.Id);
        var key = await client.ApiKeys.CreateAsync(new CreateApiKeyRequest("ci", ["runs:view"], project.Id));
        await client.ApiKeys.RevokeAsync(key.ApiKey.Id);
        using (var revoked = Create(_factory.Server.CreateHandler(), key.Key))
        {
            await Assert.ThrowsAsync<CrossLabAuthenticationException>(() => revoked.Runs.ListAsync());
        }

        Assert.Equal(1, (await client.Templates.SaveAsync("small", new SaveTemplateRequest("chrome", MemoryMb: 1024))).Version);
        Assert.Equal(1024, (await client.Templates.GetAsync("small@1")).Definition.MemoryMb);
        await client.Templates.DeleteAsync("small");
        Assert.Empty(await client.Reservations.ListAsync());
        Assert.Empty(await client.Nodes.ListAsync());
        Assert.NotEmpty((await client.Diagnostics.GetAsync()).Checks);
        Assert.Contains(await client.Organizations.ListMembersAsync(), m => m.Email == CrossLabApiFactory.OwnerEmail);

        // An unusable access token is renewed once, also for parallel requests, and the program hears of the new tokens.
        var renewals = 0;
        client.Auth.SignInRenewed += (_, _) => Interlocked.Increment(ref renewals);
        client.Auth.Resume(signIn with { AccessToken = "expired" });
        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => client.Projects.ListAsync()));
        Assert.Equal(1, renewals);
        await client.Auth.SignOutAsync();
        await Assert.ThrowsAsync<CrossLabAuthenticationException>(() => client.Projects.ListAsync());
    }

    [Fact]
    public async Task Paging_reads_everything_once()
    {
        using var client = await KeyClientAsync(CiScopes);
        for (var i = 0; i < 205; i++)
        {
            await client.Runs.CreateAsync(new CreateTestRunRequest($"run {i}"));
        }

        var ids = new HashSet<Guid>();
        await foreach (var run in client.Runs.ListAllAsync())
        {
            Assert.True(ids.Add(run.Id));
        }

        Assert.Equal(205, ids.Count);
    }

    [Fact]
    public async Task Reads_are_repeated_after_a_limit_but_changes_are_not()
    {
        var server = new Script(
            _ => new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Headers = { RetryAfter = new RetryConditionHeaderValue(TimeSpan.Zero) } },
            _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(Array.Empty<ProjectDto>()) },
            _ => new HttpResponseMessage(HttpStatusCode.TooManyRequests)
            {
                Headers = { RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(7)) },
                Content = JsonContent.Create(new { detail = "The session limit is reached.", traceId = "t1" }),
            });
        using var client = Create(server, "clk_test");
        Assert.Empty(await client.Projects.ListAsync());
        var limited = await Assert.ThrowsAsync<CrossLabRateLimitException>(() => client.Sessions.CreateAsync(new CreateSessionRequest("chrome", "Automated")));
        Assert.Equal(("The session limit is reached.", "t1", TimeSpan.FromSeconds(7), 3), (limited.Message, limited.TraceId, limited.RetryAfter!.Value, server.Requests.Count));
        Assert.All(server.Requests, r => Assert.Equal("Bearer clk_test", r.Authorization));
    }

    [Fact]
    public async Task Failures_are_explained_and_never_contain_the_key()
    {
        using var unreachable = new CrossLabClient(new CrossLabClientOptions { BaseUrl = new Uri("http://127.0.0.1:1"), ApiKey = "clk_supersecret", MaxRetries = 0 });
        var offline = await Assert.ThrowsAsync<CrossLabConnectionException>(() => unreachable.Projects.ListAsync());
        Assert.DoesNotContain("clk_supersecret", offline.ToString(), StringComparison.Ordinal);

        using var proxy = Create(new Script(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>", Encoding.UTF8, "text/html") }), "k");
        Assert.Contains("not from the CrossLab API", (await Assert.ThrowsAsync<CrossLabException>(() => proxy.Projects.ListAsync())).Message, StringComparison.Ordinal);
        using var slow = Create(new Script(_ => throw new TaskCanceledException()), "k");
        await Assert.ThrowsAsync<CrossLabConnectionException>(() => slow.Projects.CreateAsync(new SaveProjectRequest("x")));
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => unreachable.Projects.ListAsync(cancelled.Token));

        Assert.Throws<ArgumentException>(() => new CrossLabClient(new CrossLabClientOptions()));
        Assert.Throws<ArgumentException>(() => new CrossLabClient(new CrossLabClientOptions { BaseUrl = new Uri("https://u:p@host") }));
    }

    [Fact]
    public async Task A_session_that_fails_to_start_is_stopped_and_explained()
    {
        var session = await _factory.CreateClient().CreateSessionAsync();
        var created = new CreateSessionResponse(session, "secret-token", "http://u:secret-token@host/wd/hub");
        var server = new Script(
            _ => Json(created),
            _ => Json(session with { State = "Starting" }),
            _ => Json(session with { State = "StartupFailed", EndedAt = DateTimeOffset.UtcNow, FailureReason = "no image" }),
            r => r.Method == HttpMethod.Post && r.RequestUri!.AbsolutePath.EndsWith("/stop", StringComparison.Ordinal)
                ? Json(session) : throw new InvalidOperationException("Expected the session to be stopped."),
            _ => Json(created),
            _ => Json(session with { State = "Ready" }),
            _ => Json(session));
        using var client = Create(server, "k");
        var failed = await Assert.ThrowsAsync<CrossLabSessionException>(() => client.Sessions.StartAsync(new CreateSessionRequest("chrome", "Automated")));
        Assert.Contains("no image", failed.Message, StringComparison.Ordinal);
        Assert.Equal("StartupFailed", failed.Session.State);

        await using (var running = await client.Sessions.StartAsync(new CreateSessionRequest("chrome", "Automated")))
        {
            Assert.DoesNotContain("secret-token", running.ToString(), StringComparison.Ordinal);
            Assert.Equal($"crosslab-session: {session.Id}", running.ReportLine);
        }

        Assert.EndsWith("/stop", server.Requests[^1].Path, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Dependency_injection_provides_one_configured_client()
    {
        var server = new Script(_ => Json(Array.Empty<ProjectDto>()));
        var services = new ServiceCollection();
        services.AddCrossLabClient(o => (o.BaseUrl, o.ApiKey, o.OrganizationId) = (new Uri("https://lab.example/base/"), "clk_di", Guid.Empty))
            .ConfigurePrimaryHttpMessageHandler(() => server);
        await using var provider = services.BuildServiceProvider();
        var client = provider.GetRequiredService<CrossLabClient>();
        Assert.Same(client, provider.GetRequiredService<CrossLabClient>());
        Assert.Empty(await client.Projects.ListAsync());
        Assert.Equal(("/base/api/v1/projects", "Bearer clk_di"), (server.Requests[0].Path, server.Requests[0].Authorization));
    }

    private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };

    private async Task<CrossLabClient> KeyClientAsync(IReadOnlyList<string> scopes)
    {
        using var owner = _factory.CreateClient();
        var key = await owner.PostAsJsonAsync(ApiRoutes.ApiKeys, new CreateApiKeyRequest("sdk", scopes)).ReadAsync<CreateApiKeyResponse>();
        return Create(_factory.Server.CreateHandler(), key.Key);
    }

#pragma warning disable CA2000 // The test's short-lived handlers need no cleanup.
    private static CrossLabClient Create(HttpMessageHandler handler, string? key = null) =>
        new(new HttpClient(handler), new CrossLabClientOptions { BaseUrl = new Uri("http://localhost"), ApiKey = key });
#pragma warning restore CA2000

    private sealed class Script(params Func<HttpRequestMessage, HttpResponseMessage>[] answers) : HttpMessageHandler
    {
        public List<(string Path, string? Authorization)> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add((request.RequestUri!.AbsolutePath, request.Headers.Authorization?.ToString()));
            return Task.FromResult(answers[Requests.Count - 1](request));
        }
    }
}
