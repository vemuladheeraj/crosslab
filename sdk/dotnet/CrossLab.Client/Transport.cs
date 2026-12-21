using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CrossLab.Contracts;
using CrossLab.Contracts.Identity;

namespace CrossLab.Client;

/// <summary>Sends requests: credentials, retries, sign-in renewal and errors are handled here for every operation.</summary>
internal sealed class Transport : IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly HttpClient _http;
    private readonly CrossLabClientOptions _options;
    private readonly TimeProvider _clock;
    private readonly SemaphoreSlim _renewal = new(1, 1);

    public Transport(HttpClient http, CrossLabClientOptions options, TimeProvider clock)
    {
        options.Validate();
        (_http, _options, _clock) = (http, options, clock);
    }

    public void Dispose() => _renewal.Dispose();

    public Guid? OrganizationId { get; set; }

    /// <summary>The tokens of a person's sign-in. Not used with an API key.</summary>
    public SignInResponse? SignIn { get; set; }

    /// <summary>Tells the owner of the tokens that they changed, so that it can store them.</summary>
    public Action<SignInResponse>? SignInChanged { get; set; }

    public async Task<T> GetAsync<T>(string path, CancellationToken cancellationToken) =>
        await ReadAsync<T>(() => new HttpRequestMessage(HttpMethod.Get, Address(path)), cancellationToken).ConfigureAwait(false);

    public async Task<T> SendAsync<T>(HttpMethod method, string path, object? body, CancellationToken cancellationToken) =>
        await ReadAsync<T>(() => Create(method, path, body), cancellationToken).ConfigureAwait(false);

    public async Task SendAsync(HttpMethod method, string path, object? body, CancellationToken cancellationToken) =>
        (await SendAsync(() => Create(method, path, body), HttpCompletionOption.ResponseContentRead, cancellationToken).ConfigureAwait(false)).Dispose();

    /// <summary>Uploads a stream once: it cannot be repeated, so the credential is renewed beforehand if needed.</summary>
    public async Task<T> UploadAsync<T>(string path, HttpContent content, CancellationToken cancellationToken)
    {
        if (SignIn is { } current && current.AccessExpiresAt <= _clock.GetUtcNow().AddMinutes(1))
        {
            await RenewAsync(current, cancellationToken).ConfigureAwait(false);
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, Address(path)) { Content = content };
        using var response = await SendOnceAsync(request, HttpCompletionOption.ResponseContentRead, Timeout.InfiniteTimeSpan, cancellationToken)
            .ConfigureAwait(false);
        await ThrowIfFailedAsync(response, cancellationToken).ConfigureAwait(false);
        return await DeserializeAsync<T>(response, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The caller disposes the response, which also ends the download.</summary>
    public Task<HttpResponseMessage> DownloadAsync(string path, CancellationToken cancellationToken) =>
        SendAsync(() => new HttpRequestMessage(HttpMethod.Get, Address(path)), HttpCompletionOption.ResponseHeadersRead, cancellationToken);

    /// <summary>Without a credential, for signing in.</summary>
    public async Task<T> SendAnonymousAsync<T>(HttpMethod method, string path, object? body, CancellationToken cancellationToken)
    {
        using var request = Create(method, path, body);
        using var response = await SendOnceAsync(request, HttpCompletionOption.ResponseContentRead, _options.Timeout, cancellationToken, anonymous: true)
            .ConfigureAwait(false);
        await ThrowIfFailedAsync(response, cancellationToken).ConfigureAwait(false);
        return await DeserializeAsync<T>(response, cancellationToken).ConfigureAwait(false);
    }

    private async Task<T> ReadAsync<T>(Func<HttpRequestMessage> create, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(create, HttpCompletionOption.ResponseContentRead, cancellationToken).ConfigureAwait(false);
        return await DeserializeAsync<T>(response, cancellationToken).ConfigureAwait(false);
    }

    private async Task<HttpResponseMessage> SendAsync(
        Func<HttpRequestMessage> create, HttpCompletionOption completion, CancellationToken cancellationToken)
    {
        var renewed = false;
        for (var attempt = 0; ; attempt++)
        {
            using var request = create();
            var repeatable = request.Method == HttpMethod.Get && attempt < _options.MaxRetries;
            var credential = SignIn;
            HttpResponseMessage response;
            try
            {
                response = await SendOnceAsync(request, completion, _options.Timeout, cancellationToken).ConfigureAwait(false);
            }
            catch (CrossLabConnectionException) when (repeatable)
            {
                await Task.Delay(Backoff(attempt), _clock, cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (response.StatusCode == HttpStatusCode.Unauthorized && !renewed && credential is not null)
            {
                response.Dispose();
                renewed = true;
                await RenewAsync(credential, cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (repeatable
                && response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable or HttpStatusCode.BadGateway)
            {
                var wait = RetryAfter(response) ?? Backoff(attempt);
                response.Dispose();
                await Task.Delay(wait, _clock, cancellationToken).ConfigureAwait(false);
                continue;
            }

            try
            {
                await ThrowIfFailedAsync(response, cancellationToken).ConfigureAwait(false);
                return response;
            }
            catch
            {
                response.Dispose();
                throw;
            }
        }
    }

    private async Task<HttpResponseMessage> SendOnceAsync(
        HttpRequestMessage request, HttpCompletionOption completion, TimeSpan timeout, CancellationToken cancellationToken, bool anonymous = false)
    {
        if (!anonymous)
        {
            var token = !string.IsNullOrWhiteSpace(_options.ApiKey) ? _options.ApiKey.Trim() : SignIn?.AccessToken;
            request.Headers.Authorization = token is null ? null : new AuthenticationHeaderValue("Bearer", token);
            if (OrganizationId is { } organization)
            {
                request.Headers.Add(CrossLabHeaders.Organization, organization.ToString());
            }
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        try
        {
            return await _http.SendAsync(request, completion, limit.Token).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new CrossLabConnectionException($"CrossLab at {_options.BaseUrl!.GetLeftPart(UriPartial.Authority)} could not be reached: {ex.Message}", ex);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new CrossLabConnectionException($"CrossLab did not answer within {timeout.TotalSeconds:0} seconds.", ex);
        }
    }

    /// <summary>A refresh token works once, so parallel requests must share one renewal.</summary>
    private async Task RenewAsync(SignInResponse stale, CancellationToken cancellationToken)
    {
        await _renewal.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (ReferenceEquals(SignIn, stale))
            {
                SignIn = await SendAnonymousAsync<SignInResponse>(
                    HttpMethod.Post, $"{ApiRoutes.Auth}/refresh?tokens=true", new RefreshRequest(stale.RefreshToken), cancellationToken).ConfigureAwait(false);
                SignInChanged?.Invoke(SignIn);
            }
        }
        finally
        {
            _renewal.Release();
        }
    }

    private HttpRequestMessage Create(HttpMethod method, string path, object? body) =>
        new(method, Address(path)) { Content = body is null ? null : JsonContent.Create(body, body.GetType(), options: Json) };

    /// <summary>The base address may have a path of its own, when a proxy serves CrossLab below one.</summary>
    private Uri Address(string path) => new($"{_options.BaseUrl!.AbsoluteUri.TrimEnd('/')}/{path.TrimStart('/')}");

    private static async Task<T> DeserializeAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            return await response.Content.ReadFromJsonAsync<T>(Json, cancellationToken).ConfigureAwait(false)
                ?? throw new CrossLabException("CrossLab sent an empty answer.");
        }
        catch (JsonException ex)
        {
            throw new CrossLabException("The answer is not from the CrossLab API. Check the address, and any proxy in front of it.", ex);
        }
    }

    private static async Task ThrowIfFailedAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        string? message = null, trace = null;
        var errors = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var body = await response.Content.ReadFromJsonAsync<JsonDocument>(Json, cancellationToken).ConfigureAwait(false);
            if (body?.RootElement is { ValueKind: JsonValueKind.Object } root)
            {
                message = Text(root, "detail") ?? Text(root, "title");
                trace = Text(root, "traceId");
                if (root.TryGetProperty("errors", out var fields) && fields.ValueKind == JsonValueKind.Object)
                {
                    errors = fields.Deserialize<Dictionary<string, string[]>>(Json) ?? errors;
                    message = errors.Count > 0 ? string.Join(" ", errors.SelectMany(e => e.Value)) : message;
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or HttpRequestException or NotSupportedException)
        {
            // Not from CrossLab, for example the error page of a proxy. The status still says what happened.
        }

        throw CrossLabApiException.Create(new ApiProblem(
            response.StatusCode, message ?? $"CrossLab answered with status {(int)response.StatusCode}.", errors, trace, RetryAfter(response)));
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static TimeSpan? RetryAfter(HttpResponseMessage response) =>
        response.Headers.RetryAfter?.Delta is { } delta ? (delta > TimeSpan.FromMinutes(1) ? TimeSpan.FromMinutes(1) : delta) : null;

    private static TimeSpan Backoff(int attempt) => TimeSpan.FromMilliseconds(500 * Math.Pow(2, attempt));
}
