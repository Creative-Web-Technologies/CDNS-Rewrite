using Cdns.Application.Auth;
using Cdns.Application.Email;
using Cdns.Application.Interfaces;
using Cdns.Application.Security;
using Cdns.Domain.Entities.MemberLoginTables;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Cdns.Infrastructure.Services.Auth;

public class PasswordResetService : IPasswordResetService
{
    private readonly CdnsDbContext _db;
    private readonly IPasswordHasher _hasher;
    private readonly IMailService _mail;
    private readonly OtpChallengeStore _otp;
    private readonly ILogger<PasswordResetService> _logger;
    private readonly IMemberActivityLogger _activity;
    private readonly TimeProvider _clock;

    private const string SendOtpOperation = "PasswordResetService.SendOtpAsync";
    private const string VerifyOtpOperation = "PasswordResetService.VerifyOtpAsync";
    private const string ResetOperation = "PasswordResetService.ResetPasswordAsync";

    public PasswordResetService(
        CdnsDbContext db,
        IPasswordHasher hasher,
        IMailService mail,
        OtpChallengeStore otp,
        ILogger<PasswordResetService> logger,
        IMemberActivityLogger activity,
        TimeProvider clock)
    {
        _db = db;
        _hasher = hasher;
        _mail = mail;
        _otp = otp;
        _logger = logger;
        _activity = activity;
        _clock = clock;
    }

    public async Task<SendOtpResult> SendOtpAsync(string userName, CancellationToken ct = default)
    {
        // Trimmed first, so the limit, the code and the lookup all use the same name.
        userName = (userName ?? string.Empty).Trim();

        // Limits are applied before the account lookup, and the endpoint always answers 200,
        // so neither the cooldown nor the hourly cap reveals whether the account exists.
        var permit = _otp.TryRecordSend(AuthCacheKeys.ResetSends(userName));
        if (!permit.Allowed)
            return new SendOtpResult.RateLimited(permit.RetryAfterSeconds);

        var memberUser = await _db.MemberUsers
            .Include(u => u.Member)
            .FirstOrDefaultAsync(u => u.UserName == userName, ct);

        if (memberUser is null)
            return new SendOtpResult.UserNotFound();

        // The code (expiry, attempts, single use) is held only in the cache and never saved.
        // activation_code is a required column, so 0 (never a real code) means empty.
        var otp = _otp.Issue(AuthCacheKeys.ResetOtp(userName));
        memberUser.ActivationCode = 0;
        memberUser.IsActiveOtp = true;
        memberUser.LastOtpGeneratedDateTime = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        await _activity.LogAsync(memberUser.MemberId, MemberActivityEvent.PasswordResetRequested, SendOtpOperation);

        // Sent inline. The endpoint answers 200 whatever happens here.
        var toEmail = ResolveRecipient(memberUser.Member.Email, memberUser.UserName);
        var sent = await _mail.SendEmailAsync(
            AuthEmailTemplates.PasswordResetOtp(toEmail, otp, (int)OtpChallengeStore.CodeLifetime.TotalMinutes),
            ct);
        if (!sent)
        {
            // Never delivered: give back the cooldown and the hourly slot.
            _otp.ReleaseSend(AuthCacheKeys.ResetSends(userName), permit);
            _logger.LogWarning("Password reset code for {Recipient} not delivered; send limit released",
                EmailMask.Mask(toEmail));
        }

        return new SendOtpResult.Sent();
    }

    /// <summary>The account email, or the login user name (an email in this system) when it is blank.</summary>
    internal static string ResolveRecipient(string? memberEmail, string userName) =>
        string.IsNullOrWhiteSpace(memberEmail) ? userName : memberEmail.Trim();

    public async Task<VerifyOtpResult> VerifyOtpAsync(string userName, string otp, CancellationToken ct = default)
    {
        userName = (userName ?? string.Empty).Trim();

        // Counts against the same attempt limit as reset-password; a correct code is not used up here.
        if (_otp.Check(AuthCacheKeys.ResetOtp(userName), otp, consume: false) != OtpCheckResult.Valid)
            return new VerifyOtpResult.Invalid();

        var memberUser = await _db.MemberUsers
            .FirstOrDefaultAsync(u => u.UserName == userName, ct);

        if (memberUser is null)
            return new VerifyOtpResult.Invalid();

        // Read before MarkReset clears it: "unlocked" is only recorded when there was a lock.
        var wasLocked = IsLocked(memberUser);

        // Unlock the account and restart its attempts on a valid code.
        LoginLockoutStore.MarkReset(_db, memberUser);
        await _db.SaveChangesAsync(ct);
        if (wasLocked)
            await _activity.LogAsync(memberUser.MemberId, MemberActivityEvent.AccountUnlocked, VerifyOtpOperation, "ResetOtpVerified");

        return new VerifyOtpResult.Valid();
    }

    public async Task<ResetPasswordResult> ResetPasswordAsync(
        string userName, string otp, string newPassword, CancellationToken ct = default)
    {
        userName = (userName ?? string.Empty).Trim();

        // Checked before the code so a weak password does not burn a correct code.
        if (!PasswordPolicy.IsValid(newPassword))
            return new ResetPasswordResult.WeakPassword();

        if (_otp.Check(AuthCacheKeys.ResetOtp(userName), otp, consume: true) != OtpCheckResult.Valid)
            return new ResetPasswordResult.InvalidOtp();

        var memberUser = await _db.MemberUsers
            .FirstOrDefaultAsync(u => u.UserName == userName, ct);

        if (memberUser is null)
            return new ResetPasswordResult.UserNotFound();

        // Read before MarkReset clears it. False when verify-otp already ended the lock.
        var wasLocked = IsLocked(memberUser);

        var sessions = await _db.MemberLoginSessions
            .Where(s => s.MemberId == memberUser.MemberId)
            .ToListAsync(ct);
        _db.MemberLoginSessions.RemoveRange(sessions);

        var (hash, salt) = _hasher.HashNewPassword(newPassword);
        memberUser.Password = hash;
        memberUser.PasswordSalt = salt;
        memberUser.IsActiveOtp = false;
        memberUser.ActivationCode = 0;
        LoginLockoutStore.MarkReset(_db, memberUser);

        // One save: the new password, the ended sessions and the cleared lock and counter.
        await _db.SaveChangesAsync(ct);
        await _activity.LogAsync(memberUser.MemberId, MemberActivityEvent.PasswordReset, ResetOperation);
        if (wasLocked)
            await _activity.LogAsync(memberUser.MemberId, MemberActivityEvent.AccountUnlocked, ResetOperation, "PasswordReset");

        return new ResetPasswordResult.Success();
    }

    private bool IsLocked(MemberUser memberUser) => LoginLockoutPolicy.IsLocked(
        memberUser.IsWrongAttempt, memberUser.LastLoginAttemptDateTime, _clock.GetUtcNow());
}
