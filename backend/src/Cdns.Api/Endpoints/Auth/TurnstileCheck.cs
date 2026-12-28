using Cdns.Application.Security;

namespace Cdns.Api.Endpoints.Auth;

/// <summary>
/// Shared Cloudflare Turnstile check used by both <see cref="TurnstileEndpointFilter"/>
/// (minimal APIs) and <see cref="Cdns.Api.Filters.RequireTurnstileAttribute"/> (MVC actions),
/// so the header, limits and failure response cannot drift between the two.
/// </summary>
public static class TurnstileCheck
{
    public const string HeaderName = "X-Turnstile-Token";
    public const int MaxTokenLength = 2048;
    public const string FailureCode = "CaptchaFailed";
    public const string FailureMessage = "The system couldn't verify you as human. Please try again.";

    /// <summary>The 400 response body sent when the check fails.</summary>
    public static object FailureBody => new { code = FailureCode, message = FailureMessage };

    /// <summary>
    /// Returns true only when exactly one non-blank token of an acceptable length is
    /// present and Cloudflare accepts it. Network failures and timeouts count as a failure.
    /// </summary>
    public static async Task<bool> IsHumanAsync(HttpContext httpContext)
    {
        var values = httpContext.Request.Headers[HeaderName];
        if (values.Count != 1)
            return false;

        var token = values[0];
        if (string.IsNullOrWhiteSpace(token) || token.Length > MaxTokenLength)
            return false;

        // Resolved per request so the typed HttpClient is not held for the app's lifetime.
        var verifier = httpContext.RequestServices.GetRequiredService<ICloudflareTurnstileVerifier>();
        var remoteIp = httpContext.Connection.RemoteIpAddress?.ToString();
        var requestAborted = httpContext.RequestAborted;

        try
        {
            return await verifier.VerifyAsync(token, remoteIp, requestAborted);
        }
        catch (HttpRequestException)
        {
            return false;
        }
        catch (OperationCanceledException) when (!requestAborted.IsCancellationRequested)
        {
            return false;
        }
    }
}
