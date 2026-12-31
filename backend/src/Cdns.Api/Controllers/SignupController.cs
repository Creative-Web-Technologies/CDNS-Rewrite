using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Cdns.Application.Features.Signup;
using Cdns.Api.Filters;
using Cdns.Api.Security;

namespace Cdns.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class SignupController : ControllerBase
{
    private readonly ISignupService _signupService;

    public SignupController(ISignupService signupService)
    {
        _signupService = signupService;
    }

    [HttpPost("verify-tin")]
    [RequireTurnstile]
    [EnableRateLimiting(RateLimitPolicies.SignupSteps)]
    public async Task<IActionResult> VerifyTin([FromBody] VerifyTinRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Tin))
            return BadRequest(new { message = "TIN is required." });

        var result = await _signupService.VerifyTinAsync(request.Tin);

        if (result.StatusCode != 1)
            return BadRequest(result);

        return Ok(result);
    }

    // Protected by the signup pass from verify-tin (TIN-bound, 15 minutes, 5 calls) and send limits.
    [HttpPost("register")]
    [EnableRateLimiting(RateLimitPolicies.SignupSteps)]
    public async Task<IActionResult> Register([FromBody] RegisterRequest? request)
    {
        if (request is null) return BadRequest(new { code = "InvalidRequest" });

        var result = await _signupService.RegisterAsync(request);

        if (!result.Success)
        {
            if (result.Code is "AccountExists" or "EmailBelongsToMaster")
                return Conflict(result);
            if (result.Code == "TooManyRequests")
            {
                if (result.RetryAfterSeconds is { } wait)
                    Response.Headers.RetryAfter = wait.ToString(System.Globalization.CultureInfo.InvariantCulture);
                return StatusCode(StatusCodes.Status429TooManyRequests, result);
            }
            if (result.Code == "EmailSendFailed")
                return StatusCode(StatusCodes.Status503ServiceUnavailable, result);
            // "SignupPassInvalid" (missing, expired, used up or wrong TIN) falls through to 400.
            return BadRequest(result);
        }

        return Ok(result);
    }

    [HttpPost("verify-otp")]
    [EnableRateLimiting(RateLimitPolicies.SignupSteps)]
    public async Task<IActionResult> VerifyOtp([FromBody] VerifyOtpRequest request)
    {
        var result = await _signupService.VerifyOtpAsync(request);
        return result switch
        {
            SignupVerifyOtpResult.Success =>
                Ok(new { message = "OTP verified successfully.", success = true }),
            SignupVerifyOtpResult.InvalidToken =>
                BadRequest(new { code = "InvalidOtp", success = false, message = "Invalid or expired OTP." }),
            _ => StatusCode(500)
        };
    }

    // Protected by the single-use "OTP verified" grant (15 minutes from verification).
    [HttpPost("set-password")]
    [EnableRateLimiting(RateLimitPolicies.SignupSteps)]
    public async Task<IActionResult> SetPassword([FromBody] SetPasswordRequest request)
    {
        var result = await _signupService.SetPasswordAsync(request);
        return result switch
        {
            SignupSetPasswordResult.Success s =>
                Ok(new { message = "Password set successfully. You are now logged in.", success = true, portal = s.Portal }),
            SignupSetPasswordResult.WeakPassword =>
                BadRequest(new { code = "WeakPassword" }),
            SignupSetPasswordResult.InvalidToken =>
                BadRequest(new { code = "OtpExpired", success = false, message = "Invalid session or OTP not verified." }),
            _ => StatusCode(500)
        };
    }
}
