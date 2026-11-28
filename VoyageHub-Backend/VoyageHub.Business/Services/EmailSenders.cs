using System;
using System.Threading;
using System.Threading.Tasks;
using Azure;
using Azure.Communication.Email;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using MimeKit;

namespace VoyageHub.Business.Services;

public sealed class NoneEmailSender : IEmailSender
{
    public Task<EmailSendResult> SendAsync(
        string to,
        string subject,
        string htmlBody,
        string textBody,
        CancellationToken cancellationToken = default)
    {
        return Task.FromResult(new EmailSendResult(EmailDeliveryStatus.NotConfigured));
    }
}

public sealed class SmtpEmailSender : IEmailSender
{
    private readonly IConfiguration _configuration;
    private readonly ILogger<SmtpEmailSender> _logger;

    public SmtpEmailSender(IConfiguration configuration, ILogger<SmtpEmailSender> logger)
    {
        _configuration = configuration;
        _logger = logger;
    }

    public async Task<EmailSendResult> SendAsync(
        string to,
        string subject,
        string htmlBody,
        string textBody,
        CancellationToken cancellationToken = default)
    {
        if (!EmailAddressValidator.TryValidate(to, out var toMailbox, out var toErr))
        {
            return new EmailSendResult(EmailDeliveryStatus.Failed, toErr);
        }

        var fromAddress = _configuration["Email:From"];
        if (!EmailAddressValidator.TryValidate(fromAddress, out var fromMailbox, out _))
        {
            return new EmailSendResult(EmailDeliveryStatus.Failed, "Email:From is missing or invalid.");
        }

        var host = _configuration["Email:Host"];
        if (string.IsNullOrWhiteSpace(host))
        {
            return new EmailSendResult(EmailDeliveryStatus.Failed, "Email:Host is missing.");
        }

        var port = int.TryParse(_configuration["Email:Port"], out var p) && p > 0 ? p : 1025;
        var useStartTls = bool.TryParse(_configuration["Email:UseStartTls"], out var tls) && tls;
        var user = _configuration["Email:User"];
        var password = _configuration["Email:Password"];

        var message = new MimeMessage();
        message.From.Add(fromMailbox!);
        message.To.Add(toMailbox!);
        message.Subject = subject;

        var builder = new BodyBuilder
        {
            HtmlBody = htmlBody,
            TextBody = textBody
        };
        message.Body = builder.ToMessageBody();

        try
        {
            using var client = new SmtpClient();
            var socketOptions = useStartTls ? SecureSocketOptions.StartTls : SecureSocketOptions.None;
            await client.ConnectAsync(host, port, socketOptions, cancellationToken);

            if (!string.IsNullOrWhiteSpace(user))
            {
                await client.AuthenticateAsync(user, password ?? string.Empty, cancellationToken);
            }

            await client.SendAsync(message, cancellationToken);
            await client.DisconnectAsync(true, cancellationToken);

            return new EmailSendResult(EmailDeliveryStatus.Sent);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "SMTP email delivery failed for recipient {Recipient}", toMailbox!.Address);
            return new EmailSendResult(EmailDeliveryStatus.Failed, "SMTP delivery failed.");
        }
    }
}

public interface IAcsEmailClient
{
    Task<EmailSendStatus> SendAsync(
        string from,
        string to,
        string subject,
        string htmlBody,
        string textBody,
        CancellationToken cancellationToken = default);
}

public sealed class AzureCommunicationEmailClientAdapter : IAcsEmailClient
{
    private readonly EmailClient _client;

    public AzureCommunicationEmailClientAdapter(string connectionString)
    {
        _client = new EmailClient(connectionString);
    }

    public async Task<EmailSendStatus> SendAsync(
        string from,
        string to,
        string subject,
        string htmlBody,
        string textBody,
        CancellationToken cancellationToken = default)
    {
        var content = new EmailContent(subject)
        {
            Html = htmlBody,
            PlainText = textBody
        };
        var message = new EmailMessage(from, to, content);
        var operation = await _client.SendAsync(WaitUntil.Completed, message, cancellationToken);
        return operation.Value.Status;
    }
}

public sealed class AzureCommunicationEmailSender : IEmailSender
{
    private readonly IConfiguration _configuration;
    private readonly ILogger<AzureCommunicationEmailSender> _logger;
    private readonly Func<string, IAcsEmailClient> _clientFactory;

    public AzureCommunicationEmailSender(
        IConfiguration configuration,
        ILogger<AzureCommunicationEmailSender> logger,
        Func<string, IAcsEmailClient>? clientFactory = null)
    {
        _configuration = configuration;
        _logger = logger;
        _clientFactory = clientFactory ?? (conn => new AzureCommunicationEmailClientAdapter(conn));
    }

    public async Task<EmailSendResult> SendAsync(
        string to,
        string subject,
        string htmlBody,
        string textBody,
        CancellationToken cancellationToken = default)
    {
        if (!EmailAddressValidator.TryValidate(to, out var toMailbox, out var toErr))
        {
            return new EmailSendResult(EmailDeliveryStatus.Failed, toErr);
        }

        var fromAddress = _configuration["Email:From"];
        if (!EmailAddressValidator.TryValidate(fromAddress, out var fromMailbox, out _))
        {
            return new EmailSendResult(EmailDeliveryStatus.Failed, "Email:From is missing or invalid.");
        }

        var connStr = _configuration["Email:AcsConnectionString"];
        if (string.IsNullOrWhiteSpace(connStr))
        {
            return new EmailSendResult(EmailDeliveryStatus.Failed, "Email:AcsConnectionString is missing.");
        }

        try
        {
            var client = _clientFactory(connStr);
            var status = await client.SendAsync(
                fromMailbox!.Address,
                toMailbox!.Address,
                subject,
                htmlBody,
                textBody,
                cancellationToken);

            return status == EmailSendStatus.Succeeded
                ? new EmailSendResult(EmailDeliveryStatus.Sent)
                : new EmailSendResult(EmailDeliveryStatus.Failed, $"ACS send returned status {status}.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Azure Communication Services email delivery failed for recipient {Recipient}", toMailbox!.Address);
            return new EmailSendResult(EmailDeliveryStatus.Failed, "Azure Communication Services delivery failed.");
        }
    }
}
