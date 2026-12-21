using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using CrossLab.Application.Abstractions;

namespace CrossLab.Infrastructure.Gateway;

/// <summary>
/// Connections from the control plane to node gateways. A node with a self-signed certificate is trusted only
/// if it presents a certificate whose fingerprint it reported over its own authenticated heartbeat.
/// </summary>
public sealed class NodeConnections : IDisposable
{
    // Keyed by fingerprints: a connection opened under an old certificate is never reused after it was replaced.
    private readonly ConcurrentDictionary<string, SocketsHttpHandler> _handlers = new(StringComparer.Ordinal);

    public HttpMessageInvoker InvokerFor(GatewayTarget target) => new(HandlerFor(target), disposeHandler: false);

    public HttpClient CreateClient(GatewayTarget target, TimeSpan timeout) =>
        new(HandlerFor(target), disposeHandler: false) { Timeout = timeout };

    public void Dispose()
    {
        foreach (var handler in _handlers.Values)
        {
            handler.Dispose();
        }
    }

    private SocketsHttpHandler HandlerFor(GatewayTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return _handlers.GetOrAdd(string.Join(',', target.Pins), static (_, pins) => CreateHandler(pins), target.Pins);
    }

    private static SocketsHttpHandler CreateHandler(IReadOnlyList<string> pins)
    {
        var handler = new SocketsHttpHandler
        {
            UseProxy = false,
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.None,
            UseCookies = false,
            ActivityHeadersPropagator = DistributedContextPropagator.CreatePassThroughPropagator(),
            ConnectTimeout = TimeSpan.FromSeconds(10),
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            ConnectCallback = ConnectAsync,
        };
        if (pins.Count > 0)
        {
            handler.SslOptions = new SslClientAuthenticationOptions
            {
                RemoteCertificateValidationCallback = (_, certificate, _, _) => IsPinned(certificate, pins, DateTimeOffset.UtcNow),
            };
        }

        return handler;
    }

    internal static bool IsPinned(X509Certificate? certificate, IReadOnlyList<string> pins, DateTimeOffset now)
    {
        if (certificate is not X509Certificate2 presented || now < presented.NotBefore || now > presented.NotAfter)
        {
            return false;
        }

        var fingerprint = presented.GetCertHashString(HashAlgorithmName.SHA256);
        return pins.Contains(fingerprint, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A node chooses its own gateway address, so it could name a cloud metadata service. Those live on
    /// link-local addresses, where no node ever is.
    /// </summary>
    private static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, cancellationToken).ConfigureAwait(false);
        var allowed = addresses.Where(a => !IsLinkLocal(a)).ToArray();
        if (allowed.Length == 0)
        {
            throw new HttpRequestException("The node's gateway address is not allowed.");
        }

        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(allowed, context.DnsEndPoint.Port, cancellationToken).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    internal static bool IsLinkLocal(IPAddress address)
    {
        var ip = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        return ip.IsIPv6LinkLocal || (ip.AddressFamily == AddressFamily.InterNetwork && ip.GetAddressBytes() is [169, 254, ..]);
    }
}
