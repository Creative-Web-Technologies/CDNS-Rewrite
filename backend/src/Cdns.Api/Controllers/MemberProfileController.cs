using Cdns.Application.Feature.Cusdec;
using Cdns.Application.Feature.Profile;
using Cdns.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Cdns.Api.Controllers;

// Portal-neutral account settings, scoped to the current user by the service.
// Served under both portal prefixes so each portal's pages call /api/{portal}/…
// (the Company header avatar already requests /api/company/profile/photo).
[ApiController]
[Route("api/member/profile")]
[Route("api/company/profile")]
[Authorize(Policy = "MemberOrMaster")]
public sealed class MemberProfileController : ControllerBase
{
    private const long MaxUploadBytes = 2_621_440; // ~2.5 MB request cap (logical max is 2 MB)

    private readonly IProfileService _profile;

    public MemberProfileController(IProfileService profile) => _profile = profile;

    // GET /api/member/profile
    [HttpGet]
    public async Task<IActionResult> GetProfile(CancellationToken ct)
        => Ok(await _profile.GetProfileAsync(ct));

    // PUT /api/member/profile/details  (own name, mobile and designation; the account is the session's)
    [HttpPut("details")]
    public async Task<IActionResult> UpdateDetails([FromBody] UpdateDetailsRequest body, CancellationToken ct)
        => await _profile.UpdateDetailsAsync(body, ct) switch
        {
            UpdateDetailsResult.Success s => Ok(s),
            UpdateDetailsResult.ValidationError e => BadRequest(new { code = e.Code, field = e.Field }),
            _ => StatusCode(500),
        };

    // POST /api/member/profile/change-password
    [HttpPost("change-password")]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordBody body, CancellationToken ct)
    {
        if (body is null || string.IsNullOrEmpty(body.CurrentPassword) || string.IsNullOrEmpty(body.NewPassword))
            return BadRequest(new { code = "WeakPassword" });

        var result = await _profile.ChangePasswordAsync(body.CurrentPassword, body.NewPassword, ct);
        return result switch
        {
            ChangePasswordResult.Success => Ok(),
            ChangePasswordResult.IncorrectCurrentPassword => BadRequest(new { code = "IncorrectCurrentPassword" }),
            ChangePasswordResult.SameAsCurrent => BadRequest(new { code = "SameAsCurrent" }),
            ChangePasswordResult.WeakPassword => BadRequest(new { code = "WeakPassword" }),
            ChangePasswordResult.AccountLocked => StatusCode(StatusCodes.Status423Locked, new { code = "AccountLocked" }),
            _ => StatusCode(500),
        };
    }

    // POST /api/member/profile/login-otp/send-code  (first step of turning it on)
    [HttpPost("login-otp/send-code")]
    public async Task<IActionResult> SendLoginOtpSetupCode([FromBody] CurrentPasswordBody body, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(body?.CurrentPassword))
            return BadRequest(new { code = "IncorrectCurrentPassword" });

        return await _profile.SendLoginOtpSetupCodeAsync(body.CurrentPassword, ct) switch
        {
            SendLoginOtpSetupCodeResult.Sent s =>
                Ok(new { sentRecently = s.SentRecently, resendAfterSeconds = s.ResendAfterSeconds }),
            SendLoginOtpSetupCodeResult.AlreadyOn => Conflict(new { code = "LoginOtpAlreadyOn" }),
            SendLoginOtpSetupCodeResult.IncorrectCurrentPassword => BadRequest(new { code = "IncorrectCurrentPassword" }),
            SendLoginOtpSetupCodeResult.AccountLocked => StatusCode(StatusCodes.Status423Locked, new { code = "AccountLocked" }),
            SendLoginOtpSetupCodeResult.TooSoon t =>
                StatusCode(StatusCodes.Status429TooManyRequests, new { code = "TooManyRequests", retryAfterSeconds = t.RetryAfterSeconds }),
            SendLoginOtpSetupCodeResult.EmailNotSent =>
                StatusCode(StatusCodes.Status503ServiceUnavailable, new { code = "EmailSendFailed" }),
            _ => StatusCode(500),
        };
    }

    // POST /api/member/profile/login-otp/enable  (second step: the emailed code)
    [HttpPost("login-otp/enable")]
    public async Task<IActionResult> EnableLoginOtp([FromBody] LoginOtpCodeBody body, CancellationToken ct)
        => await _profile.EnableLoginOtpAsync(body?.Otp, ct) switch
        {
            EnableLoginOtpResult.Success => Ok(),
            EnableLoginOtpResult.InvalidCode => BadRequest(new { code = "InvalidOtp" }),
            EnableLoginOtpResult.CodeExpired => BadRequest(new { code = "OtpExpired" }),
            _ => StatusCode(500),
        };

    // POST /api/member/profile/login-otp/disable
    [HttpPost("login-otp/disable")]
    public async Task<IActionResult> DisableLoginOtp([FromBody] CurrentPasswordBody body, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(body?.CurrentPassword))
            return BadRequest(new { code = "IncorrectCurrentPassword" });

        return await _profile.DisableLoginOtpAsync(body.CurrentPassword, ct) switch
        {
            DisableLoginOtpResult.Success => Ok(),
            DisableLoginOtpResult.IncorrectCurrentPassword => BadRequest(new { code = "IncorrectCurrentPassword" }),
            DisableLoginOtpResult.AccountLocked => StatusCode(StatusCodes.Status423Locked, new { code = "AccountLocked" }),
            _ => StatusCode(500),
        };
    }

    // PUT /api/member/profile/auto-complete  (automatic CusDec completion, on or off)
    [HttpPut("auto-complete")]
    public async Task<IActionResult> SetAutoComplete(
        [FromBody] AutoCompleteBody body, [FromServices] ICusDecAutoCompleteService autoComplete,
        [FromServices] ICurrentUser user, CancellationToken ct)
    {
        if (body?.Enabled is not { } enabled)
            return BadRequest(new { code = "InvalidRequest" });

        await autoComplete.SetEnabledAsync(user.MemberId, enabled, ct);
        return Ok(new { autoCompleteEnabled = enabled });
    }

    // PUT /api/member/profile/notification-email
    [HttpPut("notification-email")]
    public async Task<IActionResult> ChangeNotificationEmail([FromBody] NotificationEmailBody body, CancellationToken ct)
    {
        var result = await _profile.ChangeNotificationEmailAsync(body?.Email, ct);
        return result switch
        {
            ChangeNotificationEmailResult.Success s =>
                Ok(new { notificationEmail = s.NotificationEmail, effectiveNotificationEmail = s.EffectiveNotificationEmail }),
            ChangeNotificationEmailResult.InvalidEmail => BadRequest(new { code = "InvalidEmail", field = "email" }),
            _ => StatusCode(500),
        };
    }

    // POST /api/member/profile/photo  (multipart/form-data, field: file)
    [HttpPost("photo")]
    [RequestSizeLimit(MaxUploadBytes)]
    public async Task<IActionResult> UploadPhoto(IFormFile? file, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
            return BadRequest(new { code = "InvalidImage" });
        if (file.Length > MaxUploadBytes)
            return BadRequest(new { code = "ImageTooLarge" });

        using var ms = new MemoryStream();
        await file.CopyToAsync(ms, ct);

        var result = await _profile.UploadPhotoAsync(ms.ToArray(), ct);
        return result switch
        {
            UploadPhotoResult.Success => Ok(new { hasProfileImage = true }),
            UploadPhotoResult.ImageTooLarge => BadRequest(new { code = "ImageTooLarge" }),
            UploadPhotoResult.InvalidImage => BadRequest(new { code = "InvalidImage" }),
            _ => StatusCode(500),
        };
    }

    // GET /api/member/profile/photo  (authenticated; serves only the caller's own image)
    [HttpGet("photo")]
    public async Task<IActionResult> GetPhoto(CancellationToken ct)
    {
        var photo = await _profile.GetPhotoAsync(ct);
        if (photo is null) return NotFound();

        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers.CacheControl = "private, no-cache";
        return File(photo.Content, photo.ContentType);
    }

    // DELETE /api/member/profile/photo
    [HttpDelete("photo")]
    public async Task<IActionResult> DeletePhoto(CancellationToken ct)
    {
        await _profile.DeletePhotoAsync(ct);
        return Ok();
    }
}

public sealed record ChangePasswordBody(string CurrentPassword, string NewPassword);
public sealed record NotificationEmailBody(string? Email);
public sealed record AutoCompleteBody(bool? Enabled);
public sealed record CurrentPasswordBody(string? CurrentPassword);
public sealed record LoginOtpCodeBody(string? Otp);
