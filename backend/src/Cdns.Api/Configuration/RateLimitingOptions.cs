using Microsoft.Extensions.Options;

namespace Cdns.Api.Configuration;

/// <summary>
/// Rate limits, bound from the <c>RateLimiting</c> configuration section. Defaults are the
/// values agreed for the first release; every value can be overridden per environment.
/// Limits are fixed windows, keyed as described in <c>RateLimitKeys</c>.
/// </summary>
public sealed class RateLimitingOptions
{
    public const string SectionName = "RateLimiting";

    /// <summary>When false, no request is limited. Endpoint policies then always allow.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>All requests except <c>/health</c>. Signed-in users are keyed by account, others by IP.</summary>
    public RateLimitRule General { get; set; } = new() { PermitLimit = 100, WindowSeconds = 10 };

    /// <summary>POST /api/auth/login, per IP.</summary>
    public RateLimitRule Login { get; set; } = new() { PermitLimit = 30, WindowSeconds = 60 };

    /// <summary>login verify-otp and resend-otp, shared, per IP.</summary>
    public RateLimitRule LoginCode { get; set; } = new() { PermitLimit = 30, WindowSeconds = 60 };

    /// <summary>Signup verify-tin, register, verify-otp and set-password, shared, per IP.</summary>
    public RateLimitRule SignupSteps { get; set; } = new() { PermitLimit = 30, WindowSeconds = 60 };

    /// <summary>POST /api/auth/password-reset/forgot-password, per IP.</summary>
    public RateLimitRule ForgotPassword { get; set; } = new() { PermitLimit = 10, WindowSeconds = 900 };

    /// <summary>password-reset verify-otp and reset-password, shared, per IP.</summary>
    public RateLimitRule PasswordResetCode { get; set; } = new() { PermitLimit = 30, WindowSeconds = 60 };

    /// <summary>master-activation profile and password, shared, per IP.</summary>
    public RateLimitRule Activation { get; set; } = new() { PermitLimit = 20, WindowSeconds = 60 };
}

public sealed class RateLimitRule
{
    public int PermitLimit { get; set; }
    public int WindowSeconds { get; set; }
}

/// <summary>Rejects zero or negative limits so a bad config fails startup, not requests.</summary>
public sealed class RateLimitingOptionsValidator : IValidateOptions<RateLimitingOptions>
{
    public ValidateOptionsResult Validate(string? name, RateLimitingOptions options)
    {
        var errors = new List<string>();
        CheckRule(nameof(RateLimitingOptions.General), options.General, errors);
        CheckRule(nameof(RateLimitingOptions.Login), options.Login, errors);
        CheckRule(nameof(RateLimitingOptions.LoginCode), options.LoginCode, errors);
        CheckRule(nameof(RateLimitingOptions.SignupSteps), options.SignupSteps, errors);
        CheckRule(nameof(RateLimitingOptions.ForgotPassword), options.ForgotPassword, errors);
        CheckRule(nameof(RateLimitingOptions.PasswordResetCode), options.PasswordResetCode, errors);
        CheckRule(nameof(RateLimitingOptions.Activation), options.Activation, errors);

        return errors.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(errors);
    }

    private static void CheckRule(string section, RateLimitRule rule, List<string> errors)
    {
        if (rule.PermitLimit <= 0)
            errors.Add($"RateLimiting:{section}:PermitLimit must be greater than zero.");
        if (rule.WindowSeconds <= 0)
            errors.Add($"RateLimiting:{section}:WindowSeconds must be greater than zero.");
    }
}
