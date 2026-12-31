namespace Cdns.Application.Email;

public interface IMailService
{
    /// <summary>
    /// Sends the message. Returns false if it was not sent; a delivery failure never throws.
    /// In Development a code email always returns true: its code was printed to the terminal.
    /// </summary>
    Task<bool> SendEmailAsync(EmailMessage message, CancellationToken ct = default);
}
