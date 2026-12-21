using CrossLab.Application.Abstractions;
using CrossLab.Contracts.Sessions;
using CrossLab.Infrastructure.Gateway;
using Yarp.ReverseProxy.Forwarder;

namespace CrossLab.Api.Gateway;

/// <summary>Streams HTTP and WebSocket traffic to a node gateway.</summary>
internal sealed class GatewayForwarder(IHttpForwarder forwarder, NodeConnections connections)
{
    // Page loads and script executions may legitimately take minutes.
    private static readonly ForwarderRequestConfig RequestConfig = new() { ActivityTimeout = TimeSpan.FromMinutes(6) };

    /// <param name="path">Path relative to the gateway root.</param>
    public async Task ForwardAsync(HttpContext context, GatewayTarget target, string path)
    {
        using var client = connections.InvokerFor(target);
        var error = await forwarder.SendAsync(
            context,
            target.GatewayUrl.AbsoluteUri,
            client,
            RequestConfig,
            new Transformer(Destination(target, path), target.RuntimeSecret)).ConfigureAwait(false);

        if (error != ForwarderError.None && !context.Response.HasStarted)
        {
            context.Response.StatusCode = StatusCodes.Status502BadGateway;
        }
    }

    public static Uri Destination(GatewayTarget target, string path) =>
        new(new Uri(target.GatewayUrl.AbsoluteUri.TrimEnd('/') + "/"), path);

    private sealed class Transformer(Uri destination, string sessionKey) : HttpTransformer
    {
        public override async ValueTask TransformRequestAsync(
            HttpContext httpContext, HttpRequestMessage proxyRequest, string destinationPrefix, CancellationToken cancellationToken)
        {
            await base.TransformRequestAsync(httpContext, proxyRequest, destinationPrefix, cancellationToken).ConfigureAwait(false);
            proxyRequest.RequestUri = destination;
            proxyRequest.Headers.Host = null;
            // Client credentials must never travel past the control plane.
            proxyRequest.Headers.Remove("Authorization");
            proxyRequest.Headers.Remove("Cookie");
            proxyRequest.Headers.Remove("Origin");
            proxyRequest.Headers.Remove(GatewayRoutes.SessionKeyHeader);
            proxyRequest.Headers.TryAddWithoutValidation(GatewayRoutes.SessionKeyHeader, sessionKey);
        }
    }
}
