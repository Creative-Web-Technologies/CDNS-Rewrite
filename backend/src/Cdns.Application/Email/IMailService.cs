namespace Cdns.Application.Email;

public interface IMailService
{
    /// <summary>
    /// Sends the message and reports whether it was delivered, skipped because SMTP is disabled,
    /// or failed. A delivery failure never throws.
    /// </summary>
    Task<MailSendResult> SendEmailAsync(EmailMessage message, CancellationToken ct = default);
}
