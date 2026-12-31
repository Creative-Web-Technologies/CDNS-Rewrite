using Microsoft.Extensions.Options;

namespace Cdns.Api.Configuration;

/// <summary>Bound from the <c>SecurityHeaders</c> configuration section.</summary>
public sealed class SecurityHeadersOptions
{
    public const string SectionName = "SecurityHeaders";

    /// <summary>HSTS max-age in days, used outside Development. No includeSubDomains or preload.</summary>
    public int HstsMaxAgeDays { get; set; } = 30;
}

public sealed class SecurityHeadersOptionsValidator : IValidateOptions<SecurityHeadersOptions>
{
    public ValidateOptionsResult Validate(string? name, SecurityHeadersOptions options)
    {
        return options.HstsMaxAgeDays > 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail("SecurityHeaders:HstsMaxAgeDays must be greater than zero.");
    }
}
