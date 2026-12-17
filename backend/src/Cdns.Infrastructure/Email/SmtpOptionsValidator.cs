using Microsoft.Extensions.Options;

namespace Cdns.Infrastructure.Email;

/// <summary>
/// Options are validated by the mail sender when a message is requested, allowing endpoints
/// to return a structured delivery failure rather than failing host startup.
/// </summary>
public sealed class SmtpOptionsValidator : IValidateOptions<SmtpOptions>
{
    public ValidateOptionsResult Validate(string? name, SmtpOptions options)
    {
        if (!options.Enabled)
            return ValidateOptionsResult.Success;

        var failures = new List<string>();

        if (string.IsNullOrWhiteSpace(options.Host))
            failures.Add("Smtp:Host is required when Smtp:Enabled is true.");

        if (options.Port is < 1 or > 65535)
            failures.Add("Smtp:Port must be between 1 and 65535.");

        if (options.TimeoutSeconds < 1 || options.TimeoutSeconds > int.MaxValue / 1000)
            failures.Add("Smtp:TimeoutSeconds must fit a positive millisecond timeout.");

        if (!Enum.IsDefined(typeof(SmtpTlsMode), options.TlsMode))
            failures.Add("Smtp:TlsMode must be None or StartTls.");

        if (string.IsNullOrWhiteSpace(options.FromAddress))
            failures.Add("Smtp:FromAddress is required when Smtp:Enabled is true.");
        else if (!MailService.TryParseAddress(options.FromAddress, out _))
            failures.Add("Smtp:FromAddress must be a valid email address.");

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }
}
