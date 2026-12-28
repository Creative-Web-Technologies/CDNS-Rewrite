namespace Cdns.Application.Email;

/// <summary>
/// One outgoing email, as in the legacy MailService. Null recipient lists are skipped.
/// The mail service adds the configured subject prefix, From address and display name.
/// </summary>
public sealed record EmailMessage
{
    /// <summary>Short name of the email kind, used in logs (e.g. "SignupOtp").</summary>
    public required string Type { get; init; }

    public IReadOnlyList<string>? To { get; init; }
    public IReadOnlyList<string>? Cc { get; init; }
    public IReadOnlyList<string>? Bcc { get; init; }

    public required string Subject { get; init; }
    public required string HtmlBody { get; init; }
    public string? TextBody { get; init; }

    /// <summary>
    /// Written to the log only when SMTP is disabled in Development (for example the OTP, so a
    /// developer can finish signup without a mail server). Never logged in any other case.
    /// </summary>
    public string? DevelopmentLogNote { get; init; }
}
