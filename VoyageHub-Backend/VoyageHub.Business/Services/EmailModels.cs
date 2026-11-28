using System;
using System.Buffers;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using MimeKit;

namespace VoyageHub.Business.Services;

public enum EmailDeliveryStatus
{
    NotSent,
    Sent,
    Failed,
    NotConfigured
}

public sealed record EmailSendResult(EmailDeliveryStatus Status, string? ErrorMessage = null);

public interface IEmailSender
{
    Task<EmailSendResult> SendAsync(
        string to,
        string subject,
        string htmlBody,
        string textBody,
        CancellationToken cancellationToken = default);
}

public static class EmailAddressValidator
{
    private static readonly SearchValues<char> InvalidControlChars = SearchValues.Create("\r\n\0");

    public static bool TryValidate(string? address, out MailboxAddress? parsed, out string? error)
    {
        parsed = null;
        error = null;

        if (string.IsNullOrWhiteSpace(address))
        {
            error = "Email address is required.";
            return false;
        }

        if (address.AsSpan().IndexOfAny(InvalidControlChars) >= 0)
        {
            error = "Email address contains invalid control characters.";
            return false;
        }

        var trimmed = address.Trim();
        if (!MailboxAddress.TryParse(trimmed, out var mailbox) ||
            string.IsNullOrWhiteSpace(mailbox.Address) ||
            !mailbox.Address.Contains('@', StringComparison.Ordinal))
        {
            error = "Email address format is invalid.";
            return false;
        }

        var atIdx = mailbox.Address.IndexOf('@');
        if (atIdx <= 0 || atIdx >= mailbox.Address.Length - 1)
        {
            error = "Email address format is invalid.";
            return false;
        }

        parsed = mailbox;
        return true;
    }
}

public static class CredentialEmailTemplate
{
    public static (string Subject, string HtmlBody, string TextBody) Build(
        string fullName,
        string loginEmail,
        string tempPassword,
        DateTime expiresAtUtc,
        string? frontendBaseUrl)
    {
        var baseUrl = string.IsNullOrWhiteSpace(frontendBaseUrl)
            ? "http://localhost:4200"
            : frontendBaseUrl.Trim().TrimEnd('/');
        var loginUrl = $"{baseUrl}/login";
        var expiryText = $"{expiresAtUtc:yyyy-MM-dd HH:mm} UTC";

        const string subject = "Welcome to VoyageHub — Your Account Credentials";

        var encName = WebUtility.HtmlEncode(fullName);
        var encEmail = WebUtility.HtmlEncode(loginEmail);
        var encPwd = WebUtility.HtmlEncode(tempPassword);
        var encExpiry = WebUtility.HtmlEncode(expiryText);
        var encUrl = WebUtility.HtmlEncode(loginUrl);

        var htmlBody = $"""
            <!DOCTYPE html>
            <html>
            <body style="font-family: Arial, sans-serif; color: #1f2937; line-height: 1.5;">
              <h2>Welcome to VoyageHub, {encName}</h2>
              <p>Your corporate travel &amp; expense account has been created.</p>
              <p><strong>Login Email:</strong> {encEmail}<br/>
                 <strong>Temporary Password:</strong> <code>{encPwd}</code><br/>
                 <strong>Expires At:</strong> {encExpiry}</p>
              <p>Sign in at <a href="{encUrl}">{encUrl}</a>. You will be required to change this temporary password immediately upon your first login.</p>
            </body>
            </html>
            """;

        var textBody = $"""
            Welcome to VoyageHub, {fullName}

            Your corporate travel & expense account has been created.

            Login Email: {loginEmail}
            Temporary Password: {tempPassword}
            Expires At: {expiryText}

            Sign in at: {loginUrl}
            You will be required to change this temporary password immediately upon your first login.
            """;

        return (subject, htmlBody, textBody);
    }
}
