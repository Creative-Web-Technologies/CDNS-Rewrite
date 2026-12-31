using Cdns.Api.Configuration;
using Microsoft.AspNetCore.HttpsPolicy;
using Microsoft.Extensions.Options;

namespace Cdns.Api.Security;

/// <summary>
/// Adds the security headers to every response. HTML gets the page policy, which lets the React
/// app load what it uses. Everything else, the JSON API included, gets the strict policy.
/// See docs/security-headers.md.
/// </summary>
public sealed class SecurityHeadersMiddleware(RequestDelegate next)
{
    public const string ContentSecurityPolicy = "default-src 'none'; frame-ancestors 'none'";

    /// <summary>
    /// For HTML responses. Every source is one the frontend uses; docs/security-headers.md says where.
    /// Never add 'unsafe-inline' or 'unsafe-eval' to script-src.
    /// </summary>
    public const string PageContentSecurityPolicy =
        "default-src 'none'; " +
        "script-src 'self' https://challenges.cloudflare.com; " +
        "style-src 'self' 'unsafe-inline' https://cdnjs.cloudflare.com https://fonts.googleapis.com; " +
        "font-src 'self' https://cdnjs.cloudflare.com https://fonts.gstatic.com; " +
        "img-src 'self' data: blob:; " +
        "connect-src 'self'; " +
        "frame-src https://challenges.cloudflare.com; " +
        "base-uri 'none'; form-action 'none'; frame-ancestors 'none'";

    public const string PermissionsPolicy =
        "accelerometer=(), camera=(), geolocation=(), gyroscope=(), magnetometer=(), " +
        "microphone=(), payment=(), usb=()";

    public Task InvokeAsync(HttpContext context)
    {
        // OnStarting runs for every response, including the 429 and 400 responses written by later middleware.
        context.Response.OnStarting(static state =>
        {
            var response = (HttpResponse)state;
            var headers = response.Headers;
            var isHtml = response.ContentType?.StartsWith("text/html", StringComparison.OrdinalIgnoreCase) == true;
            headers["X-Content-Type-Options"] = "nosniff";
            headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
            headers["X-Frame-Options"] = "DENY";
            headers["Permissions-Policy"] = PermissionsPolicy;
            headers["Content-Security-Policy"] = isHtml ? PageContentSecurityPolicy : ContentSecurityPolicy;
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
