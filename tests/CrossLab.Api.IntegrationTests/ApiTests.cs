using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using CrossLab.Contracts;
using CrossLab.Contracts.Nodes;
using CrossLab.Contracts.System;

namespace CrossLab.Api.IntegrationTests;

public class ApiTests(CrossLabApiFactory factory) : IClassFixture<CrossLabApiFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    private static RegisterNodeRequest Registration(string name) =>
        new(name, "Windows 11", "X64", "0.1.0", 18, 24_000, ["os:windows"]);

    private async Task<RegisterNodeResponse> RegisterAsync(string name)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, ApiRoutes.RegisterNode)
        {
            Content = JsonContent.Create(Registration(name)),
        };
        request.Headers.Add(CrossLabHeaders.RegistrationToken, CrossLabApiFactory.RegistrationToken);
        using var response = await _client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<RegisterNodeResponse>())!;
    }

    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task Health_endpoints_report_healthy(string path)
    {
        using var response = await _client.GetAsync(new Uri(path, UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Healthy", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task System_info_returns_version()
    {
        var info = await _client.GetFromJsonAsync<SystemInfoDto>(ApiRoutes.SystemInfo);
        Assert.Equal("CrossLab", info!.Name);
        Assert.Equal("Testing", info.Environment);
    }

    [Fact]
    public async Task Register_without_token_is_unauthorized()
    {
        using var response = await _client.PostAsJsonAsync(ApiRoutes.RegisterNode, Registration("no-token"));
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Register_with_invalid_body_returns_validation_problem()
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, ApiRoutes.RegisterNode)
        {
            Content = JsonContent.Create(Registration("")),
        };
        request.Headers.Add(CrossLabHeaders.RegistrationToken, CrossLabApiFactory.RegistrationToken);
        using var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Registered_node_can_heartbeat_and_is_listed()
    {
        var reg = await RegisterAsync("it-node-1");

        using var heartbeat = new HttpRequestMessage(HttpMethod.Post, ApiRoutes.NodeHeartbeat(reg.NodeId))
        {
            Content = JsonContent.Create(new NodeHeartbeatRequest("Windows 11", "X64", "0.1.0", 18, 24_000, ["os:windows", "docker"])),
        };
        heartbeat.Headers.Authorization = new AuthenticationHeaderValue("Bearer", reg.NodeSecret);
        using var hbResponse = await _client.SendAsync(heartbeat);
        Assert.Equal(HttpStatusCode.OK, hbResponse.StatusCode);

        var nodes = await _client.GetFromJsonAsync<List<NodeDto>>(ApiRoutes.Nodes);
        var node = Assert.Single(nodes!, n => n.Id == reg.NodeId);
        Assert.Equal("Online", node.Status);
        Assert.Contains("docker", node.Capabilities);

        var single = await _client.GetFromJsonAsync<NodeDto>($"{ApiRoutes.Nodes}/{reg.NodeId}");
        Assert.Equal("it-node-1", single!.Name);
    }

    [Fact]
    public async Task Heartbeat_with_wrong_secret_is_unauthorized()
    {
        var reg = await RegisterAsync("it-node-2");

        using var heartbeat = new HttpRequestMessage(HttpMethod.Post, ApiRoutes.NodeHeartbeat(reg.NodeId))
        {
            Content = JsonContent.Create(new NodeHeartbeatRequest("Linux", "X64", "0.1.0", 4, 8_000, [])),
        };
        heartbeat.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "not-the-secret");
        using var response = await _client.SendAsync(heartbeat);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Unknown_node_returns_not_found()
    {
        using var response = await _client.GetAsync(new Uri($"{ApiRoutes.Nodes}/{Guid.NewGuid()}", UriKind.Relative));
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
