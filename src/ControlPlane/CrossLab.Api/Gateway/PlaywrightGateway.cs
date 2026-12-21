using System.Net.Http.Headers;
using System.Text;
using CrossLab.Api.Access;
using CrossLab.Application.Sessions;
using CrossLab.Contracts;
using CrossLab.Contracts.Sessions;
using CrossLab.Domain.Sessions;

namespace CrossLab.Api.Gateway;

/// <summary>
/// Forwards Playwright WebSocket connections to the assigned node gateway after authenticating the
/// session access token.
/// </summary>
internal static class PlaywrightGateway
{
    public static IEndpointRouteBuilder MapPlaywrightGateway(this IEndpointRouteBuilder app)
    {
        app.MapGet($"{ApiRoutes.Playwright}/{{id:guid}}", HandleAsync).ExcludeFromDescription().Allow(AccessKind.OwnSecret);
        return app;
    }

    private static async Task HandleAsync(
        Guid id,
        string? token,
        HttpContext context,
        SessionService sessions,
        GatewayForwarder forwarder)
    {
        var ct = context.RequestAborted;
        var presented = ReadToken(context, token);
        var session = !string.IsNullOrEmpty(presented)
            ? await sessions.FindForClientAsync(id, presented, ct)
            : null;
        if (session is null)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        if (session.Engine != SessionEngine.Playwright)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        if (await sessions.FindLiveTargetAsync(session.Id, ct) is not { } target)
        {
            context.Response.StatusCode = StatusCodes.Status409Conflict;
            return;
        }

        await sessions.MarkPlaywrightConnectedAsync(session.Id, ct);
        await forwarder.ForwardAsync(context, target, GatewayRoutes.Playwright(session.Id));
    }

    private static string? ReadToken(HttpContext context, string? queryToken)
    {
        if (AuthenticationHeaderValue.TryParse(context.Request.Headers.Authorization, out var header))
        {
            if (string.Equals(header.Scheme, "Bearer", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(header.Parameter))
            {
                return header.Parameter.Trim();
            }

            if (string.Equals(header.Scheme, "Basic", StringComparison.OrdinalIgnoreCase) && header.Parameter is not null)
            {
                Span<byte> buffer = stackalloc byte[256];
                if (Convert.TryFromBase64String(header.Parameter, buffer, out var length))
                {
                    var pair = Encoding.UTF8.GetString(buffer[..length]).Split(':', 2);
                    if (pair.Length == 2)
                    {
                        return pair[1];
                    }
                }
            }
        }

        return string.IsNullOrWhiteSpace(queryToken) ? null : queryToken.Trim();
    }
}
