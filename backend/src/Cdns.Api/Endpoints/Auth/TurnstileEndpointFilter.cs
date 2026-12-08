using Cdns.Application.Security;

namespace Cdns.Api.Endpoints.Auth;

/// <summary>
/// Requires a valid Cloudflare Turnstile token in the X-Turnstile-Token header.
/// Runs before the endpoint handler, so a failed check never looks up the user,
/// counts towards lockout or calls eReg.
/// </summary>
public sealed class TurnstileEndpointFilter : IEndpointFilter
{
    public const string HeaderName = "X-Turnstile-Token";
    public const int MaxTokenLength = 2048;
    public const string FailureCode = "CaptchaFailed";
    public const string FailureMessage = "The system couldn't verify you as human. Please try again.";

    public async ValueTask<object?> InvokeAsync(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next)
    {
        var httpContext = context.HttpContext;
        var values = httpContext.Request.Headers[HeaderName];
        if (values.Count != 1)
            return Failure();

        var token = values[0];
        if (string.IsNullOrWhiteSpace(token) || token.Length > MaxTokenLength)
            return Failure();

        // Resolved per request so the typed HttpClient is not held for the app's lifetime.
        var verifier = httpContext.RequestServices.GetRequiredService<ICloudflareTurnstileVerifier>();
        var remoteIp = httpContext.Connection.RemoteIpAddress?.ToString();
        var requestAborted = httpContext.RequestAborted;

        bool verified;
        try
        {
            verified = await verifier.VerifyAsync(token, remoteIp, requestAborted);
        }
        catch (HttpRequestException)
        {
            verified = false;
        }
        catch (OperationCanceledException) when (!requestAborted.IsCancellationRequested)
        {
            verified = false;
        }

        return verified ? await next(context) : Failure();
    }

    private static IResult Failure() =>
        Results.Json(new { code = FailureCode, message = FailureMessage }, statusCode: StatusCodes.Status400BadRequest);
}
