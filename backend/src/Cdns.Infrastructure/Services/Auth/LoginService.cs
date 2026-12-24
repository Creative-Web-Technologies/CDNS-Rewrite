using Cdns.Application.Auth;
using Cdns.Application.Interfaces;
using Cdns.Domain.Enums;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace Cdns.Infrastructure.Services.Auth;

public class LoginService : ILoginService
{
    private readonly CdnsDbContext _db;
    private readonly IPasswordHasher _hasher;
    private readonly IEregService _ereg;
    private readonly IAuthResultIssuer _issuer;
    private readonly AuthTicketStore _tickets;
    private readonly IMemberActivityLogger _activity;
    private readonly ILoginLockoutStore _lockout;
    private readonly TimeProvider _clock;

    private const string LoginOperation = "LoginService.LoginAsync";

    /// <summary>How long the master activation ticket issued at login stays valid.</summary>
    public static readonly TimeSpan ActivationTicketLifetime = TimeSpan.FromMinutes(15);

    public LoginService(
        CdnsDbContext db,
        IPasswordHasher hasher,
        IEregService ereg,
        IAuthResultIssuer issuer,
        AuthTicketStore tickets,
        IMemberActivityLogger activity,
        ILoginLockoutStore lockout,
        TimeProvider clock)
    {
        _db = db;
        _hasher = hasher;
        _ereg = ereg;
        _issuer = issuer;
        _tickets = tickets;
        _activity = activity;
        _lockout = lockout;
        _clock = clock;
    }


    public async Task<LoginResult> LoginAsync(string userName, string password, CancellationToken ct = default)
    {
        var memberUser = await _db.MemberUsers
            .Include(u => u.Member)
            .FirstOrDefaultAsync(u => u.UserName == userName, ct);

        if (memberUser is null)
            return new LoginResult.InvalidCredentials();

        if (memberUser.IsWrongAttempt)
        {
            if ((memberUser.LastLoginAttemptDateTime ?? DateTimeOffset.MinValue) + LoginLockoutPolicy.Window < _clock.GetUtcNow())
            {
                // The lock has expired: auto-unlock and treat this as a fresh attempt. The failures
                // that tripped it are older than the window, so the count starts again from 0.
                memberUser.IsWrongAttempt = false;
                await _db.SaveChangesAsync(ct);
            }
            else
            {
                return new LoginResult.AccountLocked();
            }
        }

        // Master activation: eReg validates credentials instead of a local password check
        if (memberUser.MemberType == MemberType.CompanyMasterMember && memberUser.RequiredEregVerification)
        {
            var eregOk = await _ereg.ValidateMasterActivation(userName, password);
            if (!eregOk)
            {
                var count = await _lockout.RecordFailureAndCountAsync(
                    memberUser.MemberId, MemberActivityEvent.LoginFailed, LoginOperation, "EregRejected", ct);

                if (count >= LoginLockoutPolicy.MaxFailedAttempts)
                {
                    if (await _lockout.TryLockAsync(memberUser.MemberId, ct))
                        await _activity.LogAsync(memberUser.MemberId, MemberActivityEvent.AccountLocked, LoginOperation, "TooManyFailures");
                    return new LoginResult.AccountLocked();
                }

                return new LoginResult.InvalidCredentials();
            }

            // A fresh random ticket, valid 15 minutes, carries the client through the activation flow.
            var ticket = _tickets.Issue(
                AuthTicketStore.MasterActivation,
                memberUser.MemberId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ActivationTicketLifetime);
            return new LoginResult.MasterActivationRequired(ticket);
        }

        // Status check lives here — AFTER the eReg branch — so CompanyMasterMembers with
        // RequiredEregVerification (legitimately NotActive until activation completes) are
        // not blocked. Generic response: callers must not be able to distinguish a disabled
        // account from a wrong password (enumeration / insider-knowledge risk).
        if (memberUser.UserStatusType != UserStatusType.Active)
            return new LoginResult.InvalidCredentials();

        if (!_hasher.Verify(password, memberUser.Password, memberUser.PasswordSalt))
        {
            var count = await _lockout.RecordFailureAndCountAsync(
                memberUser.MemberId, MemberActivityEvent.LoginFailed, LoginOperation, "WrongPassword", ct);

            if (count >= LoginLockoutPolicy.MaxFailedAttempts)
            {
                // Only the request that flipped the lock logs it, and it keeps today's generic
                // answer. A racing request that found the lock already set answers as a locked account.
                if (!await _lockout.TryLockAsync(memberUser.MemberId, ct))
                    return new LoginResult.AccountLocked();

                await _activity.LogAsync(memberUser.MemberId, MemberActivityEvent.AccountLocked, LoginOperation, "TooManyFailures");
            }

            return new LoginResult.InvalidCredentials();
        }

        memberUser.IsWrongAttempt = false;
        memberUser.LastLoginAttemptDateTime = _clock.GetUtcNow();
        await _db.SaveChangesAsync(ct);

        var sessionToken = await _issuer.IssueAsync(memberUser.MemberId, memberUser.UserName, ct);
        // LoginSucceeded is also the reset marker that restarts the failed-attempt count.
        await _activity.LogAsync(memberUser.MemberId, MemberActivityEvent.LoginSucceeded, LoginOperation);
        var portal = memberUser.MemberType == MemberType.CompanyMasterMember ? "Company" : "Member";
        return new LoginResult.Success(sessionToken, portal);
    }
}
