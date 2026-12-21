using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using CrossLab.Contracts;
using CrossLab.Contracts.Identity;

namespace CrossLab.Cli;

/// <summary>Talks to one control plane as the configured user or API key.</summary>
internal sealed class CrossLabClient : IDisposable
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _http;
    private readonly CliConfig _config;
    private readonly CliEnvironment _environment;
    private readonly string? _apiKey;

    public CrossLabClient(CliEnvironment environment, CliConfig config, Uri baseUrl, string? apiKey)
    {
        _environment = environment;
        _config = config;
        _apiKey = apiKey;
        _http = CreateHttp(environment, config);
        _http.BaseAddress = baseUrl;
        _http.Timeout = TimeSpan.FromMinutes(5);
    }

    /// <summary>An HTTP client that also trusts the configured certificate authority. Host names are always checked.</summary>
    public static HttpClient CreateHttp(CliEnvironment environment, CliConfig config)
    {
        HttpClient http;
        if (environment.Handler is { } handler)
        {
            http = new HttpClient(handler, disposeHandler: false);
        }
        else
        {
            var sockets = CreateHandler();
            if ((environment.Variable("CROSSLAB_CA_CERTIFICATE") is { Length: > 0 } fromVariable ? fromVariable : config.CaCertificate) is { } file)
            {
                sockets.SslOptions.CertificateChainPolicy = Trust(file);
            }

            http = new HttpClient(sockets);
        }

        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("crosslab-cli", typeof(CrossLabClient).Assembly.GetName().Version?.ToString(3)));
        return http;
    }

    /// <summary>Without cookies: the API sets one at registration, and would then treat every later request as a browser's.</summary>
    internal static SocketsHttpHandler CreateHandler() => new() { UseCookies = false };

    private static X509ChainPolicy Trust(string file)
    {
        // A private authority publishes no revocation list.
        var policy = new X509ChainPolicy { TrustMode = X509ChainTrustMode.CustomRootTrust, RevocationMode = X509RevocationMode.NoCheck };
        try
        {
            policy.CustomTrustStore.ImportFromPemFile(file);
        }
        catch (Exception ex) when (ex is IOException or CryptographicException or UnauthorizedAccessException)
        {
            throw new CliException($"The certificate authority in {file} cannot be read. Give it again with 'crosslab login --ca-certificate <file>'.", 2);
        }

        return policy;
    }

    public Guid? OrganizationId { get; set; }

    public void Dispose() => _http.Dispose();

    /// <summary>Sends a file as it is.</summary>
    public async Task<T> UploadAsync<T>(string path, string file, CancellationToken cancellationToken)
    {
        var bytes = await File.ReadAllBytesAsync(file, cancellationToken).ConfigureAwait(false);
        using var response = await SendRawAsync(HttpMethod.Post, path, bytes, cancellationToken).ConfigureAwait(false);
        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
        return await response.Content.ReadFromJsonAsync<T>(Json, cancellationToken).ConfigureAwait(false)
            ?? throw new CliException("The server sent an empty answer.");
    }

    public Task<T> GetAsync<T>(string path, CancellationToken cancellationToken) =>
        SendAsync<T>(HttpMethod.Get, path, null, cancellationToken);

    public Task<T> PostAsync<T>(string path, object? body, CancellationToken cancellationToken) =>
        SendAsync<T>(HttpMethod.Post, path, body, cancellationToken);

    public Task<T> PutAsync<T>(string path, object? body, CancellationToken cancellationToken) =>
        SendAsync<T>(HttpMethod.Put, path, body, cancellationToken);

    public async Task DeleteAsync(string path, CancellationToken cancellationToken)
    {
        using var response = await SendRawAsync(HttpMethod.Delete, path, null, cancellationToken).ConfigureAwait(false);
        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
    }

    public async Task<T> SendAsync<T>(HttpMethod method, string path, object? body, CancellationToken cancellationToken)
    {
        using var response = await SendRawAsync(method, path, body, cancellationToken).ConfigureAwait(false);
        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
        return await response.Content.ReadFromJsonAsync<T>(Json, cancellationToken).ConfigureAwait(false)
            ?? throw new CliException("The server sent an empty answer.");
    }

    /// <summary>Streams a response body to a file, which is replaced only once the download is complete.</summary>
    public async Task<long> DownloadAsync(string path, string file, CancellationToken cancellationToken)
    {
        using var response = await SendRawAsync(HttpMethod.Get, path, null, cancellationToken, HttpCompletionOption.ResponseHeadersRead)
            .ConfigureAwait(false);
        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
        var partial = file + ".part";
        await using (var target = File.Create(partial))
        {
            await response.Content.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
        }

        File.Move(partial, file, overwrite: true);
        return new FileInfo(file).Length;
    }

    /// <summary>Signs in with a password and returns tokens instead of cookies.</summary>
    public async Task<SignInResponse> LoginAsync(string email, string password, CancellationToken cancellationToken)
    {
        using var response = await _http.PostAsJsonAsync($"{ApiRoutes.Auth}/login?tokens=true", new LoginRequest(email, password), Json, cancellationToken)
            .ConfigureAwait(false);
        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
        return await response.Content.ReadFromJsonAsync<SignInResponse>(Json, cancellationToken).ConfigureAwait(false)
            ?? throw new CliException("The server sent an empty answer.");
    }

    public async Task LogoutAsync(CancellationToken cancellationToken)
    {
        if (_config is { CredentialKind: "password", Secret: { } refresh })
        {
            using var response = await _http.PostAsJsonAsync($"{ApiRoutes.Auth}/logout", new RefreshRequest(refresh), Json, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private async Task<HttpResponseMessage> SendRawAsync(
        HttpMethod method, string path, object? body, CancellationToken cancellationToken,
        HttpCompletionOption completion = HttpCompletionOption.ResponseContentRead)
    {
        var token = await GetBearerAsync(cancellationToken).ConfigureAwait(false);
        var response = await _http.SendAsync(Build(method, path, body, token), completion, cancellationToken).ConfigureAwait(false);

        // The cached access token may have been revoked or expired early; one refresh is worth a try.
        if (response.StatusCode == HttpStatusCode.Unauthorized && _apiKey is null && _config.CredentialKind == "password")
        {
            response.Dispose();
            _config.AccessToken = null;
            token = await GetBearerAsync(cancellationToken).ConfigureAwait(false);
            response = await _http.SendAsync(Build(method, path, body, token), completion, cancellationToken).ConfigureAwait(false);
        }

        return response;
    }

    private HttpRequestMessage Build(HttpMethod method, string path, object? body, string? token)
    {
        var request = new HttpRequestMessage(method, path);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (OrganizationId is { } organization && _apiKey is null)
        {
            request.Headers.Add(CrossLabHeaders.Organization, organization.ToString());
        }

        if (body is byte[] file)
        {
            request.Content = new ByteArrayContent(file);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        }
        else if (body is not null)
        {
            request.Content = JsonContent.Create(body, body.GetType(), options: Json);
        }

        return request;
    }

    private async Task<string?> GetBearerAsync(CancellationToken cancellationToken)
    {
        if (_apiKey is not null)
        {
            return _apiKey;
        }

        if (_config.CredentialKind != "password")
        {
            return null;
        }

        if (_config.AccessToken is { } access && _config.AccessExpiresAt > DateTimeOffset.UtcNow.AddSeconds(30))
        {
            return access;
        }

        if (_config.Secret is not { } refresh)
        {
            throw new CliException("Your saved sign-in cannot be read here. Run 'crosslab login' again.", 3);
        }

        using var response = await _http.PostAsJsonAsync($"{ApiRoutes.Auth}/refresh?tokens=true", new RefreshRequest(refresh), Json, cancellationToken)
            .ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            _config.ForgetCredentials();
            _config.Save(_environment.ConfigDirectory);
            throw new CliException("Your sign-in has expired or was revoked. Run 'crosslab login' again.", 3);
        }

        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
        var signedIn = await response.Content.ReadFromJsonAsync<SignInResponse>(Json, cancellationToken).ConfigureAwait(false);
        (_config.AccessToken, _config.AccessExpiresAt, _config.Secret) = (signedIn!.AccessToken, signedIn.AccessExpiresAt, signedIn.RefreshToken);
        _config.Save(_environment.ConfigDirectory);
        return signedIn.AccessToken;
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        var detail = Describe(text);
        var code = (int)response.StatusCode;
        throw response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => new CliException($"Not signed in or the credential is not valid ({code}). Run 'crosslab login'.", 3),
            HttpStatusCode.Forbidden => new CliException($"Not allowed ({code}){(detail is null ? "." : ": " + detail)}", 4),
            HttpStatusCode.NotFound => new CliException($"Not found ({code}){(detail is null ? "." : ": " + detail)}", 5),
            HttpStatusCode.TooManyRequests => new CliException($"A limit is reached ({code}){(detail is null ? "." : ": " + detail)}", 7),
            HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout =>
                new CliException($"The server is not ready ({code}){(detail is null ? "." : ": " + detail)}", 6),
            _ => new CliException($"The server refused the request ({code}){(detail is null ? "." : ": " + detail)}"),
        };
    }

    /// <summary>The readable part of an ASP.NET problem response.</summary>
    internal static string? Describe(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            if (root.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Object)
            {
                var messages = errors.EnumerateObject().SelectMany(e => e.Value.EnumerateArray().Select(v => v.GetString())).OfType<string>().ToList();
                if (messages.Count > 0)
                {
                    return string.Join(" ", messages);
                }
            }

            foreach (var name in new[] { "detail", "title", "error", "message" })
            {
                if (root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String)
                {
                    return value.GetString();
                }
            }
        }
        catch (JsonException)
        {
        }

        return null;
    }
}
