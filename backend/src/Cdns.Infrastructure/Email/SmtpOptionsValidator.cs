using Microsoft.Extensions.Options;

namespace Cdns.Infrastructure.Email;

/// <summary>
/// Runs at startup (ValidateOnStart). With Enabled=false nothing is required, so a host that
/// never sends mail (the Worker) starts on the defaults.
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

        if (string.IsNullOrWhiteSpace(options.FromAddress))
            failures.Add("Smtp:FromAddress is required when Smtp:Enabled is true.");
        else if (!MailService.TryParseAddress(options.FromAddress, out _))
            failures.Add("Smtp:FromAddress must be a valid email address.");

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }
}
