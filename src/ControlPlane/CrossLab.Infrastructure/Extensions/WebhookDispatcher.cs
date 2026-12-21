using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using CrossLab.Application.Abstractions;
using CrossLab.Application.Operations;
using CrossLab.Contracts.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CrossLab.Infrastructure.Extensions;

/// <summary>
/// Sends events to the webhooks of extensions, each through its own small queue: a receiver that is slow or down
/// delays and loses only its own events. Nothing is kept across a restart, so receivers that must not miss
/// anything also read the API.
/// </summary>
public sealed partial class WebhookDispatcher : BackgroundService, IIntegrationEventSink
{
    public const string ClientName = "extension-webhooks";
    private const int QueueLength = 1000;

    /// <summary>Waits before the second and third attempt. Tests shorten them.</summary>
    internal static TimeSpan[] RetryDelays { get; set; } = [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(10)];

    private readonly List<Receiver> _receivers;
    private readonly IHttpClientFactory _clients;
    private readonly ILogger<WebhookDispatcher> _logger;

    private sealed record Receiver(string ExtensionId, byte[] Secret, ExtensionWebhook Webhook, Channel<IntegrationEventDto> Queue);

    public WebhookDispatcher(ExtensionCatalogue extensions, IHttpClientFactory clients, ILogger<WebhookDispatcher> logger)
    {
        ArgumentNullException.ThrowIfNull(extensions);
        (_clients, _logger) = (clients, logger);
        _receivers = extensions.Webhooks.Select(w => new Receiver(
            w.ExtensionId, Encoding.UTF8.GetBytes(w.Secret), w.Webhook,
            Channel.CreateBounded<IntegrationEventDto>(new BoundedChannelOptions(QueueLength) { FullMode = BoundedChannelFullMode.DropWrite }))).ToList();
    }

    public bool HasReceivers => _receivers.Count > 0;

    public void Publish(IntegrationEventDto integrationEvent)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        foreach (var receiver in _receivers.Where(r => r.Webhook.Events.Contains(integrationEvent.Type)
            && (r.Webhook.OrganizationId is not { } only || only == integrationEvent.OrganizationId)))
        {
            receiver.Queue.Writer.TryWrite(integrationEvent);
        }
    }

    /// <summary>What a receiver computes to check that a delivery is genuine.</summary>
    public static string Sign(byte[] secret, string timestamp, string body) =>
        "sha256=" + Convert.ToHexStringLower(HMACSHA256.HashData(secret, Encoding.UTF8.GetBytes($"{timestamp}.{body}")));

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(_receivers.Select(r => PumpAsync(r, stoppingToken)));

    private async Task PumpAsync(Receiver receiver, CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var integrationEvent in receiver.Queue.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                await DeliverAsync(receiver, integrationEvent, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private async Task DeliverAsync(Receiver receiver, IntegrationEventDto integrationEvent, CancellationToken cancellationToken)
    {
        var body = JsonSerializer.Serialize(integrationEvent, JsonSerializerOptions.Web);
        for (var attempt = 0; ; attempt++)
        {
            string problem;
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, receiver.Webhook.Url)
                {
                    Content = new StringContent(body, Encoding.UTF8, new MediaTypeHeaderValue("application/json")),
                };
                var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture);
                request.Headers.Add(IntegrationEvents.TimestampHeader, timestamp);
                request.Headers.Add(IntegrationEvents.SignatureHeader, Sign(receiver.Secret, timestamp, body));
                request.Headers.Add(IntegrationEvents.EventHeader, integrationEvent.Type);
                request.Headers.Add(IntegrationEvents.DeliveryHeader, integrationEvent.Id.ToString());
                using var response = await _clients.CreateClient(ClientName)
                    .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                {
                    return;
                }

                problem = $"HTTP {(int)response.StatusCode}";
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
            {
                problem = ex is TaskCanceledException ? "timed out" : "could not connect";
            }

            if (attempt >= RetryDelays.Length)
            {
                LogGaveUp(receiver.ExtensionId, receiver.Webhook.Name, integrationEvent.Type, integrationEvent.Id, problem);
                return;
            }

            await Task.Delay(RetryDelays[attempt], cancellationToken).ConfigureAwait(false);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Extension {Extension}: webhook {Webhook} did not accept {Event} {EventId}: {Problem}")]
    private partial void LogGaveUp(string extension, string webhook, string @event, Guid eventId, string problem);
}
