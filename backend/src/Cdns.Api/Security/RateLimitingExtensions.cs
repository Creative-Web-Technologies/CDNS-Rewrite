using System.Globalization;
using System.Threading.RateLimiting;
using Cdns.Api.Configuration;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace Cdns.Api.Security;

/// <summary>Named per-IP policies, applied with <c>RequireRateLimiting</c> or <c>[EnableRateLimiting]</c>.</summary>
public static class RateLimitPolicies
{
    public const string Login = "auth-login";
    public const string LoginCode = "auth-login-code";
    public const string SignupSteps = "signup-steps";
    public const string ForgotPassword = "password-forgot";
    public const string PasswordResetCode = "password-reset-code";
    public const string Activation = "master-activation";
}

public static class RateLimitingExtensions
{
    private const string ExemptPath = "/health";
    private const string DisabledKey = "disabled";

    public static IServiceCollection AddCdnsRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<RateLimitingOptions>()
            .Bind(configuration.GetSection(RateLimitingOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<RateLimitingOptions>, RateLimitingOptionsValidator>();

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = WriteRejectionAsync;

            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
            {
                var limits = context.RequestServices.GetRequiredService<IOptions<RateLimitingOptions>>().Value;
                if (!limits.Enabled || IsExempt(context))
                    return RateLimitPartition.GetNoLimiter(DisabledKey);

                return FixedWindow(RateLimitKeys.GeneralKey(context), limits.General);
            });

            options.AddPolicy<string>(RateLimitPolicies.Login, context => PerIp(context, l => l.Login));
            options.AddPolicy<string>(RateLimitPolicies.LoginCode, context => PerIp(context, l => l.LoginCode));
            options.AddPolicy<string>(RateLimitPolicies.SignupSteps, context => PerIp(context, l => l.SignupSteps));
            options.AddPolicy<string>(RateLimitPolicies.ForgotPassword, context => PerIp(context, l => l.ForgotPassword));
            options.AddPolicy<string>(RateLimitPolicies.PasswordResetCode, context => PerIp(context, l => l.PasswordResetCode));
            options.AddPolicy<string>(RateLimitPolicies.Activation, context => PerIp(context, l => l.Activation));
        });

        return services;
    }

    private static bool IsExempt(HttpContext context) =>
        context.Request.Path.Equals(ExemptPath, StringComparison.OrdinalIgnoreCase);

    private static RateLimitPartition<string> PerIp(
        HttpContext context,
        Func<RateLimitingOptions, RateLimitRule> pick)
    {
        var limits = context.RequestServices.GetRequiredService<IOptions<RateLimitingOptions>>().Value;
        if (!limits.Enabled)
            return RateLimitPartition.GetNoLimiter(DisabledKey);

        return FixedWindow(RateLimitKeys.ClientIp(context), pick(limits));
    }

    private static RateLimitPartition<string> FixedWindow(string key, RateLimitRule rule) =>
        RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = rule.PermitLimit,
            Window = TimeSpan.FromSeconds(rule.WindowSeconds),
            QueueLimit = 0,
            AutoReplenishment = true
        });

    private static async ValueTask WriteRejectionAsync(OnRejectedContext context, CancellationToken token)
    {
        var response = context.HttpContext.Response;
        var seconds = 1;
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
            seconds = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds));

        response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
        await response.WriteAsJsonAsync(new
        {
            code = "RateLimited",
            message = $"Too many requests. Try again in {seconds} seconds.",
            retryAfterSeconds = seconds
        }, token);
    }
}
