namespace Cdns.Api.Endpoints.Auth;

/// <summary>
/// Requires a valid Cloudflare Turnstile token in the X-Turnstile-Token header.
/// Runs before the endpoint handler, so a failed check never looks up the user,
/// writes to the database, sends an OTP or calls eReg.
/// </summary>
public sealed class TurnstileEndpointFilter : IEndpointFilter
{
    public const string HeaderName = TurnstileCheck.HeaderName;
    public const int MaxTokenLength = TurnstileCheck.MaxTokenLength;
    public const string FailureCode = TurnstileCheck.FailureCode;
    public const string FailureMessage = TurnstileCheck.FailureMessage;

    public async ValueTask<object?> InvokeAsync(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next)
    {
        return await TurnstileCheck.IsHumanAsync(context.HttpContext)
            ? await next(context)
            : Results.Json(TurnstileCheck.FailureBody, statusCode: StatusCodes.Status400BadRequest);
    }
}
