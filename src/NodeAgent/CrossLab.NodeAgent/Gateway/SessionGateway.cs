using System.Net;
using System.Security.Cryptography;
using System.Text;
using CrossLab.Contracts.Sessions;
using CrossLab.NodeAgent.Runtime;
using CrossLab.NodeAgent.Sessions;
using Yarp.ReverseProxy.Forwarder;

namespace CrossLab.NodeAgent.Gateway;

/// <summary>
/// The only way into a browser container from outside this machine. Every request must carry the
/// session's runtime secret, which only the control plane has.
/// </summary>
internal static class SessionGateway
{
    private static readonly HttpMessageInvoker Client = new(new SocketsHttpHandler
    {
        UseProxy = false,
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.None,
        UseCookies = false,
        ConnectTimeout = TimeSpan.FromSeconds(10),
    });

    private static readonly ForwarderRequestConfig RequestConfig = new() { ActivityTimeout = TimeSpan.FromMinutes(6) };

    public static IEndpointRouteBuilder MapSessionGateway(this IEndpointRouteBuilder app)
    {
        app.Map("sessions/{id:guid}/wd/{**path}", ForwardWebDriverAsync);
        app.MapGet("sessions/{id:guid}/vnc", ForwardViewerAsync);
        app.MapGet("sessions/{id:guid}/pw", ForwardPlaywrightAsync);
        return app;
    }

    private static async Task ForwardWebDriverAsync(
        Guid id, string? path, HttpContext context, SessionSupervisor supervisor, IHttpForwarder forwarder)
    {
        if (await AuthorizeAsync(id, context, supervisor) is not { } live)
        {
            return;
        }

        var segments = (path ?? string.Empty).Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0 || segments.Any(s => s is "." or "..") || segments[0] is not ("session" or "status"))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        var destination = new Uri(
            live.Endpoints.WebDriver, string.Join('/', segments.Select(Uri.EscapeDataString)) + context.Request.QueryString);
        await ForwardAsync(context, forwarder, destination, live, sendRouterAuth: true);
    }

    private static async Task ForwardViewerAsync(Guid id, HttpContext context, SessionSupervisor supervisor, IHttpForwarder forwarder)
    {
        if (await AuthorizeAsync(id, context, supervisor) is { } live)
        {
            await ForwardAsync(context, forwarder, new Uri(live.Endpoints.Viewer, "websockify"), live, sendRouterAuth: true);
        }
    }

    private static async Task ForwardPlaywrightAsync(Guid id, HttpContext context, SessionSupervisor supervisor, IHttpForwarder forwarder)
    {
        if (await AuthorizeAsync(id, context, supervisor) is { } live)
        {
            var destination = live.Endpoints.Playwright ?? live.Endpoints.WebDriver;
            await ForwardAsync(context, forwarder, destination, live, sendRouterAuth: false);
        }
    }

    private static async Task<LiveSession?> AuthorizeAsync(Guid id, HttpContext context, SessionSupervisor supervisor)
    {
        var presented = context.Request.Headers[GatewayRoutes.SessionKeyHeader].ToString();
        var live = await supervisor.FindLiveAsync(id, context.RequestAborted);
        // Unknown sessions and wrong keys look the same.
        if (live is null || !CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(presented), Encoding.UTF8.GetBytes(live.RuntimeSecret)))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return null;
        }

        return live;
    }

    private static async Task ForwardAsync(HttpContext context, IHttpForwarder forwarder, Uri destination, LiveSession live, bool sendRouterAuth)
    {
        var error = await forwarder.SendAsync(
            context, destination.GetLeftPart(UriPartial.Authority), Client, RequestConfig, new Transformer(destination, live, sendRouterAuth));
        if (error != ForwarderError.None && !context.Response.HasStarted)
        {
            context.Response.StatusCode = StatusCodes.Status502BadGateway;
        }
    }

    private sealed class Transformer(Uri destination, LiveSession live, bool sendRouterAuth) : HttpTransformer
    {
        public override async ValueTask TransformRequestAsync(
            HttpContext httpContext, HttpRequestMessage proxyRequest, string destinationPrefix, CancellationToken cancellationToken)
        {
            await base.TransformRequestAsync(httpContext, proxyRequest, destinationPrefix, cancellationToken);
            proxyRequest.RequestUri = destination;
            proxyRequest.Headers.Host = null;
            proxyRequest.Headers.Remove(GatewayRoutes.SessionKeyHeader);
            if (sendRouterAuth)
            {
                proxyRequest.Headers.Authorization = BrowserProbe.RouterAuthorization(live.RuntimeSecret);
            }
            else
            {
                proxyRequest.Headers.Authorization = null;
            }
        }
    }
}
