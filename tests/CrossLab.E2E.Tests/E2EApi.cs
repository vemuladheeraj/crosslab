using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using CrossLab.Contracts;
using CrossLab.Contracts.Identity;

namespace CrossLab.E2E.Tests;

/// <summary>
/// An API client for the live stack. Uses CROSSLAB_E2E_API_KEY, or, on a fresh installation, creates the
/// first account with CROSSLAB_E2E_SETUP_TOKEN and an API key for it.
/// </summary>
internal static class E2EApi
{
    public const string KeyVariable = "CROSSLAB_E2E_API_KEY";
    public const string SetupVariable = "CROSSLAB_E2E_SETUP_TOKEN";

    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly Dictionary<Uri, string> Keys = [];

    public static HttpClient CreateClient(Uri baseUrl)
    {
        var client = new HttpClient { BaseAddress = baseUrl };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", KeyFor(baseUrl));
        return client;
    }

    private static string KeyFor(Uri baseUrl)
    {
        if (Environment.GetEnvironmentVariable(KeyVariable) is { Length: > 0 } key)
        {
            return key;
        }

        Gate.Wait();
        try
        {
            if (!Keys.TryGetValue(baseUrl, out var created))
            {
                Keys[baseUrl] = created = CreateKeyAsync(baseUrl).GetAwaiter().GetResult();
            }

            return created;
        }
        finally
        {
            Gate.Release();
        }
    }

    private static async Task<string> CreateKeyAsync(Uri baseUrl)
    {
        using var http = new HttpClient { BaseAddress = baseUrl };
        var status = await http.GetFromJsonAsync<AuthStatusDto>($"{ApiRoutes.Auth}/status");
        if (status is not { SetupRequired: true } || Environment.GetEnvironmentVariable(SetupVariable) is not { Length: > 0 } setup)
        {
            throw new InvalidOperationException(
                $"The live tests need credentials: set {KeyVariable} to an API key with sessions and nodes scopes, "
                + $"or start a fresh stack with a setup token and set {SetupVariable} to it.");
        }

        var password = Convert.ToBase64String(RandomNumberGenerator.GetBytes(24));
        using var register = await http.PostAsJsonAsync(
            $"{ApiRoutes.Auth}/register?tokens=true", new RegisterRequest("e2e@crosslab.test", password, "End-to-end tests", setup));
        register.EnsureSuccessStatusCode();
        var signIn = await register.Content.ReadFromJsonAsync<SignInResponse>();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", signIn!.AccessToken);
        using var response = await http.PostAsJsonAsync(
            ApiRoutes.ApiKeys,
            new CreateApiKeyRequest("e2e", ["sessions:view", "sessions:create", "sessions:control", "nodes:view", "runs:view", "runs:write"], ExpiresInDays: 1));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<CreateApiKeyResponse>())!.Key;
    }
}
