namespace Cdns.Application.Email;

public interface IMailService
{
    /// <summary>
    /// Sends the message. Returns false if it was not sent; a delivery failure never throws.
    /// </summary>
    Task<bool> SendEmailAsync(EmailMessage message, CancellationToken ct = default);
}
