using System.Net;
using System.Net.Mail;
using System.Threading.Channels;
using CrossLab.Application.Abstractions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CrossLab.Infrastructure.Identity;

public sealed class MailOptions
{
    public const string SectionName = "Mail";

    /// <summary>SMTP server. Mail is off while this is empty.</summary>
    public string? Host { get; set; }

    public int Port { get; set; } = 587;

    /// <summary>STARTTLS. Turn off only for a relay on the same host.</summary>
    public bool UseTls { get; set; } = true;

    public string? UserName { get; set; }

    public string? Password { get; set; }

    public string From { get; set; } = "crosslab@localhost";
}

/// <summary>Sends queued messages one after the other. Undelivered mail is logged without its content, which holds secrets.</summary>
internal sealed partial class SmtpMailSender(IOptions<MailOptions> options, ILogger<SmtpMailSender> logger)
    : BackgroundService, IMailSender
{
    private readonly Channel<(string To, string Subject, string Body)> _queue =
        Channel.CreateBounded<(string, string, string)>(new BoundedChannelOptions(500) { FullMode = BoundedChannelFullMode.DropWrite });

    public bool IsConfigured => !string.IsNullOrWhiteSpace(options.Value.Host);

    public void Queue(string recipient, string subject, string body) => _queue.Writer.TryWrite((recipient, subject, body));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var (to, subject, body) in _queue.Reader.ReadAllAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                using var message = new MailMessage(options.Value.From, to, subject, body);
                using var client = new SmtpClient(options.Value.Host, options.Value.Port)
                {
                    EnableSsl = options.Value.UseTls,
                    Credentials = string.IsNullOrEmpty(options.Value.UserName)
                        ? null
                        : new NetworkCredential(options.Value.UserName, options.Value.Password),
                };
                await client.SendMailAsync(message, stoppingToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is SmtpException or FormatException or InvalidOperationException)
            {
                LogDeliveryFailed(ex, subject);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not deliver '{Subject}'")]
    private partial void LogDeliveryFailed(Exception exception, string subject);
}
