using System.Net;
using System.Net.Http.Json;
using CrossLab.Application.Identity;
using CrossLab.Contracts;
using CrossLab.Contracts.Identity;
using CrossLab.Contracts.Nodes;
using CrossLab.Contracts.Sessions;
using Microsoft.Extensions.DependencyInjection;

namespace CrossLab.Api.IntegrationTests;

internal static class TestHelpers
{
    public static Uri Relative(this string path) => new(path, UriKind.Relative);

    /// <summary>Reads the body and fails with it, so a failing test shows the server's reason.</summary>
    public static async Task<T> ReadAsync<T>(this Task<HttpResponseMessage> pending, HttpStatusCode? expected = null)
    {
        using var response = await pending;
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(
            expected is { } code ? response.StatusCode == code : response.IsSuccessStatusCode,
            $"{response.RequestMessage?.Method} {response.RequestMessage?.RequestUri?.AbsolutePath} returned {response.StatusCode}: {body}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    public static async Task ExpectAsync(this Task<HttpResponseMessage> pending, HttpStatusCode expected)
    {
        using var response = await pending;
        Assert.True(
            response.StatusCode == expected,
            $"{response.RequestMessage?.Method} {response.RequestMessage?.RequestUri?.AbsolutePath} returned {response.StatusCode}: "
            + await response.Content.ReadAsStringAsync());
    }

    public static Task<T> GetJsonAsync<T>(this HttpClient client, string path) => client.GetAsync(path.Relative()).ReadAsync<T>();

    public static Task<HttpResponseMessage> DeletePathAsync(this HttpClient client, string path) => client.DeleteAsync(path.Relative());

    public static Task<HttpResponseMessage> StopSessionAsync(this HttpClient client, Guid id) =>
        client.PostAsync($"{ApiRoutes.Sessions}/{id}/stop".Relative(), null);

    public static Task<ProjectDto> CreateProjectAsync(this HttpClient client, string name) =>
        client.PostAsJsonAsync(ApiRoutes.Projects, new SaveProjectRequest(name)).ReadAsync<ProjectDto>();

    public static async Task<SessionDto> CreateSessionAsync(this HttpClient client, Guid? projectId = null) =>
        (await client.PostAsJsonAsync(ApiRoutes.Sessions, new CreateSessionRequest("chrome", "Automated", ProjectId: projectId))
            .ReadAsync<CreateSessionResponse>()).Session;

    public static Task<HttpResponseMessage> RegisterNodeAsync(
        this HttpClient client, string token, string name = "node", params string[] capabilities)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, ApiRoutes.RegisterNode)
        {
            Content = JsonContent.Create(new RegisterNodeRequest(
                name, "Linux", "X64", "0.5.0", 8, 16_000, capabilities.Length == 0 ? ["docker:linux"] : capabilities, "http://127.0.0.1:1")),
        };
        request.Headers.Add(CrossLabHeaders.RegistrationToken, token);
        return client.SendAsync(request);
    }

    /// <summary>Runs a service the way background work does, across all organizations.</summary>
    public static async Task<T> AsSystemAsync<TService, T>(this CrossLabApiFactory factory, Func<TService, Task<T>> work)
        where TService : notnull
    {
        await using var scope = factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<AccessContext>().UseSystem();
        return await work(scope.ServiceProvider.GetRequiredService<TService>());
    }
}
