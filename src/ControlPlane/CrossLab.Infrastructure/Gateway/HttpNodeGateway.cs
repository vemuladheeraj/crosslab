using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using CrossLab.Application.Abstractions;
using CrossLab.Contracts.Sessions;
using Microsoft.Extensions.Logging;

namespace CrossLab.Infrastructure.Gateway;

/// <summary>Collects evidence through a node's gateway using ordinary WebDriver calls.</summary>
internal sealed partial class HttpNodeGateway(HttpClient http, ILogger<HttpNodeGateway> logger) : INodeGateway
{
    public async Task<byte[]?> CaptureScreenshotAsync(GatewayTarget target, string webDriverSessionId, CancellationToken cancellationToken)
    {
        using var request = CreateRequest(HttpMethod.Get, target, $"session/{Uri.EscapeDataString(webDriverSessionId)}/screenshot");
        var value = await SendAsync(request, target.SessionId, cancellationToken).ConfigureAwait(false);
        if (value is not { ValueKind: JsonValueKind.String } png)
        {
            return null;
        }

        try
        {
            return png.GetBytesFromBase64();
        }
        catch (FormatException)
        {
            return null;
        }
    }

    public async Task<byte[]?> GetBrowserLogAsync(GatewayTarget target, string webDriverSessionId, CancellationToken cancellationToken)
    {
        // Chromium only; other drivers answer with an error, which is treated as "not supported".
        using var request = CreateRequest(HttpMethod.Post, target, $"session/{Uri.EscapeDataString(webDriverSessionId)}/se/log");
        request.Content = JsonContent.Create(new { type = "browser" });
        var value = await SendAsync(request, target.SessionId, cancellationToken).ConfigureAwait(false);
        return value is { ValueKind: JsonValueKind.Array } entries && entries.GetArrayLength() > 0
            ? Encoding.UTF8.GetBytes(entries.GetRawText())
            : null;
    }

    private static HttpRequestMessage CreateRequest(HttpMethod method, GatewayTarget target, string path)
    {
        var baseUrl = target.GatewayUrl.AbsoluteUri.TrimEnd('/') + "/";
        var request = new HttpRequestMessage(method, new Uri(new Uri(baseUrl), GatewayRoutes.WebDriver(target.SessionId, path)));
        request.Headers.Add(GatewayRoutes.SessionKeyHeader, target.RuntimeSecret);
        return request;
    }

    private async Task<JsonElement?> SendAsync(HttpRequestMessage request, Guid sessionId, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var body = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken).ConfigureAwait(false);
            return body.TryGetProperty("value", out var value) ? value : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException
            || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            LogEvidenceFailed(ex, sessionId);
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not collect evidence for session {SessionId}")]
    private partial void LogEvidenceFailed(Exception exception, Guid sessionId);
}
