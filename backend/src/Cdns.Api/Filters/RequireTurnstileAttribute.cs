using Cdns.Api.Endpoints.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Cdns.Api.Filters;

/// <summary>
/// MVC counterpart of <see cref="TurnstileEndpointFilter"/>: requires a valid Cloudflare
/// Turnstile token in the X-Turnstile-Token header. As a resource filter it runs before
/// model binding, validation and the action, so a failed check never reaches the
/// service, the database or eReg. Same header and same 400 CaptchaFailed body.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = false)]
public sealed class RequireTurnstileAttribute : Attribute, IAsyncResourceFilter
{
    public async Task OnResourceExecutionAsync(
        ResourceExecutingContext context,
        ResourceExecutionDelegate next)
    {
        if (!await TurnstileCheck.IsHumanAsync(context.HttpContext))
        {
            context.Result = new JsonResult(TurnstileCheck.FailureBody)
            {
                StatusCode = StatusCodes.Status400BadRequest
            };
            return;
        }

        await next();
    }
}
