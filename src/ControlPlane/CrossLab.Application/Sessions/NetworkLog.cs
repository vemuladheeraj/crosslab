using System.Collections.Frozen;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CrossLab.Application.Sessions;

public sealed record NetworkLogEntry(
    string Method, string Url, string? Type, int? Status, string? MimeType, long? TransferredBytes,
    double? DurationMs, string? Error, IReadOnlyDictionary<string, string> RequestHeaders, IReadOnlyDictionary<string, string> ResponseHeaders);

/// <summary>
/// Turns Chromium's performance log into a list of requests that is safe to keep. Bodies are never read. Header
/// values are kept only for a short list of harmless names, so a new kind of credential header is hidden too.
/// </summary>
public static partial class NetworkLog
{
    public const string Redacted = "[redacted]";
    private const int MaxEntries = 2000;
    private const int MaxValueLength = 1024;

    private static readonly FrozenSet<string> SafeHeaders = new[]
    {
        "accept", "accept-encoding", "accept-language", "accept-ranges", "access-control-allow-credentials",
        "access-control-allow-headers", "access-control-allow-methods", "access-control-allow-origin", "age", "allow",
        "cache-control", "connection", "content-encoding", "content-language", "content-length", "content-type",
        "cross-origin-embedder-policy", "cross-origin-opener-policy", "cross-origin-resource-policy", "date", "expires",
        "last-modified", "origin", "pragma", "retry-after", "server", "strict-transport-security", "timing-allow-origin",
        "transfer-encoding", "upgrade-insecure-requests", "user-agent", "vary", "x-content-type-options", "x-frame-options",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <param name="performanceLog">The JSON array that chromedriver returns for the "performance" log.</param>
    /// <returns>A JSON array of <see cref="NetworkLogEntry"/>, or null if there were no requests.</returns>
    public static byte[]? FromPerformanceLog(ReadOnlyMemory<byte> performanceLog)
    {
        var requests = new Dictionary<string, Request>(StringComparer.Ordinal);
        var order = new List<Request>();
        try
        {
            using var log = JsonDocument.Parse(performanceLog);
            if (log.RootElement.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            foreach (var entry in log.RootElement.EnumerateArray())
            {
                if (Text(entry, "message") is { } inner)
                {
                    Apply(inner, requests, order);
                }
            }
        }
        catch (JsonException)
        {
            return null;
        }

        return order.Count == 0
            ? null
            : JsonSerializer.SerializeToUtf8Bytes(order.Take(MaxEntries).Select(r => r.ToEntry()), JsonSerializerOptions.Web);
    }

    /// <summary>Removes credentials from a URL: user info, the fragment and every query value that is not a short number.</summary>
    public static string RedactUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return Redacted;
        }

        if (uri.Scheme is not ("http" or "https" or "ws" or "wss"))
        {
            // data: and blob: URLs carry content.
            return $"{uri.Scheme}:{Redacted}";
        }

        var query = string.Join('&', uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2))
            .Select(p => p.Length == 1 ? p[0] : ShortNumber().IsMatch(p[1]) ? $"{p[0]}={p[1]}" : $"{p[0]}={Redacted}"));
        var result = $"{uri.Scheme}://{uri.Authority}{uri.AbsolutePath}{(query.Length > 0 ? "?" + query : string.Empty)}";
        return Clip(result);
    }

    private static void Apply(string inner, Dictionary<string, Request> requests, List<Request> order)
    {
        using var document = JsonDocument.Parse(inner);
        if (!document.RootElement.TryGetProperty("message", out var message)
            || Text(message, "method") is not { } method
            || !method.StartsWith("Network.", StringComparison.Ordinal)
            || !message.TryGetProperty("params", out var p)
            || Text(p, "requestId") is not { } id)
        {
            return;
        }

        var at = Number(p, "timestamp");
        if (method == "Network.requestWillBeSent" && p.TryGetProperty("request", out var sent))
        {
            if (requests.TryGetValue(id, out var redirected) && p.TryGetProperty("redirectResponse", out var redirect))
            {
                redirected.Respond(redirect, at);
            }

            var request = new Request(
                Clip(Text(sent, "method") ?? "GET"), RedactUrl(Text(sent, "url") ?? string.Empty), Text(p, "type"), at, Headers(sent));
            requests[id] = request;
            order.Add(request);
        }
        else if (requests.TryGetValue(id, out var known))
        {
            switch (method)
            {
                case "Network.responseReceived" when p.TryGetProperty("response", out var response):
                    known.Respond(response, at);
                    break;
                case "Network.loadingFinished":
                    known.End = at;
                    known.Bytes = (long?)Number(p, "encodedDataLength");
                    break;
                case "Network.loadingFailed":
                    known.End = at;
                    known.Error = Clip(Text(p, "errorText") ?? "failed");
                    break;
            }
        }
    }

    private static Dictionary<string, string> Headers(JsonElement holder) =>
        holder.TryGetProperty("headers", out var headers) && headers.ValueKind == JsonValueKind.Object
            ? headers.EnumerateObject().Take(100)
                .DistinctBy(h => h.Name, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(h => Clip(h.Name), h => SafeHeaders.Contains(h.Name) ? Clip(h.Value.ToString()) : Redacted)
            : [];

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static double? Number(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : null;

    private static string Clip(string value) => value.Length <= MaxValueLength ? value : value[..MaxValueLength];

    [GeneratedRegex("^[0-9]{1,5}$")]
    private static partial Regex ShortNumber();

    private sealed class Request(string method, string url, string? type, double? start, Dictionary<string, string> headers)
    {
        private int? _status;
        private string? _mimeType;
        private Dictionary<string, string> _responseHeaders = [];

        public double? End { get; set; }

        public long? Bytes { get; set; }

        public string? Error { get; set; }

        public void Respond(JsonElement response, double? at)
        {
            _status = (int?)Number(response, "status");
            _mimeType = Text(response, "mimeType") is { } mime ? Clip(mime) : null;
            _responseHeaders = Headers(response);
            End ??= at;
        }

        public NetworkLogEntry ToEntry() => new(
            method, url, type, _status, _mimeType, Bytes,
            End is { } end && start is { } begin ? Math.Round((end - begin) * 1000, 1) : null,
            Error, headers, _responseHeaders);
    }
}
