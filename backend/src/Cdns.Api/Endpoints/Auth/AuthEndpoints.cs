using System.Security.Claims;
using Cdns.Application.Auth;
using Cdns.Api.Security;
using Cdns.Application.Interfaces;
using Cdns.Domain.Enums;
using Microsoft.AspNetCore.Http;
using Cdns.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Cdns.Api.Endpoints.Auth;

public static class AuthEndpoints
{
    private const string LogoutOperation = "AuthEndpoints.Logout";

    /// <summary>Deletes the caller's session row (if any), logs the logout, and clears the cookie.</summary>
    public static async Task<IResult> LogoutAsync(
        HttpContext ctx, CdnsDbContext db, IMemberActivityLogger activity, CancellationToken ct)
    {
        if (ctx.Request.Cookies.TryGetValue("session_id", out var rawSessionId) &&
            Guid.TryParse(rawSessionId, out var sessionId))
        {
            var session = await db.MemberLoginSessions
                .FirstOrDefaultAsync(s => s.SessionId == sessionId, ct);

            if (session is not null)
            {
                var memberId = session.MemberId;
                db.MemberLoginSessions.Remove(session);
                await db.SaveChangesAsync(ct);
                await activity.LogAsync(memberId, MemberActivityEvent.Logout, LogoutOperation);
            }
        }

        ctx.Response.Cookies.Delete("session_id");
        return Results.Ok();
    }

    /// <summary>
    /// Signs in, or starts a Master's activation. 503 EregUnavailable means eReg gave no answer: the
    /// password was not judged and no attempt was used, so the page asks the user to try again later.
    /// </summary>
    public static async Task<IResult> LoginAsync(LoginRequest req, ILoginService loginService, CancellationToken ct)
    {
        LoginResult result;
        try
        {
            result = await loginService.LoginAsync(req.UserName, req.Password, ct);
        }
        catch (EregUnavailableException)
        {
            return Results.Json(new { code = "EregUnavailable" }, statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        return result switch
        {
            LoginResult.Success s =>
                Results.Ok(new { type = "success", portal = s.Portal }),
            LoginResult.MasterActivationRequired m =>
                Results.Ok(new { type = "masterActivationRequired", activationToken = m.ActivationToken }),
            LoginResult.AccountLocked =>
                Results.Json(new { code = "AccountLocked" }, statusCode: 401),
            LoginResult.InvalidCredentials =>
                Results.Json(new { code = "InvalidCredentials" }, statusCode: 401),
            // No session or cookie yet. The ticket is only ever sent in a body, never in an address.
            LoginResult.OtpRequired o =>
                Results.Ok(new
                {
                    type = "otpRequired",
                    ticket = o.Ticket,
                    maskedEmail = o.MaskedEmail,
                    sentRecently = o.SentRecently,
                    resendAfterSeconds = o.ResendAfterSeconds
                }),
            LoginResult.OtpNotSent => EmailSendFailed(),
            LoginResult.OtpWait w => TooManyCodes(w.RetryAfterSeconds),
            _ => Results.StatusCode(500)
        };
    }

    /// <summary>Second sign-in step: the emailed code. The session cookie is set only on success.</summary>
    public static async Task<IResult> VerifyLoginOtpAsync(
        VerifyLoginOtpHttpRequest req, ILoginOtpService svc, CancellationToken ct) =>
        await svc.VerifyAsync(req.Ticket, req.Otp, ct) switch
        {
            LoginOtpResult.Success s => Results.Ok(new { type = "success", portal = s.Portal }),
            LoginOtpResult.InvalidCode => Results.BadRequest(new { code = "InvalidOtp" }),
            LoginOtpResult.CodeExpired => Results.BadRequest(new { code = "OtpExpired" }),
            LoginOtpResult.InvalidTicket => Results.BadRequest(new { code = "InvalidLoginTicket" }),
            LoginOtpResult.AccountLocked => Results.Json(new { code = "AccountLocked" }, statusCode: 401),
            _ => Results.StatusCode(500)
        };

    public static async Task<IResult> ResendLoginOtpAsync(
        ResendLoginOtpHttpRequest req, ILoginOtpService svc, CancellationToken ct) =>
        await svc.ResendAsync(req.Ticket, ct) switch
        {
            ResendLoginOtpResult.Sent s => Results.Ok(new { resendAfterSeconds = s.ResendAfterSeconds }),
            ResendLoginOtpResult.TooSoon t => TooManyCodes(t.RetryAfterSeconds),
            ResendLoginOtpResult.EmailNotSent => EmailSendFailed(),
            ResendLoginOtpResult.InvalidTicket => Results.BadRequest(new { code = "InvalidLoginTicket" }),
            ResendLoginOtpResult.AccountLocked => Results.Json(new { code = "AccountLocked" }, statusCode: 401),
            _ => Results.StatusCode(500)
        };

    // Same codes as signup.
    private static IResult EmailSendFailed() =>
        Results.Json(new { code = "EmailSendFailed" }, statusCode: StatusCodes.Status503ServiceUnavailable);

    private static IResult TooManyCodes(int retryAfterSeconds) =>
        Results.Json(new { code = "TooManyRequests", retryAfterSeconds }, statusCode: StatusCodes.Status429TooManyRequests);

    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/api/auth");

        auth.MapPost("/login", LoginAsync)
        .AddEndpointFilter<TurnstileEndpointFilter>()
        .RequireRateLimiting(RateLimitPolicies.Login);

        // Bot check happens once, at login. These steps need its 20-minute ticket, and wrong codes
        // use the same attempts as wrong passwords.
        auth.MapPost("/login/verify-otp", VerifyLoginOtpAsync).RequireRateLimiting(RateLimitPolicies.LoginCode);
        auth.MapPost("/login/resend-otp", ResendLoginOtpAsync).RequireRateLimiting(RateLimitPolicies.LoginCode);

        // Returns the current user's profile; 401 if no valid session
        auth.MapGet("/me", async (ClaimsPrincipal principal, CdnsDbContext db, IProfileImageStorage photos, CancellationToken ct) =>
        {
            var memberIdStr = principal.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!long.TryParse(memberIdStr, out var memberId))
                return Results.Unauthorized();

            var memberUser = await db.MemberUsers
                .Include(u => u.Member)
                .FirstOrDefaultAsync(u => u.MemberId == memberId, ct);

            if (memberUser is null)
                return Results.Unauthorized();

            var portal = memberUser.MemberType == MemberType.CompanyMasterMember ? "Company" : "Member";

            return Results.Ok(new
            {
                userName = memberUser.UserName,
                firstName = memberUser.Member.FirstName,
                lastName = memberUser.Member.LastName,
                memberType = memberUser.MemberType.ToString(),
                portal,
                // Lets the header avatar skip requesting the photo endpoint (and the
                // resulting 404) when the member has no managed image on file.
                hasProfileImage = photos.IsManaged(memberId, memberUser.Member.ProfileImage)
            });
        }).RequireAuthorization();

        // Invalidates the session row and clears the cookie
        auth.MapPost("/logout", (HttpContext ctx, CdnsDbContext db, IMemberActivityLogger activity, CancellationToken ct) =>
            LogoutAsync(ctx, db, activity, ct));

        // Bot check happens once, at login. These steps are protected by the single-use,
        // 15-minute activation ticket that login issues.
        var activation = auth.MapGroup("/master-activation");

        activation.MapPost("/profile", async (
            CompleteProfileHttpRequest req,
            IMasterActivationService svc,
            CancellationToken ct) =>
        {
            var result = await svc.CompleteProfileAsync(
                req.ActivationToken,
                new CompleteProfileRequest(req.FirstName, req.LastName, req.Mobile, req.Nic, req.Designation),
                ct);
            return result switch
            {
                CompleteProfileResult.Success => Results.Ok(),
                CompleteProfileResult.ValidationError e => Results.BadRequest(new { code = e.Code, field = e.Field }),
                CompleteProfileResult.InvalidToken => Results.NotFound(new { code = "InvalidActivationToken" }),
                _ => Results.StatusCode(500)
            };
        }).RequireRateLimiting(RateLimitPolicies.Activation);

        activation.MapPost("/password", async (
            SetActivationPasswordHttpRequest req,
            IMasterActivationService svc,
            CancellationToken ct) =>
        {
            var result = await svc.SetPasswordAsync(req.ActivationToken, req.Password, ct);
            return result switch
            {
                SetActivationPasswordResult.Success s =>
                    Results.Ok(new { type = "success", portal = s.Portal }),
                SetActivationPasswordResult.InvalidToken =>
                    Results.NotFound(new { code = "InvalidActivationToken" }),
                SetActivationPasswordResult.WeakPassword =>
                    Results.BadRequest(new { code = "WeakPassword" }),
                _ => Results.StatusCode(500)
            };
        }).RequireRateLimiting(RateLimitPolicies.Activation);

        // Bot check happens once, at forgot-password. verify-otp and reset-password are protected
        // by the code's limits: 10 minutes, 5 wrong attempts shared between them, single use.
        var reset = auth.MapGroup("/password-reset");

        // Always 200 — caller must not be able to enumerate valid usernames
        reset.MapPost("/forgot-password", async (
            ForgotPasswordHttpRequest req,
            IPasswordResetService svc,
            CancellationToken ct) =>
        {
            await svc.SendOtpAsync(req.UserName, ct);
            return Results.Ok(new { sent = true });
        })
        .AddEndpointFilter<TurnstileEndpointFilter>()
        .RequireRateLimiting(RateLimitPolicies.ForgotPassword);

        reset.MapPost("/verify-otp", async (
            VerifyOtpHttpRequest req,
            IPasswordResetService svc,
            CancellationToken ct) =>
        {
            var result = await svc.VerifyOtpAsync(req.UserName, req.Otp, ct);
            return result switch
            {
                VerifyOtpResult.Valid => Results.Ok(),
                VerifyOtpResult.Invalid => Results.BadRequest(new { code = "InvalidOtp" }),
                _ => Results.StatusCode(500)
            };
        }).RequireRateLimiting(RateLimitPolicies.PasswordResetCode);

        reset.MapPost("/reset-password", async (
            ResetPasswordHttpRequest req,
            IPasswordResetService svc,
            CancellationToken ct) =>
        {
            var result = await svc.ResetPasswordAsync(req.UserName, req.Otp, req.NewPassword, ct);
            return result switch
            {
                ResetPasswordResult.Success => Results.Ok(),
                ResetPasswordResult.WeakPassword => Results.BadRequest(new { code = "WeakPassword" }),
                // Collapse InvalidOtp and UserNotFound — same code to avoid enumeration
                _ => Results.BadRequest(new { code = "InvalidOtp" })
            };
        }).RequireRateLimiting(RateLimitPolicies.PasswordResetCode);

        return app;
    }
}
