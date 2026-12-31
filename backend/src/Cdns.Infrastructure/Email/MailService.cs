using System.Net;
using System.Net.Mail;
using System.Text;
using Cdns.Application.Email;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Cdns.Infrastructure.Email;

/// <summary>How the SMTP client for one send is set up.</summary>
public sealed record SmtpSendSettings(
    string Host,
    int Port,
    bool EnableSsl,
    NetworkCredential? Credentials,
    int TimeoutMilliseconds);

/// <summary>Wraps <see cref="SmtpClient"/> so unit tests never touch the network.</summary>
public interface ISmtpTransport
{
    Task SendAsync(SmtpSendSettings settings, MailMessage message, CancellationToken ct);
}

/// <summary>One new <see cref="SmtpClient"/> per send, disposed afterwards (as legacy did).</summary>
public sealed class SmtpClientTransport : ISmtpTransport
{
    public async Task SendAsync(SmtpSendSettings settings, MailMessage message, CancellationToken ct)
    {
        using var client = new SmtpClient(settings.Host, settings.Port)
        {
            DeliveryMethod = SmtpDeliveryMethod.Network,
            // Must be set before Credentials: setting it to false clears them.
            UseDefaultCredentials = false,
            EnableSsl = settings.EnableSsl,
            Timeout = settings.TimeoutMilliseconds
        };
        // SmtpClient only logs in when the server advertises AUTH; otherwise it sends without
        // logging in, which is how legacy behaved.
        if (settings.Credentials is not null)
            client.Credentials = settings.Credentials;

        await client.SendMailAsync(message, ct);
    }
}

/// <summary>
/// The legacy SendSmtpMail, on System.Net.Mail: build the message, open a client, send.
/// Without legacy's faults: it has a timeout, logs every failure, never reports a failed send
/// as sent, adds each recipient once, skips null lists, and reads no hard-coded host or login.
/// </summary>
public sealed class MailService(
    IOptions<SmtpOptions> options,
    ISmtpTransport transport,
    IHostEnvironment environment,
    ILogger<MailService> logger) : IMailService
{
    public async Task<bool> SendEmailAsync(EmailMessage message, CancellationToken ct = default)
    {
        var settings = options.Value;
        var recipient = EmailMask.MaskRecipients(message);

        // Development only: test addresses are not real, so the code is printed before the send,
        // whether SMTP is on, off or failing. An email that is not delivered then still counts as
        // sent, or signup would cancel the code just printed. Never true outside Development.
        var codePrinted = environment.IsDevelopment() && !string.IsNullOrEmpty(message.OneTimeCode);
        if (codePrinted)
            logger.LogInformation("Development only: the {EmailType} code for {Recipient} is {OneTimeCode}",
                message.Type, recipient, message.OneTimeCode);

        if (!settings.Enabled)
        {
            logger.LogWarning(
                "Email {EmailType} to {Recipient}: email not sent, SMTP disabled (Smtp:Enabled is false)",
                message.Type, recipient);
            return codePrinted;
        }

        try
        {
            using var mail = BuildMailMessage(message, settings);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(settings.TimeoutSeconds));

            await transport.SendAsync(BuildSendSettings(settings), mail, timeout.Token);

            logger.LogInformation("Email {EmailType} to {Recipient}: sent", message.Type, recipient);
            return true;
        }
        catch (Exception ex)
        {
            // Type, recipient (masked) and error only: never the body, code, link or password.
            var status = (ex as SmtpException ?? ex.InnerException as SmtpException)?.StatusCode;
            logger.LogWarning(
                "Email {EmailType} to {Recipient}: not sent, {ExceptionType}, SMTP status {SmtpStatus}",
                message.Type, recipient, ex.GetType().Name, status?.ToString() ?? "none");
            return codePrinted;
        }
    }

    internal static SmtpSendSettings BuildSendSettings(SmtpOptions settings)
    {
        // Log in only when a username or password is configured; the login name is the
        // username, or the From address when none is set (legacy always used the From address).
        NetworkCredential? credentials = null;
        if (!string.IsNullOrEmpty(settings.Username) || !string.IsNullOrEmpty(settings.Password))
            credentials = new NetworkCredential(
                string.IsNullOrEmpty(settings.Username) ? settings.FromAddress : settings.Username,
                settings.Password ?? string.Empty);

        return new SmtpSendSettings(
            settings.Host,
            settings.Port,
            EnableSsl: settings.TlsMode == SmtpTlsMode.StartTls,
            credentials,
            TimeoutMilliseconds: settings.TimeoutSeconds * 1000);
    }

    /// <summary>
    /// Builds the message in legacy order: From, To, Cc, Bcc, Subject, body. Throws on an
    /// invalid address or no recipient; <see cref="SendEmailAsync"/> turns that into false.
    /// </summary>
    internal static MailMessage BuildMailMessage(EmailMessage message, SmtpOptions settings)
    {
        if (!TryParseAddress(settings.FromAddress, out var fromAddress))
            throw new FormatException("Smtp:FromAddress is not a valid address.");

        var mail = new MailMessage
        {
            From = new MailAddress(fromAddress!.Address, StripLineBreaks(settings.FromName), Encoding.UTF8),
            SubjectEncoding = Encoding.UTF8,
            BodyEncoding = Encoding.UTF8
        };

        try
        {
            var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            AddEach(mail.To, message.To, added);
            AddEach(mail.CC, message.Cc, added);
            AddEach(mail.Bcc, message.Bcc, added);
            if (added.Count == 0)
                throw new InvalidOperationException("The message has no recipient.");

            mail.Subject = StripLineBreaks(settings.SubjectPrefix + message.Subject);

            mail.IsBodyHtml = true;
            if (string.IsNullOrEmpty(message.TextBody))
            {
                mail.Body = message.HtmlBody;
            }
            else
            {
                // multipart/alternative: plain text first, HTML last, so clients prefer the HTML.
                mail.AlternateViews.Add(AlternateView.CreateAlternateViewFromString(
                    message.TextBody, Encoding.UTF8, "text/plain"));
                mail.AlternateViews.Add(AlternateView.CreateAlternateViewFromString(
                    message.HtmlBody, Encoding.UTF8, "text/html"));
            }

            return mail;
        }
        catch
        {
            mail.Dispose();
            throw;
        }
    }

    /// <summary>
    /// A bare address ("name@example.com") that <see cref="MailAddress.TryCreate(string?, out MailAddress?)"/>
    /// accepts. Display-name forms, lists and anything with CR or LF are refused.
    /// </summary>
    public static bool TryParseAddress(string? input, out MailAddress? address)
    {
        address = null;
        if (string.IsNullOrWhiteSpace(input)) return false;

        var value = input.Trim();
        if (value.IndexOfAny(['\r', '\n', '<', '>', ',', ';', '"', ' ']) >= 0) return false;
        if (!MailAddress.TryCreate(value, out var parsed)) return false;
        if (!string.IsNullOrEmpty(parsed.DisplayName) || !string.Equals(parsed.Address, value, StringComparison.Ordinal))
            return false;

        address = parsed;
        return true;
    }

    /// <summary>Removes CR and LF so a value cannot start a new header line.</summary>
    public static string StripLineBreaks(string? value) =>
        (value ?? string.Empty).Replace("\r", string.Empty).Replace("\n", string.Empty);

    private static void AddEach(MailAddressCollection target, IReadOnlyList<string>? addresses, HashSet<string> added)
    {
        if (addresses is null) return;
        foreach (var raw in addresses)
        {
            if (!TryParseAddress(raw, out var address))
                throw new FormatException("A recipient address is not valid.");
            if (added.Add(address!.Address))
                target.Add(address);
        }
    }
}
