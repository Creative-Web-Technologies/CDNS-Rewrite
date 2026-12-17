using Cdns.Api.Configuration;
using Microsoft.AspNetCore.HttpsPolicy;
using Microsoft.Extensions.Options;

namespace Cdns.Api.Security;

/// <summary>
/// Adds the security headers to every API response. These cover the JSON API only. The SPA's
/// HTML is served by a host outside this app, which must set its own headers (see docs/security-headers.md).
/// </summary>
public sealed class SecurityHeadersMiddleware(RequestDelegate next)
{
    public const string ContentSecurityPolicy = "default-src 'none'; frame-ancestors 'none'";
    public const string PermissionsPolicy =
        "accelerometer=(), camera=(), geolocation=(), gyroscope=(), magnetometer=(), " +
        "microphone=(), payment=(), usb=()";

    public Task InvokeAsync(HttpContext context)
    {
        // OnStarting runs for every response, including the 429 and 400 responses written by later middleware.
        context.Response.OnStarting(static state =>
        {
            var headers = ((HttpResponse)state).Headers;
            headers["X-Content-Type-Options"] = "nosniff";
            headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
            headers["X-Frame-Options"] = "DENY";
            headers["Permissions-Policy"] = PermissionsPolicy;
            headers["Content-Security-Policy"] = ContentSecurityPolicy;
            return Task.CompletedTask;
        }, context.Response);

        return next(context);
    }
}

public static class SecurityHeadersExtensions
{
    public static IServiceCollection AddCdnsSecurityHeaders(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<SecurityHeadersOptions>()
            .Bind(configuration.GetSection(SecurityHeadersOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<SecurityHeadersOptions>, SecurityHeadersOptionsValidator>();

        var hstsDays = configuration.GetValue(
            $"{SecurityHeadersOptions.SectionName}:HstsMaxAgeDays", new SecurityHeadersOptions().HstsMaxAgeDays);
        services.AddHsts(options =>
        {
            options.MaxAge = TimeSpan.FromDays(hstsDays);
            options.IncludeSubDomains = false;
            options.Preload = false;
        });

        return services;
    }

    public static IApplicationBuilder UseCdnsSecurityHeaders(this IApplicationBuilder app) =>
        app.UseMiddleware<SecurityHeadersMiddleware>();

    /// <summary>HSTS outside Development. The built-in middleware only sends it over HTTPS and skips localhost.</summary>
    public static IApplicationBuilder UseCdnsHsts(this IApplicationBuilder app, IHostEnvironment environment)
    {
        if (!environment.IsDevelopment())
            app.UseHsts();
        return app;
    }
}
