using System.IO.Compression;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using CrossLab.Application.Abstractions;
using CrossLab.Contracts.Sessions;
using Microsoft.Extensions.Logging;

namespace CrossLab.Infrastructure.Gateway;

/// <summary>Collects evidence through a node's gateway using ordinary WebDriver calls.</summary>
internal sealed partial class HttpNodeGateway(NodeConnections connections, ILogger<HttpNodeGateway> logger) : INodeGateway
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);
    private const int MaxDownloads = 20;
    private const int MaxDownloadBytes = 25 * 1024 * 1024;

    public async Task<byte[]?> CaptureScreenshotAsync(GatewayTarget target, string webDriverSessionId, CancellationToken cancellationToken)
    {
        using var request = CreateRequest(HttpMethod.Get, target, $"session/{Uri.EscapeDataString(webDriverSessionId)}/screenshot");
        var value = await SendAsync(request, target, cancellationToken).ConfigureAwait(false);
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

    public Task<byte[]?> GetBrowserLogAsync(GatewayTarget target, string webDriverSessionId, CancellationToken cancellationToken) =>
        GetLogAsync(target, webDriverSessionId, "browser", cancellationToken);

    public Task<byte[]?> GetPerformanceLogAsync(GatewayTarget target, string webDriverSessionId, CancellationToken cancellationToken) =>
        GetLogAsync(target, webDriverSessionId, "performance", cancellationToken);

    public async Task<bool> SetNetworkProfileAsync(
        GatewayTarget target, string webDriverSessionId, NetworkProfile? profile, CancellationToken cancellationToken)
    {
        using var request = CreateRequest(
            profile is null ? HttpMethod.Delete : HttpMethod.Post,
            target,
            $"session/{Uri.EscapeDataString(webDriverSessionId)}/chromium/network_conditions");
        if (profile is not null)
        {
            request.Content = JsonContent.Create(new { network_conditions = profile.ToChromiumConditions() });
        }

        return await SendAsync(request, target, cancellationToken).ConfigureAwait(false) is not null;
    }

    public async Task<IReadOnlyList<DownloadedFile>> GetDownloadsAsync(
        GatewayTarget target, string webDriverSessionId, CancellationToken cancellationToken)
    {
        var path = $"session/{Uri.EscapeDataString(webDriverSessionId)}/se/files";
        using var list = CreateRequest(HttpMethod.Get, target, path);
        if (await SendAsync(list, target, cancellationToken).ConfigureAwait(false) is not { ValueKind: JsonValueKind.Object } listed
            || !listed.TryGetProperty("names", out var names) || names.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        List<DownloadedFile> files = [];
        foreach (var name in names.EnumerateArray().Select(n => n.GetString()).OfType<string>().Take(MaxDownloads))
        {
            using var fetch = CreateRequest(HttpMethod.Post, target, path);
            fetch.Content = JsonContent.Create(new { name });
            if (await SendAsync(fetch, target, cancellationToken).ConfigureAwait(false) is { ValueKind: JsonValueKind.Object } file
                && file.TryGetProperty("contents", out var contents) && contents.TryGetBytesFromBase64(out var zip)
                && await UnzipFirstAsync(zip, cancellationToken).ConfigureAwait(false) is { } content)
            {
                files.Add(new DownloadedFile(name, content));
            }
        }

        return files;
    }

    /// <summary>The grid wraps each file in a zip. The unpacked size is bounded while reading, not trusted from the header.</summary>
    internal static async Task<byte[]?> UnzipFirstAsync(byte[] zip, CancellationToken cancellationToken)
    {
        try
        {
            using var stream = new MemoryStream(zip);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
            if (archive.Entries.Count == 0)
            {
                return null;
            }

            var entry = await archive.Entries[0].OpenAsync(cancellationToken).ConfigureAwait(false);
            await using (entry.ConfigureAwait(false))
            {
                using var content = new MemoryStream();
                var buffer = new byte[81920];
                int read;
                while ((read = await entry.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    if (content.Length + read > MaxDownloadBytes)
                    {
                        return null;
                    }

                    await content.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                }

                return content.ToArray();
            }
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    private async Task<byte[]?> GetLogAsync(GatewayTarget target, string webDriverSessionId, string type, CancellationToken cancellationToken)
    {
        // Chromium only; other drivers answer with an error, which is treated as "not supported".
        using var request = CreateRequest(HttpMethod.Post, target, $"session/{Uri.EscapeDataString(webDriverSessionId)}/se/log");
        request.Content = JsonContent.Create(new { type });
        var value = await SendAsync(request, target, cancellationToken).ConfigureAwait(false);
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

    private async Task<JsonElement?> SendAsync(HttpRequestMessage request, GatewayTarget target, CancellationToken cancellationToken)
    {
        try
        {
            using var http = connections.CreateClient(target, Timeout);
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
            LogEvidenceFailed(ex, target.SessionId);
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not collect evidence for session {SessionId}")]
    private partial void LogEvidenceFailed(Exception exception, Guid sessionId);
}
