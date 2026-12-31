namespace Cdns.Infrastructure.Email;

/// <summary>StartTls enables SMTP transport encryption; None leaves it disabled.</summary>
public enum SmtpTlsMode
{
    None,
    StartTls
}

/// <summary>
/// Bound from the "Smtp" section; environment variables Smtp__* override the json files.
/// The mail sender uses configuration rather than querying SMTP settings from the database.
/// Gmail submission uses smtp.gmail.com:587 with StartTls and requires a Gmail App Password;
/// placeholder credentials are rejected during SMTP authentication.
/// </summary>
public sealed class SmtpOptions
{
    public const string SectionName = "Smtp";

    public bool Enabled { get; set; }
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 25;
    public SmtpTlsMode TlsMode { get; set; } = SmtpTlsMode.None;

    /// <summary>Optional. When empty, the login name defaults to <see cref="FromAddress"/>.</summary>
    public string? Username { get; set; }

    /// <summary>Use an App Password via user-secrets or ignored local settings; never commit it.</summary>
    public string? Password { get; set; }

    /// <summary>Header From and envelope sender.</summary>
    public string FromAddress { get; set; } = string.Empty;
    public string FromName { get; set; } = "CDNS";

    /// <summary>Prepended to every subject exactly as configured; no separator is added.</summary>
    public string SubjectPrefix { get; set; } = string.Empty;

    public int TimeoutSeconds { get; set; } = 15;
}
