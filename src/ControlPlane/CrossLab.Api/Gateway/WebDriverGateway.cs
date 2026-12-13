using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CrossLab.Application.Abstractions;
using CrossLab.Application.Sessions;
using CrossLab.Contracts;
using CrossLab.Contracts.Sessions;
using CrossLab.Domain.Sessions;

namespace CrossLab.Api.Gateway;

/// <summary>
/// The <c>/wd/hub</c> endpoint. HTTP Basic credentials (session id and access token) select the one
/// browser a client may talk to, so a client can never address another session.
/// </summary>
internal static class WebDriverGateway
{
    private const int MaxNewSessionBytes = 1024 * 1024;

    public static IEndpointRouteBuilder MapWebDriverGateway(this IEndpointRouteBuilder app)
    {
        app.Map($"{ApiRoutes.WebDriver}/{{**path}}", HandleAsync).ExcludeFromDescription();
        return app;
    }

    private static async Task HandleAsync(
        HttpContext context,
        string? path,
        SessionService sessions,
        GatewayForwarder forwarder,
        IHttpClientFactory clients)
    {
        var ct = context.RequestAborted;
        var session = TryReadCredentials(context, out var id, out var token)
            ? await sessions.FindForClientAsync(id, token, ct)
            : null;
        if (session is null)
        {
            context.Response.Headers.WWWAuthenticate = "Basic realm=\"CrossLab session\"";
            await WriteErrorAsync(context, StatusCodes.Status401Unauthorized, "session not created", "Invalid CrossLab session credentials.");
            return;
        }

        var segments = (path ?? string.Empty).Split('/', StringSplitOptions.RemoveEmptyEntries);
        // Only WebDriver commands: the Selenium server's own administration endpoints stay private.
        if (segments.Length == 0
            || segments.Any(s => s is "." or "..")
            || !(segments[0] == "session" || segments is ["status"]))
        {
            await WriteErrorAsync(context, StatusCodes.Status404NotFound, "unknown command", "Unknown WebDriver command.");
            return;
        }

        var isDelete = HttpMethods.IsDelete(context.Request.Method);
        if (session.Mode != SessionMode.Automated)
        {
            await WriteErrorAsync(context, StatusCodes.Status403Forbidden, "session not created", "This CrossLab session is for manual testing.");
            return;
        }

        var endsSession = isDelete && segments.Length == 2;
        var target = await sessions.FindLiveTargetAsync(session.Id, ct);
        if (target is null)
        {
            if (endsSession)
            {
                await WriteValueAsync(context);
                return;
            }

            await WriteErrorAsync(
                context, StatusCodes.Status500InternalServerError,
                segments.Length == 1 ? "session not created" : "invalid session id",
                $"The CrossLab session is {session.State}; a browser is available only while it is Ready or Running.");
            return;
        }

        if (segments.Length > 1 && !string.Equals(segments[1], session.WebDriverSessionId, StringComparison.Ordinal))
        {
            await WriteErrorAsync(context, StatusCodes.Status404NotFound, "invalid session id", "Unknown WebDriver session.");
            return;
        }

        if (endsSession)
        {
            // driver.Quit(): stop through the lifecycle so evidence is captured while the browser is alive.
            await sessions.StopAsync(session.Id, ct);
            await WriteValueAsync(context);
            return;
        }

        var relative = string.Join('/', segments.Select(Uri.EscapeDataString));
        if (segments is ["session"] && HttpMethods.IsPost(context.Request.Method))
        {
            await CreateDriverSessionAsync(context, session, target, sessions, clients);
            return;
        }

        await forwarder.ForwardAsync(
            context, target, GatewayRoutes.WebDriver(session.Id, relative) + context.Request.QueryString);
    }

    private static async Task CreateDriverSessionAsync(
        HttpContext context, BrowserSession session, GatewayTarget target, SessionService sessions, IHttpClientFactory clients)
    {
        var ct = context.RequestAborted;
        if (session.WebDriverSessionId is not null)
        {
            await WriteErrorAsync(context, StatusCodes.Status500InternalServerError, "session not created", "This CrossLab session already has a driver.");
            return;
        }

        if (context.Request.ContentLength > MaxNewSessionBytes
            || await ReadNewSessionAsync(context, session.Browser) is not { } body)
        {
            await WriteErrorAsync(context, StatusCodes.Status400BadRequest, "invalid argument", "The new session request is not valid JSON.");
            return;
        }

        using var request = new HttpRequestMessage(
            HttpMethod.Post, GatewayForwarder.Destination(target, GatewayRoutes.WebDriver(session.Id, "session")))
        {
            Content = new StringContent(body, Encoding.UTF8, new MediaTypeHeaderValue("application/json")),
        };
        request.Headers.Add(GatewayRoutes.SessionKeyHeader, target.RuntimeSecret);

        using var client = clients.CreateClient(nameof(WebDriverGateway));
        using var response = await client.SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);

        if (response.IsSuccessStatusCode && TryParse(text) is { } reply && reply["value"] is JsonObject value
            && value["sessionId"]?.GetValue<string>() is { Length: > 0 and <= 128 } driverSessionId)
        {
            await sessions.AttachWebDriverSessionAsync(session.Id, driverSessionId, ct);
            if (value["capabilities"] is JsonObject capabilities)
            {
                // These are internal container addresses that clients cannot and should not reach.
                capabilities.Remove("se:cdp");
                capabilities.Remove("se:vnc");
                capabilities.Remove("se:vncLocalAddress");
            }

            text = reply.ToJsonString();
        }

        context.Response.StatusCode = (int)response.StatusCode;
        context.Response.ContentType = "application/json; charset=utf-8";
        await context.Response.WriteAsync(text, ct);
    }

    /// <summary>Reads the request and, for Chrome, turns on console logging so it can be kept as evidence.</summary>
    private static async Task<string?> ReadNewSessionAsync(HttpContext context, string browser)
    {
        using var reader = new StreamReader(context.Request.Body, Encoding.UTF8);
        var text = await reader.ReadToEndAsync(context.RequestAborted);
        if (text.Length > MaxNewSessionBytes || TryParse(text) is not { } root)
        {
            return null;
        }

        if (browser == "chrome"
            && root["capabilities"] is JsonObject capabilities
            && capabilities["alwaysMatch"] is null or JsonObject
            && !(capabilities["firstMatch"] as JsonArray ?? []).Any(m => m is JsonObject o && o.ContainsKey("goog:loggingPrefs")))
        {
            if (capabilities["alwaysMatch"] is not JsonObject always)
            {
                always = [];
                capabilities["alwaysMatch"] = always;
            }

            if (!always.ContainsKey("goog:loggingPrefs"))
            {
                always["goog:loggingPrefs"] = new JsonObject { ["browser"] = "ALL" };
            }
        }

        return root.ToJsonString();
    }

    private static JsonObject? TryParse(string text)
    {
        try
        {
            return JsonNode.Parse(text) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool TryReadCredentials(HttpContext context, out Guid id, out string token)
    {
        id = default;
        token = string.Empty;
        if (!AuthenticationHeaderValue.TryParse(context.Request.Headers.Authorization, out var header)
            || !string.Equals(header.Scheme, "Basic", StringComparison.OrdinalIgnoreCase)
            || header.Parameter is null)
        {
            return false;
        }

        Span<byte> buffer = stackalloc byte[256];
        if (!Convert.TryFromBase64String(header.Parameter, buffer, out var length))
        {
            return false;
        }

        var pair = Encoding.UTF8.GetString(buffer[..length]).Split(':', 2);
        if (pair.Length != 2 || !Guid.TryParse(pair[0], out id))
        {
            return false;
        }

        token = pair[1];
        return true;
    }

    private static Task WriteValueAsync(HttpContext context) =>
        context.Response.WriteAsJsonAsync(new { value = (object?)null }, context.RequestAborted);

    private static Task WriteErrorAsync(HttpContext context, int status, string error, string message)
    {
        context.Response.StatusCode = status;
        return context.Response.WriteAsJsonAsync(
            new { value = new { error, message, stacktrace = string.Empty } }, context.RequestAborted);
    }
}
