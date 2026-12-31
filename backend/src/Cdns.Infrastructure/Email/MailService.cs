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

/// <summary>Creates and disposes one <see cref="SmtpClient"/> per send.</summary>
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
        // logging in, which allows unauthenticated SMTP relays when configured that way.
        if (settings.Credentials is not null)
            client.Credentials = settings.Credentials;

        await client.SendMailAsync(message, ct);
    }
}

/// <summary>
/// Sends email with System.Net.Mail, applies a timeout, logs failures without message content,
/// deduplicates recipients, and uses the configured host and sender identity.
/// </summary>
public sealed class MailService(
    IOptions<SmtpOptions> options,
    ISmtpTransport transport,
    IHostEnvironment environment,
    ILogger<MailService> logger,
    SmtpOptionsValidator validator) : IMailService
{
    public async Task<MailSendResult> SendEmailAsync(EmailMessage message, CancellationToken ct = default)
    {
        var recipient = EmailMask.MaskRecipients(message);
        SmtpOptions? settings = null;

        // Development only: test addresses are not real, so the code is printed before the send,
        // whether SMTP is on, off or failing. An email that is not delivered is then reported as
        // skipped, not failed, so signup does not cancel the code just printed.
        // Never true outside Development.
        var codePrinted = environment.IsDevelopment() && !string.IsNullOrEmpty(message.OneTimeCode);
        if (codePrinted)
            logger.LogInformation("Development only: the {EmailType} code for {Recipient} is {OneTimeCode}",
                message.Type, recipient, message.OneTimeCode);

        try
        {
            settings = options.Value;
            var validation = validator.Validate(Options.DefaultName, settings);
            if (validation.Failed)
            {
                var reason = string.Join("; ", validation.Failures);
                LogOutcome(settings, message.Type, recipient, "Failed:ConfigurationValidation", LogLevel.Warning, reason);
                return codePrinted ? MailSendResult.Skipped() : MailSendResult.Failure("ConfigurationInvalid");
            }

            if (!settings.Enabled)
            {
                if (environment.IsDevelopment())
                {
                    LogOutcome(
                        settings,
                        message.Type,
                        recipient,
                        "Skipped:Disabled",
                        LogLevel.Information,
                        developmentNote: codePrinted ? null : message.DevelopmentLogNote);
                    return MailSendResult.Skipped();
                }

                LogOutcome(settings, message.Type, recipient, "Failed:Disabled", LogLevel.Warning, "Smtp:Enabled is false");
                return MailSendResult.Failure("Disabled");
            }

            using var mail = BuildMailMessage(message, settings);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(settings.TimeoutSeconds));

            await transport.SendAsync(BuildSendSettings(settings), mail, timeout.Token);

            LogOutcome(settings, message.Type, recipient, "Sent", LogLevel.Information);
            return MailSendResult.Delivered();
        }
        catch (Exception ex)
        {
            var status = (ex as SmtpException ?? ex.InnerException as SmtpException)?.StatusCode;
            var reason = status is null
                ? ex.GetType().Name
                : $"{ex.GetType().Name}:{status}";
            LogOutcome(settings, message.Type, recipient, $"Failed:{reason}", LogLevel.Warning, reason);
            return codePrinted ? MailSendResult.Skipped() : MailSendResult.Failure(reason);
        }
    }

    private void LogOutcome(
        SmtpOptions? settings,
        string emailType,
        string recipient,
        string outcome,
        LogLevel level,
        string? reason = null,
        string? developmentNote = null)
    {
        logger.Log(
            level,
            "SMTP attempt: EmailType={EmailType}, Enabled={Enabled}, Host={Host}, Port={Port}, TlsMode={TlsMode}, From={From}, To={To}, Outcome={Outcome}, Reason={Reason}, DevelopmentNote={DevelopmentNote}",
            emailType,
            settings?.Enabled,
            settings?.Host ?? "<unavailable>",
            settings?.Port,
            settings?.TlsMode.ToString() ?? "<unavailable>",
            settings is null ? "<unavailable>" : StripLineBreaks(settings.FromAddress),
            recipient,
            outcome,
            reason ?? "none",
            environment.IsDevelopment() ? developmentNote ?? string.Empty : string.Empty);
    }

    internal static SmtpSendSettings BuildSendSettings(SmtpOptions settings)
    {
        // Log in only when a username or password is configured; the login name is the
        // username, or the From address when none is set.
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
    /// Builds the message in this order: From, To, Cc, Bcc, Subject, body. Throws on an
    /// invalid address or no recipient; <see cref="SendEmailAsync"/> turns that into a failure result.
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
