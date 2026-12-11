namespace Cdns.Infrastructure.Email;

/// <summary>StartTls is the legacy EmailSsl=1 (SmtpClient.EnableSsl = true); None is EmailSsl=0.</summary>
public enum SmtpTlsMode
{
    None,
    StartTls
}

/// <summary>
/// Bound from the "Smtp" section; environment variables Smtp__* override the json files.
/// Smtp:Enabled replaces legacy's SmtpMailSetting "row 1001" gate; that table is not read.
/// </summary>
public sealed class SmtpOptions
{
    public const string SectionName = "Smtp";

    public bool Enabled { get; set; }
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 25;
    public SmtpTlsMode TlsMode { get; set; } = SmtpTlsMode.None;

    /// <summary>Optional. When empty the login name is <see cref="FromAddress"/>, as legacy did.</summary>
    public string? Username { get; set; }

    /// <summary>Environment variable (Smtp__Password) or user-secrets only; never a committed file.</summary>
    public string? Password { get; set; }

    /// <summary>Header From and envelope sender.</summary>
    public string FromAddress { get; set; } = string.Empty;
    public string FromName { get; set; } = "CDNS";

    /// <summary>Prepended to every subject exactly as configured; no separator is added.</summary>
    public string SubjectPrefix { get; set; } = string.Empty;

    public int TimeoutSeconds { get; set; } = 15;
}
