using System.Security.Cryptography;
using Cdns.Application.Auth;
using Cdns.Application.Interfaces;
using Cdns.Domain.Enums;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Security;
using Cdns.Infrastructure.Services.Activity;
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
    private readonly RefusedLoginLog _refused;
    private readonly ILoginOtpService _loginOtp;

    private const string LoginOperation = "LoginService.LoginAsync";

    // Random bytes in the stored format (64-byte hash, 34-byte salt): no password matches them.
    private static readonly string DummyHash = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));
    private static readonly string DummySalt = Convert.ToBase64String(RandomNumberGenerator.GetBytes(34));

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
        RefusedLoginLog refused,
        ILoginOtpService loginOtp)
    {
        _db = db;
        _hasher = hasher;
        _ereg = ereg;
        _issuer = issuer;
        _tickets = tickets;
        _activity = activity;
        _lockout = lockout;
        _refused = refused;
        _loginOtp = loginOtp;
    }


    public async Task<LoginResult> LoginAsync(string userName, string password, CancellationToken ct = default)
    {
        // No stored password is blank. Rejected before the lookup, so the answer and its timing are
        // the same for every user name, and no attempt is used.
        if (string.IsNullOrWhiteSpace(password))
            return new LoginResult.InvalidCredentials();

        // Stored user names have no surrounding spaces (signup trims them too); citext ignores case.
        userName = (userName ?? string.Empty).Trim();

        // Not tracked: the lockout store updates this row while the request runs.
        var memberUser = await _db.MemberUsers.AsNoTracking()
            .Include(u => u.Member)
            .FirstOrDefaultAsync(u => u.UserName == userName, ct);

        // A master pending activation is checked by eReg and is legitimately NotActive until then,
        // so it has its own status rule. A suspended or deactivated one never reaches eReg.
        var needsEreg = memberUser is
            { MemberType: MemberType.CompanyMasterMember, RequiredEregVerification: true };

        // Generic response: callers must not be able to distinguish an unknown or disabled account
        // from a wrong password (enumeration / insider-knowledge risk). The dummy check costs the
        // same as a real one, so the response time does not give it away either.
        if (memberUser is null
            || !(needsEreg ? PendingMaster.MayActivate(memberUser) : memberUser.UserStatusType == UserStatusType.Active))
        {
            _hasher.Verify(password, DummyHash, DummySalt);
            // In memory and the same work for both, so it does not tell them apart by time.
            _refused.Record(userName, memberUser?.MemberId, memberUser?.UserStatusType);
            return new LoginResult.InvalidCredentials();
        }

        // Reserved and committed before the password is checked. If this throws, nothing is checked.
        // Null: the account is locked, or every attempt in the window is used or still being checked.
        var attempt = await _lockout.TryReserveAsync(memberUser.MemberId);
        if (attempt is null)
            return new LoginResult.AccountLocked();

        // Master activation: eReg validates credentials instead of a local password check
        if (needsEreg)
        {
            bool eregOk;
            try
            {
                eregOk = await _ereg.ValidateMasterActivation(userName, password);
            }
            catch (EregUnavailableException) when (!ct.IsCancellationRequested)
            {
                // eReg gave no answer, so the attempt is given back. Any other error, or a client
                // that has gone away, keeps it.
                await _lockout.TryReleaseAsync(memberUser.MemberId, attempt);
                throw;
            }

            if (!eregOk)
            {
                return await RecordFailureAsync(memberUser.MemberId, attempt, "EregRejected")
                    ? new LoginResult.AccountLocked()
                    : new LoginResult.InvalidCredentials();
            }

            // Accepted: this attempt does not count, but earlier failures still do.
            await _lockout.TryReleaseAsync(memberUser.MemberId, attempt);

            // A fresh random ticket, valid 15 minutes, carries the client through the activation flow.
            var ticket = _tickets.Issue(
                AuthTicketStore.MasterActivation,
                memberUser.MemberId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ActivationTicketLifetime);
            return new LoginResult.MasterActivationRequired(ticket);
        }

        if (!VerifyStored(_hasher, password, memberUser.Password, memberUser.PasswordSalt))
        {
            // The attempt that sets the lock keeps the generic answer; the next one is told.
            await RecordFailureAsync(memberUser.MemberId, attempt, "WrongPassword");
            return new LoginResult.InvalidCredentials();
        }

        if (memberUser.IsActiveOtp)
        {
            // Gives back this request's attempt only. Earlier failures still count until the code is
            // right, or a known password could be used to reset the count and guess codes for ever.
            await _lockout.TryReleaseAsync(memberUser.MemberId, attempt);
            return await _loginOtp.StartAsync(memberUser.MemberId, memberUser.Member.Email, memberUser.UserName, ct);
        }

        // Clears the counter. False only when the account was locked in a later window meanwhile.
        if (!await _lockout.TryCompleteLoginAsync(memberUser.MemberId, attempt))
            return new LoginResult.AccountLocked();

        var sessionToken = await _issuer.IssueAsync(memberUser.MemberId, memberUser.UserName, ct);
        await _activity.LogAsync(memberUser.MemberId, MemberActivityEvent.LoginSucceeded, LoginOperation);
        return new LoginResult.Success(sessionToken, PortalOf(memberUser.MemberType));
    }

    /// <summary>
    /// Checks a member's stored password. A member without one (a synced Master before activation)
    /// always fails, whatever the check says. The dummy check still runs, so it takes the same time.
    /// </summary>
    internal static bool VerifyStored(IPasswordHasher hasher, string password, string? storedHash, string? storedSalt)
    {
        var hasPassword = storedHash is not null && storedSalt is not null;
        var matches = hasher.Verify(
            password, hasPassword ? storedHash! : DummyHash, hasPassword ? storedSalt! : DummySalt);
        return hasPassword && matches;
    }

    internal static string PortalOf(MemberType type) =>
        type == MemberType.CompanyMasterMember ? "Company" : "Member";

    /// <summary>
    /// Keeps the reserved attempt, locks the account if it was the last one, then writes the
    /// history rows (best effort). True when this call set the lock.
    /// </summary>
    private async Task<bool> RecordFailureAsync(long memberId, PasswordAttempt attempt, string reason)
    {
        var locked = await _lockout.TryLockAsync(memberId, attempt);
        await _activity.LogAsync(memberId, MemberActivityEvent.LoginFailed, LoginOperation, reason);
        if (locked)
            await _activity.LogAsync(memberId, MemberActivityEvent.AccountLocked, LoginOperation, "TooManyFailures");
        return locked;
    }
}
