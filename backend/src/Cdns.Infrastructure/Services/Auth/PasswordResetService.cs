using Cdns.Application.Auth;
using Cdns.Application.Interfaces;
using Cdns.Application.Security;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Cdns.Infrastructure.Services.Auth;

public class PasswordResetService : IPasswordResetService
{
    private readonly CdnsDbContext _db;
    private readonly IPasswordHasher _hasher;
    private readonly IEmailService _email;
    private readonly IMemoryCache _cache;
    private readonly OtpChallengeStore _otp;

    public PasswordResetService(
        CdnsDbContext db,
        IPasswordHasher hasher,
        IEmailService email,
        IMemoryCache cache,
        OtpChallengeStore otp)
    {
        _db = db;
        _hasher = hasher;
        _email = email;
        _cache = cache;
        _otp = otp;
    }

    public async Task<SendOtpResult> SendOtpAsync(string userName, CancellationToken ct = default)
    {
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

        // The live code (expiry, attempts, single use) is held only in the cache.
        var otp = _otp.Issue(AuthCacheKeys.ResetOtp(userName));
        memberUser.ActivationCode = otp;
        memberUser.IsActiveOtp = true;
        memberUser.LastOtpGeneratedDateTime = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);

        // Fall back to UserName (email) if Member.Email is not populated
        var toEmail = memberUser.Member.Email ?? memberUser.UserName;
        await _email.SendOtpAsync(toEmail, otp, ct);

        return new SendOtpResult.Sent();
    }

    public async Task<VerifyOtpResult> VerifyOtpAsync(string userName, string otp, CancellationToken ct = default)
    {
        // Counts against the same attempt limit as reset-password; a correct code is not used up here.
        if (_otp.Check(AuthCacheKeys.ResetOtp(userName), otp, consume: false) != OtpCheckResult.Valid)
            return new VerifyOtpResult.Invalid();

        var memberUser = await _db.MemberUsers
            .FirstOrDefaultAsync(u => u.UserName == userName, ct);

        if (memberUser is null)
            return new VerifyOtpResult.Invalid();

        memberUser.IsWrongAttempt = false; // unlock account on valid OTP
        await _db.SaveChangesAsync(ct);

        return new VerifyOtpResult.Valid();
    }

    public async Task<ResetPasswordResult> ResetPasswordAsync(
        string userName, string otp, string newPassword, CancellationToken ct = default)
    {
        // Checked before the code so a weak password does not burn a correct code.
        if (!PasswordPolicy.IsValid(newPassword))
            return new ResetPasswordResult.WeakPassword();

        if (_otp.Check(AuthCacheKeys.ResetOtp(userName), otp, consume: true) != OtpCheckResult.Valid)
            return new ResetPasswordResult.InvalidOtp();

        var memberUser = await _db.MemberUsers
            .FirstOrDefaultAsync(u => u.UserName == userName, ct);

        if (memberUser is null)
            return new ResetPasswordResult.UserNotFound();

        var sessions = await _db.MemberLoginSessions
            .Where(s => s.MemberId == memberUser.MemberId)
            .ToListAsync(ct);
        _db.MemberLoginSessions.RemoveRange(sessions);

        var (hash, salt) = _hasher.HashNewPassword(newPassword);
        memberUser.Password = hash;
        memberUser.PasswordSalt = salt;
        memberUser.IsActiveOtp = false;
        memberUser.ActivationCode = 0;
        memberUser.IsWrongAttempt = false;

        await _db.SaveChangesAsync(ct);

        _cache.Remove(AuthCacheKeys.WrongAttempts(memberUser.UserName));

        return new ResetPasswordResult.Success();
    }
}
