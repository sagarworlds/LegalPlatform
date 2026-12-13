using System;
using System.Threading;
using System.Threading.Tasks;
using MailKit.Net.Smtp;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using MimeKit;
using NotificationService.Domain;

namespace NotificationService.Providers;

public class EmailNotificationProvider : INotificationProvider
{
    private readonly IConfiguration _configuration;
    private readonly ILogger<EmailNotificationProvider> _logger;

    public string Channel => "Email";

    public EmailNotificationProvider(IConfiguration configuration, ILogger<EmailNotificationProvider> logger)
    {
        _configuration = configuration;
        _logger = logger;
    }

    public async Task<bool> SendAsync(Notification notification, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(notification.RecipientEmail))
        {
            _logger.LogError("Notification {NotificationId} has no recipient address; cannot send email.", notification.Id);
            return false;
        }

        if (!MailboxAddress.TryParse(notification.RecipientEmail.Trim(), out var recipientAddress))
        {
            _logger.LogError("Notification {NotificationId} has an invalid recipient address; cannot send email.", notification.Id);
            return false;
        }

        var smtp = _configuration.GetSection("Smtp");
        var host = smtp["Host"] ?? "localhost";
        var port = int.TryParse(smtp["Port"], out var p) ? p : 1025;
        var user = smtp["User"];
        var password = smtp["Password"];

        // Mailpit accepts plaintext with no auth; hosted providers require StartTls plus credentials.
        var socketOptions = bool.TryParse(smtp["UseStartTls"], out var useStartTls) && useStartTls
            ? MailKit.Security.SecureSocketOptions.StartTls
            : MailKit.Security.SecureSocketOptions.None;

        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(
            smtp["FromName"] ?? "Legal Platform",
            smtp["FromAddress"] ?? "no-reply@legalplatform.com"));
        message.To.Add(recipientAddress);
        message.Subject = notification.Subject;
        message.Body = new TextPart("plain")
        {
            Text = notification.Message
        };

        try
        {
            using var client = new SmtpClient();
            await client.ConnectAsync(host, port, socketOptions, cancellationToken);

            if (!string.IsNullOrWhiteSpace(user))
            {
                await client.AuthenticateAsync(user, password ?? string.Empty, cancellationToken);
            }

            await client.SendAsync(message, cancellationToken);
            await client.DisconnectAsync(true, cancellationToken);

            _logger.LogInformation("Email notification {NotificationId} sent via {Host}:{Port}", notification.Id, host, port);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send email notification {NotificationId} via {Host}:{Port}", notification.Id, host, port);
            throw;
        }
    }
}
