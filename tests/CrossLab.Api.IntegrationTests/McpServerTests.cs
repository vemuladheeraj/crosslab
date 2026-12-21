using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CrossLab.Contracts;
using CrossLab.Contracts.Identity;
using CrossLab.Contracts.Sessions;

namespace CrossLab.Api.IntegrationTests;

/// <summary>The MCP endpoint, driven with the JSON-RPC requests an MCP client sends.</summary>
public sealed class McpServerTests : IDisposable
{
    private readonly CrossLabApiFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task Agents_list_their_tools_and_start_inspect_and_stop_sessions()
    {
        using var agent = await KeyClientAsync("sessions:view", "sessions:create", "sessions:control", "nodes:view", "runs:view");
        var tools = (await CallAsync(agent, "tools/list", new JsonObject()))!["tools"]!.AsArray().Select(t => t!["name"]!.GetValue<string>()).ToList();
        Assert.Contains("start_browser_session", tools);
        Assert.Contains("read_artifact_text", tools);
        Assert.DoesNotContain(tools, t => t.Contains("shell", StringComparison.Ordinal) || t.Contains("adb", StringComparison.Ordinal));

        var environments = await ToolAsync(agent, "list_environments");
        Assert.Contains(environments.AsArray(), e => e!["id"]!.GetValue<string>() == "chrome");

        var created = await ToolAsync(agent, "start_browser_session", new JsonObject { ["environmentId"] = "chrome", ["testName"] = "agent check" });
        var id = created["session"]!["id"]!.GetValue<Guid>();
        Assert.StartsWith("http", created["webDriverUrl"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Contains("mcp", created["session"]!["tags"]!.AsArray().Select(t => t!.GetValue<string>()));

        var shown = await ToolAsync(agent, "get_session", new JsonObject { ["sessionId"] = id });
        Assert.Equal("agent check", shown["session"]!["testName"]!.GetValue<string>());
        Assert.NotEmpty(shown["events"]!.AsArray());
        Assert.Equal("Cancelled", (await ToolAsync(agent, "stop_session", new JsonObject { ["sessionId"] = id }))["state"]!.GetValue<string>());
        Assert.Empty((await ToolAsync(agent, "list_artifacts", new JsonObject { ["sessionId"] = id })).AsArray());
        Assert.NotNull(await ToolAsync(agent, "list_nodes"));
        Assert.NotNull(await ToolAsync(agent, "list_test_runs"));

        // Each call is in the organization's audit trail under the key's name.
        using var owner = _factory.CreateClient();
        var audit = await owner.GetJsonAsync<List<AuditEventDto>>(ApiRoutes.Audit + "?action=mcp.tool");
        Assert.Contains(audit, e => e.TargetId == "start_browser_session" && e.ViaApiKey);
        Assert.Contains(audit, e => e.TargetId == "stop_session");
    }

    [Fact]
    public async Task Waiting_sees_a_change_made_while_it_waits()
    {
        using var agent = await KeyClientAsync("sessions:view", "sessions:create");
        var created = await ToolAsync(agent, "start_browser_session", new JsonObject { ["environmentId"] = "chrome" });
        var id = created["session"]!["id"]!.GetValue<Guid>();

        var waiting = ToolAsync(agent, "wait_for_session", new JsonObject { ["sessionId"] = id, ["timeoutSeconds"] = 20 });
        await Task.Delay(TimeSpan.FromSeconds(2));
        using var owner = _factory.CreateClient();
        using (var stop = await owner.PostAsync($"{ApiRoutes.Sessions}/{id}/stop", null))
        {
            stop.EnsureSuccessStatusCode();
        }

        var seen = await waiting;
        Assert.Equal("Cancelled", seen["state"]!.GetValue<string>());
    }

    [Fact]
    public async Task Agents_can_do_only_what_their_key_allows_in_their_own_organization()
    {
        using var reader = await KeyClientAsync("sessions:view");
        var refused = await ToolErrorAsync(reader, "start_browser_session", new JsonObject { ["environmentId"] = "chrome" });
        Assert.Contains("sessions:create", refused, StringComparison.Ordinal);
        Assert.Contains("nodes:view", await ToolErrorAsync(reader, "list_nodes"), StringComparison.Ordinal);

        // Another organization's session is invisible, not merely refused.
        using var owner = _factory.CreateClient();
        var mine = await owner.CreateSessionAsync();
        var (stranger, _) = await _factory.AddOutsiderAsync();
        using var strangerKey = await KeyClientAsync(stranger, "sessions:view", "sessions:control");
        Assert.Contains("Not found", await ToolErrorAsync(strangerKey, "get_session", new JsonObject { ["sessionId"] = mine.Id }), StringComparison.Ordinal);
        Assert.Contains("Not found", await ToolErrorAsync(strangerKey, "list_artifacts", new JsonObject { ["sessionId"] = mine.Id }), StringComparison.Ordinal);
        Assert.Empty((await ToolAsync(strangerKey, "list_sessions")).AsArray());
        Assert.NotNull(await ToolErrorAsync(strangerKey, "stop_session", new JsonObject { ["sessionId"] = mine.Id }));
        Assert.Equal("Queued", (await owner.GetJsonAsync<SessionDto>($"{ApiRoutes.Sessions}/{mine.Id}")).State);
    }

    [Fact]
    public async Task Inputs_are_checked_and_anonymous_or_cookie_callers_are_refused()
    {
        using var agent = await KeyClientAsync("sessions:view", "sessions:create");
        Assert.Contains("between 1 and 100", await ToolErrorAsync(agent, "list_sessions", new JsonObject { ["limit"] = 5000 }), StringComparison.Ordinal);
        Assert.Contains("between 1 and 120", await ToolErrorAsync(agent, "wait_for_session", new JsonObject { ["sessionId"] = Guid.NewGuid(), ["timeoutSeconds"] = 3600 }), StringComparison.Ordinal);
        Assert.Contains("start_android_session", await ToolErrorAsync(agent, "start_browser_session", new JsonObject { ["environmentId"] = "android" }), StringComparison.Ordinal);
        Assert.NotEmpty(await ToolErrorAsync(agent, "start_browser_session", new JsonObject { ["environmentId"] = "no-such-browser" }));

        using var anonymous = _factory.CreateAnonymousClient();
        using var response = await PostAsync(anonymous, "tools/list", new JsonObject());
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Agents_use_templates_results_diagnostics_and_reservations()
    {
        using var owner = _factory.CreateClient();
        (await owner.PutAsJsonAsync($"{ApiRoutes.Templates}/tokyo", new { environmentId = "chrome", settings = new { timeZone = "Asia/Tokyo" } })).EnsureSuccessStatusCode();
        using var agent = await KeyClientAsync("sessions:view", "sessions:create", "nodes:view", "runs:view", "runs:write", "reservations:view", "reservations:create");
        Assert.Contains(((await ToolAsync(agent, "list_templates")).AsArray()), t => t!["name"]!.GetValue<string>() == "tokyo");
        var started = await ToolAsync(agent, "start_session_from_template", new JsonObject { ["template"] = "tokyo@1" });
        Assert.Equal("tokyo@1", started["session"]!["configuration"]!["template"]!.GetValue<string>());
        Assert.Contains("nowhere", await ToolErrorAsync(agent, "start_session_from_template", new JsonObject { ["template"] = "nowhere" }), StringComparison.Ordinal);
        Assert.NotNull(await ToolAsync(agent, "diagnose"));

        var runs = new List<Guid>();
        foreach (var failure in new[] { string.Empty, "<failure message='boom'/>" })
        {
            var run = await agent.PostAsJsonAsync(ApiRoutes.Runs, new CreateTestRunRequest("nightly")).ReadAsync<TestRunDto>();
            using var report = new StringContent($"<testsuite name='s'><testcase name='a'>{failure}</testcase></testsuite>", Encoding.UTF8, "application/xml");
            (await agent.PostAsync($"{ApiRoutes.Runs}/{run.Id}/results", report)).EnsureSuccessStatusCode();
            runs.Add(run.Id);
        }

        Assert.Contains("boom", (await ToolAsync(agent, "get_test_results", new JsonObject { ["testRunId"] = runs[1], ["outcome"] = "Failed" })).ToJsonString(), StringComparison.Ordinal);
        Assert.Single((await ToolAsync(agent, "compare_test_runs", new JsonObject { ["baseRunId"] = runs[0], ["headRunId"] = runs[1] }))["newFailures"]!.AsArray());
        Assert.Empty((await ToolAsync(agent, "list_reservations")).AsArray());
        Assert.NotEmpty(await ToolErrorAsync(agent, "reserve_android_device", new JsonObject { ["nodeId"] = Guid.NewGuid(), ["avdName"] = "x" }));
        Assert.NotEmpty(await ToolErrorAsync(agent, "cancel_reservation", new JsonObject { ["reservationId"] = Guid.NewGuid() }));

        using var reader = await KeyClientAsync("runs:view");
        foreach (var (tool, scope) in new[] { ("diagnose", "nodes:view"), ("list_templates", "sessions:view"), ("list_reservations", "reservations:view") })
        {
            Assert.Contains(scope, await ToolErrorAsync(reader, tool), StringComparison.Ordinal);
        }

        // Another organization sees neither the template nor the results.
        var (stranger, _) = await _factory.AddOutsiderAsync();
        using var strangerKey = await KeyClientAsync(stranger, "sessions:view", "sessions:create", "runs:view");
        Assert.DoesNotContain((await ToolAsync(strangerKey, "list_templates")).AsArray(), t => t!["name"]!.GetValue<string>() == "tokyo");
        Assert.Contains("Not found", await ToolErrorAsync(strangerKey, "get_test_results", new JsonObject { ["testRunId"] = runs[1] }), StringComparison.Ordinal);
    }

    private async Task<HttpClient> KeyClientAsync(params string[] scopes)
    {
        using var owner = _factory.CreateClient();
        return await KeyClientAsync(owner, scopes);
    }

    private async Task<HttpClient> KeyClientAsync(HttpClient creator, params string[] scopes)
    {
        var key = await creator.PostAsJsonAsync(ApiRoutes.ApiKeys, new CreateApiKeyRequest("agent", scopes)).ReadAsync<CreateApiKeyResponse>();
        return _factory.CreateClientFor(key.Key);
    }

    private static async Task<JsonNode> ToolAsync(HttpClient client, string name, JsonObject? arguments = null)
    {
        var result = await CallAsync(client, "tools/call", new JsonObject { ["name"] = name, ["arguments"] = arguments ?? new JsonObject() });
        var text = result!["content"]![0]!["text"]!.GetValue<string>();
        Assert.False(result["isError"]?.GetValue<bool>() ?? false, text);
        return JsonNode.Parse(text)!;
    }

    private static async Task<string> ToolErrorAsync(HttpClient client, string name, JsonObject? arguments = null)
    {
        var result = await CallAsync(client, "tools/call", new JsonObject { ["name"] = name, ["arguments"] = arguments ?? new JsonObject() });
        Assert.True(result!["isError"]?.GetValue<bool>() ?? false, result.ToJsonString());
        return result["content"]![0]!["text"]!.GetValue<string>();
    }

    private static async Task<JsonNode?> CallAsync(HttpClient client, string method, JsonObject parameters)
    {
        using var response = await PostAsync(client, method, parameters);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {body}");
        var json = response.Content.Headers.ContentType?.MediaType == "text/event-stream"
            ? body.Split('\n').Last(l => l.StartsWith("data:", StringComparison.Ordinal))["data:".Length..]
            : body;
        var message = JsonNode.Parse(json)!;
        Assert.Null(message["error"]);
        return message["result"];
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string method, JsonObject parameters)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "mcp".Relative())
        {
            Content = new StringContent(
                new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = parameters }.ToJsonString(),
                Encoding.UTF8, "application/json"),
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        return client.SendAsync(request);
    }
}
