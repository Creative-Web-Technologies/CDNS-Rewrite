using System.Globalization;
using Cdns.Application.Auth;
using Cdns.Application.Email;
using Cdns.Application.Interfaces;
using Cdns.Application.Security;
using Cdns.Domain.Entities.MemberLoginTables;
using Cdns.Domain.Enums;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace Cdns.Infrastructure.Services.Auth;

/// <summary>
/// The code is kept per member, not per ticket: signing in again inside the 60-second wait gives a
/// new ticket for the same code and the same remaining tries.
/// </summary>
public sealed class LoginOtpService(
    CdnsDbContext db,
    OtpChallengeStore otp,
    EmailedCodeSender sender,
    AuthTicketStore tickets,
    ILoginLockoutStore lockout,
    IAuthResultIssuer issuer,
    IMemberActivityLogger activity,
    TimeProvider clock) : ILoginOtpService
{
    private const string VerifyOperation = "LoginOtpService.VerifyAsync";

    /// <summary>How long the code step stays open, counted from the password check. A resend does not extend it.</summary>
    public static readonly TimeSpan TicketLifetime = TimeSpan.FromMinutes(20);

    public async Task<LoginResult> StartAsync(
        long memberId, string? accountEmail, string userName, CancellationToken ct = default)
    {
        var toEmail = PasswordResetService.ResolveRecipient(accountEmail, userName);
        var send = await SendAsync(memberId, toEmail, acceptLiveCode: true, ct);

        if (send.Status == CodeSendStatus.TooSoon)
            return new LoginResult.OtpWait(send.WaitSeconds);
        if (send.Status == CodeSendStatus.NotDelivered)
            return new LoginResult.OtpNotSent();

        var ticket = tickets.Issue(
            AuthTicketStore.LoginOtp, memberId.ToString(CultureInfo.InvariantCulture), TicketLifetime);
        return new LoginResult.OtpRequired(
            ticket, EmailMask.Mask(toEmail), SentRecently: send.Status == CodeSendStatus.StillLive, send.WaitSeconds);
    }

    public async Task<LoginOtpResult> VerifyAsync(string? ticket, string? code, CancellationToken ct = default)
    {
        // One request at a time per ticket, so one ticket can never create two sessions.
        if (!tickets.TryClaim(AuthTicketStore.LoginOtp, ticket, out var subject))
            return new LoginOtpResult.InvalidTicket();

        MemberUser? memberUser;
        try
        {
            // Read again: the account may have been suspended since the password was checked.
            memberUser = await FindActiveAsync(subject, ct);
            if (memberUser is null)
                return End(ticket, new LoginOtpResult.InvalidTicket());

            // Can never match a code, so it is not a guess and uses no attempt.
            if (!OtpPolicy.IsValidFormat(code))
                return KeepOpen(ticket, new LoginOtpResult.InvalidCode());

            // Reserved before the code is checked, exactly like a password. Null: the account is locked.
            var attempt = await lockout.TryReserveAsync(memberUser.MemberId);
            if (attempt is null)
                return End(ticket, new LoginOtpResult.AccountLocked());

            var key = AuthCacheKeys.LoginOtp(memberUser.MemberId);
            if (!otp.HasLiveCode(key))
            {
                // Nothing to guess, so the attempt is given back.
                await lockout.TryReleaseAsync(memberUser.MemberId, attempt);
                return KeepOpen(ticket, new LoginOtpResult.CodeExpired());
            }

            if (otp.Check(key, code, consume: true) != OtpCheckResult.Valid)
            {
                if (!await RecordWrongCodeAsync(memberUser.MemberId, attempt))
                    return KeepOpen(ticket, new LoginOtpResult.InvalidCode());

                otp.Revoke(key);
                return End(ticket, new LoginOtpResult.AccountLocked());
            }

            // Only now are earlier failures cleared. False: locked in a later window meanwhile.
            if (!await lockout.TryCompleteLoginAsync(memberUser.MemberId, attempt))
                return End(ticket, new LoginOtpResult.AccountLocked());
        }
        catch
        {
            tickets.Release(AuthTicketStore.LoginOtp, ticket);
            throw;
        }

        tickets.Complete(AuthTicketStore.LoginOtp, ticket);

        var sessionToken = await issuer.IssueAsync(memberUser.MemberId, memberUser.UserName, ct);
        await activity.LogAsync(memberUser.MemberId, MemberActivityEvent.LoginSucceeded, VerifyOperation);
        return new LoginOtpResult.Success(sessionToken, LoginService.PortalOf(memberUser.MemberType));
    }

    public async Task<ResendLoginOtpResult> ResendAsync(string? ticket, CancellationToken ct = default)
    {
        if (!tickets.TryPeek(AuthTicketStore.LoginOtp, ticket, out var subject))
            return new ResendLoginOtpResult.InvalidTicket();

        var memberUser = await FindActiveAsync(subject, ct);
        if (memberUser is null)
        {
            tickets.Complete(AuthTicketStore.LoginOtp, ticket);
            return new ResendLoginOtpResult.InvalidTicket();
        }

        if (LoginLockoutPolicy.IsLocked(memberUser.IsWrongAttempt, memberUser.LastLoginAttemptDateTime, clock.GetUtcNow()))
        {
            tickets.Complete(AuthTicketStore.LoginOtp, ticket);
            return new ResendLoginOtpResult.AccountLocked();
        }

        var toEmail = PasswordResetService.ResolveRecipient(memberUser.Member.Email, memberUser.UserName);
        var send = await SendAsync(memberUser.MemberId, toEmail, acceptLiveCode: false, ct);
        return send.Status switch
        {
            CodeSendStatus.Sent => new ResendLoginOtpResult.Sent(send.WaitSeconds),
            CodeSendStatus.NotDelivered => new ResendLoginOtpResult.EmailNotSent(),
            _ => new ResendLoginOtpResult.TooSoon(send.WaitSeconds)
        };
    }

    private Task<CodeSendResult> SendAsync(long memberId, string toEmail, bool acceptLiveCode, CancellationToken ct) =>
        sender.SendAsync(
            AuthCacheKeys.LoginOtp(memberId),
            (code, minutes) => AuthEmailTemplates.LoginOtp(toEmail, code, minutes),
            acceptLiveCode, ct);

    /// <summary>The ticket's member while it may still sign in with a password. Not tracked: the lockout store updates the row.</summary>
    private async Task<MemberUser?> FindActiveAsync(string subject, CancellationToken ct)
    {
        if (!long.TryParse(subject, NumberStyles.None, CultureInfo.InvariantCulture, out var memberId))
            return null;

        return await db.MemberUsers.AsNoTracking()
            .Include(u => u.Member)
            .FirstOrDefaultAsync(u => u.MemberId == memberId
                                      && u.UserStatusType == UserStatusType.Active
                                      && !u.RequiredEregVerification, ct);
    }

    /// <summary>Keeps the reserved attempt and locks the account if it was the last one. True when it did.</summary>
    private async Task<bool> RecordWrongCodeAsync(long memberId, PasswordAttempt attempt)
    {
        var locked = await lockout.TryLockAsync(memberId, attempt);
        await activity.LogAsync(memberId, MemberActivityEvent.LoginFailed, VerifyOperation, "WrongOtp");
        if (locked)
            await activity.LogAsync(memberId, MemberActivityEvent.AccountLocked, VerifyOperation, "TooManyFailures");
        return locked;
    }

    private LoginOtpResult End(string? ticket, LoginOtpResult result)
    {
        tickets.Complete(AuthTicketStore.LoginOtp, ticket);
        return result;
    }

    private LoginOtpResult KeepOpen(string? ticket, LoginOtpResult result)
    {
        tickets.Release(AuthTicketStore.LoginOtp, ticket);
        return result;
    }
}
