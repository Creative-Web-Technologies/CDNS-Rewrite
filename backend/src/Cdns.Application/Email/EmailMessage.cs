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
    /// The one-time code, set on code emails only. In Development the mail service prints it before
    /// sending, because test addresses are not real. Never logged outside Development.
    /// </summary>
    public string? OneTimeCode { get; init; }

    /// <summary>Optional diagnostic note logged only in Development when SMTP is disabled.</summary>
    public string? DevelopmentLogNote { get; init; }
}
