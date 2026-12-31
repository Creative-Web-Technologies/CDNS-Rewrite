using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Cdns.Application.Email;
using Cdns.Application.Features.Signup;
using Cdns.Application.Interfaces;
using Cdns.Application.Security;
using Cdns.Infrastructure.Persistence;
using Cdns.Domain.Entities.MemberSignupTables;
using Cdns.Domain.Entities.MemberLoginTables;
using Cdns.Domain.Enums;
using Cdns.Infrastructure.Security;
using Cdns.Infrastructure.Services.Auth;

namespace Cdns.Infrastructure.Services;

public class SignupService : ISignupService
{
    private readonly CdnsDbContext _dbContext;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IAuthResultIssuer _issuer;
    private readonly IMailService _mail;
    private readonly OtpChallengeStore _otp;
    private readonly SignupPassStore _passes;
    private readonly AuthTicketStore _tickets;
    private readonly ILogger<SignupService> _logger;
    private readonly IMemberActivityLogger _activity;

    private const string SetPasswordOperation = "SignupService.SetPasswordAsync";

    /// <summary>How long set-password stays open after a correct OTP (counted from verification).</summary>
    public static readonly TimeSpan VerifiedLifetime = TimeSpan.FromMinutes(15);

    public SignupService(
        CdnsDbContext dbContext,
        IPasswordHasher passwordHasher,
        IAuthResultIssuer issuer,
        IMailService mail,
        OtpChallengeStore otp,
        SignupPassStore passes,
        AuthTicketStore tickets,
        ILogger<SignupService> logger,
        IMemberActivityLogger activity)
    {
        _dbContext = dbContext;
        _passwordHasher = passwordHasher;
        _issuer = issuer;
        _mail = mail;
        _otp = otp;
        _passes = passes;
        _tickets = tickets;
        _logger = logger;
        _activity = activity;
    }

    private static string NormalizeTin(string? tin) =>
        new string((tin ?? "").Trim().Where(char.IsDigit).ToArray());

    // Virtual so tests can stand in for the database function (InMemory cannot run SQL).
    protected virtual async Task<int> GetTinStatusAsync(string tin)
    {
        return await _dbContext.Database
            .SqlQueryRaw<int>("SELECT check_tin_signup_status({0}) AS \"Value\"", tin)
            .FirstOrDefaultAsync();
    }

    private static (string Code, string Message) TinStatusToError(int status) => status switch
    {
        2 => ("CompanyPendingEregVerification", "This company's registration is pending eReg verification."),
        3 => ("CompanyNotActivated", "This company's registration has not yet been activated."),
        4 => ("InvalidTin", "Invalid TIN. Must be exactly 9 digits."),
        5 => ("CompanySetupIncomplete", "This company's account setup is incomplete."),
        6 => ("OrganizationNotRegistered", "Company not found. Please check your TIN."),
        _ => ("UnexpectedError", "An unexpected error occurred. Please try again."),
    };

    public async Task<VerifyTinResponse> VerifyTinAsync(string tin)
    {
        var status = await GetTinStatusAsync(tin);

        if (status == 1)
            return new VerifyTinResponse
            {
                StatusCode = status,
                Message = "TIN verified successfully.",
                // Bound to this TIN; required by register (and resend) for the next 15 minutes.
                SignupPass = _passes.Issue(NormalizeTin(tin))
            };

        var (code, message) = TinStatusToError(status);
        return new VerifyTinResponse { StatusCode = status, Code = code, Message = message };
    }

    public async Task<RegisterResponse> RegisterAsync(RegisterRequest request)
    {
        // 1. Normalize all fields before validation (null-safe for missing JSON fields)
        var tin         = NormalizeTin(request.Tin);
        var email       = (request.Email ?? "").Trim().ToLowerInvariant();
        var firstName   = (request.FirstName ?? "").Trim();
        var lastName    = (request.LastName ?? "").Trim();
        var mobile      = (request.Mobile ?? "").Replace(" ", "");
        var nic         = (request.Nic ?? "").Trim();
        var designation = (request.Designation ?? "").Trim();

        // 1b. Signup pass from verify-tin: every call spends one use, whatever the outcome.
        if (_passes.TryUse(request.SignupPass, tin) != SignupPassCheck.Ok)
            return new RegisterResponse
            {
                Success = false,
                Code    = "SignupPassInvalid",
                Message = "Your signup session has expired. Please verify your TIN again."
            };

        // 2. Field validation — runs before any DB write
        var fieldErr = ProfileValidator.ValidateSignup(
            firstName, lastName, email, mobile, nic, designation, request.AgreeToTerms);

        if (fieldErr is not null)
            return new RegisterResponse
            {
                Success = false,
                Code    = fieldErr.Value.Code,
                Field   = fieldErr.Value.Field,
                Message = "Validation failed."
            };

        if (tin.Length != 9)
            return new RegisterResponse { Success = false, Code = "InvalidTin", Message = "TIN must be exactly 9 digits." };

        // 2. TIN gate — same logic as VerifyTinAsync so they can't drift
        var tinStatus = await GetTinStatusAsync(tin);
        if (tinStatus != 1)
        {
            var (code, message) = TinStatusToError(tinStatus);
            return new RegisterResponse { Success = false, Code = code, Message = message };
        }

        // 3a. Email == Master's UserName for this company
        var company = await _dbContext.Companies
            .FirstOrDefaultAsync(c => c.TinNumber == tin);

        if (company != null)
        {
            var masterUserName = await (
                from mapping in _dbContext.CompanyMemberMappings
                join member in _dbContext.Members on mapping.MemberId equals member.MemberId
                join mu in _dbContext.MemberUsers on member.MemberId equals mu.MemberId
                where mapping.CompanyId == company.CompanyId
                    && !mapping.IsDeleted
                    && member.MemberType == MemberType.CompanyMasterMember
                select mu.UserName
            ).FirstOrDefaultAsync();

            if (masterUserName != null && masterUserName.ToLower() == email)
                return new RegisterResponse
                {
                    Success = false,
                    Code = "EmailBelongsToMaster",
                    Message = "This email is registered as the company administrator account."
                };
        }

        // 3b. Email in member_users (any existing user)
        if (await _dbContext.MemberUsers.AnyAsync(mu => mu.UserName.ToLower() == email))
            return new RegisterResponse { Success = false, Code = "AccountExists", Message = "An account with this email already exists." };

        // 3c. Email in members (not deleted)
        if (await _dbContext.Members.AnyAsync(m => !m.IsDeleted && m.Email != null && m.Email.ToLower() == email))
            return new RegisterResponse { Success = false, Code = "AccountExists", Message = "An account with this email already exists." };

        // 3d. Send limits per email: 60 s cooldown, 5 codes per hour.
        var permit = _otp.TryRecordSend(AuthCacheKeys.SignupSends(email));
        if (!permit.Allowed)
            return new RegisterResponse
            {
                Success = false,
                Code    = "TooManyRequests",
                Message = "Please wait before requesting another code.",
                RetryAfterSeconds = permit.RetryAfterSeconds
            };

        // 4. Soft-delete stale TemporaryMember rows so only the newest OTP/token is live
        var stale = await _dbContext.TemporaryMembers
            .Where(t => !t.IsDeleted && t.Email != null && t.Email.ToLower() == email)
            .ToListAsync();

        if (stale.Count > 0)
        {
            foreach (var row in stale)
            {
                row.IsDeleted = true;
                // Kill the old session's code and any verified grant along with the row.
                if (row.SignupTokenHash is { } oldTokenHash)
                {
                    _otp.Revoke(AuthCacheKeys.SignupOtp(oldTokenHash));
                    _tickets.Complete(AuthTicketStore.SignupVerified, oldTokenHash);
                }
            }
            await _dbContext.SaveChangesAsync();
            _logger.LogInformation("Soft-deleted {Count} stale TemporaryMember row(s) for {Email}", stale.Count, EmailMask.Mask(email));
        }

        // 5. Create TemporaryMember
        // The browser gets the token; the row and the cache keys below use only its hash.
        var signupToken = SecretToken.New();
        var tokenHash = SecretToken.Hash(signupToken)!;
        // The code (10 min, 5 attempts, single use) is held only in the cache, keyed by the session.
        // It is never saved: one_time_password stays empty.
        int otp = _otp.Issue(AuthCacheKeys.SignupOtp(tokenHash));

        var tempMember = new TemporaryMember
        {
            FirstName = firstName,
            LastName = lastName,
            Email = email,
            Mobile = mobile,
            Nic = nic,
            Designation = designation,
            CreatedDateTime = DateTime.UtcNow,
            SignupTokenHash = tokenHash
        };

        _dbContext.TemporaryMembers.Add(tempMember);
        await _dbContext.SaveChangesAsync();

        var sendResult = await _mail.SendEmailAsync(
            AuthEmailTemplates.SignupOtp(email, otp, (int)OtpChallengeStore.CodeLifetime.TotalMinutes));
        if (sendResult.Status == MailSendStatus.Failed)
        {
            await DiscardUnsentSignupAsync(tempMember, email, permit);
            return new RegisterResponse
            {
                Success = false,
                Code    = "EmailSendFailed",
                Message = "We could not send the verification code. Please try again in a moment."
            };
        }

        // The signup token lets its holder finish the signup, so it is never logged.
        _logger.LogInformation("Signup OTP sent for signup row {TemporaryMemberId}", tempMember.TemporaryMemberId);

        return new RegisterResponse
        {
            Success = true,
            Message = "Registration successful. Please check your email for the OTP.",
            TempSignupToken = signupToken
        };
    }

    /// <summary>
    /// The OTP email for this request was not delivered: undo only what this request did.
    /// <paramref name="created"/> is the entity instance this request added and saved; no other
    /// row is looked up or touched. Stale rows soft-deleted earlier stay soft-deleted (their
    /// codes were already revoked).
    /// </summary>
    private async Task DiscardUnsentSignupAsync(TemporaryMember created, string email, SendPermit permit)
    {
        _otp.Revoke(AuthCacheKeys.SignupOtp(created.SignupTokenHash!));
        _otp.ReleaseSend(AuthCacheKeys.SignupSends(email), permit);

        if (_dbContext.Entry(created).State == EntityState.Unchanged)
        {
            _dbContext.TemporaryMembers.Remove(created);
            try
            {
                await _dbContext.SaveChangesAsync();
            }
            catch (Exception ex)
            {
                // The row stays, but its code is revoked so it cannot be used.
                _logger.LogError("Could not remove unsent signup row {TemporaryMemberId} ({ExceptionType})",
                    created.TemporaryMemberId, ex.GetType().Name);
            }
        }
    }

    public async Task<SignupVerifyOtpResult> VerifyOtpAsync(VerifyOtpRequest request)
    {
        if (SecretToken.Hash(request.TempSignupToken) is not { } tokenHash)
        {
            _logger.LogWarning("VerifyOtp called with empty or oversized token");
            return new SignupVerifyOtpResult.InvalidToken();
        }

        // Filter IsDeleted so stale rows from previous registrations are ignored
        var tempMember = await _dbContext.TemporaryMembers
            .FirstOrDefaultAsync(x => x.SignupTokenHash == tokenHash && !x.IsDeleted);

        if (tempMember == null)
        {
            _logger.LogWarning("VerifyOtp: no active signup row for the given token");
            return new SignupVerifyOtpResult.InvalidToken();
        }

        // Expiry, the 5-attempt limit and single use are enforced by the store.
        if (_otp.Check(AuthCacheKeys.SignupOtp(tokenHash), request.Otp, consume: true) != OtpCheckResult.Valid)
        {
            _logger.LogWarning("VerifyOtp: OTP invalid, expired or exhausted for signup row {TemporaryMemberId}",
                tempMember.TemporaryMemberId);
            return new SignupVerifyOtpResult.InvalidToken();
        }

        // The only proof that the code was verified: set-password needs this ticket. A fresh 15 minutes,
        // counted from now rather than from the code's issue time.
        _tickets.Grant(AuthTicketStore.SignupVerified, tokenHash, tempMember.Email ?? string.Empty, VerifiedLifetime);

        _logger.LogInformation("OTP verified for signup row {TemporaryMemberId}", tempMember.TemporaryMemberId);
        return new SignupVerifyOtpResult.Success();
    }

    public async Task<SignupSetPasswordResult> SetPasswordAsync(SetPasswordRequest request)
    {
        if (SecretToken.Hash(request.TempSignupToken) is not { } tokenHash)
        {
            _logger.LogWarning("SetPassword called with empty or oversized token");
            return new SignupSetPasswordResult.InvalidToken();
        }

        // Checked before claiming so a weak password never holds the session.
        if (!PasswordPolicy.IsValid(request.Password))
            return new SignupSetPasswordResult.WeakPassword();

        // Refused without a verified, unexpired ticket. Claiming it is single use: of several
        // parallel calls only one gets past here.
        if (!_tickets.TryClaim(AuthTicketStore.SignupVerified, tokenHash, out _))
        {
            _logger.LogWarning("SetPassword: no verified, unclaimed session for the given token");
            return new SignupSetPasswordResult.InvalidToken();
        }

        Member newMember;
        MemberUser memberUser;
        try
        {
            var tempMember = await _dbContext.TemporaryMembers
                .FirstOrDefaultAsync(x => x.SignupTokenHash == tokenHash && !x.IsDeleted);

            if (tempMember == null)
            {
                _logger.LogWarning("SetPassword: the verified session has no active signup row");
                _tickets.Complete(AuthTicketStore.SignupVerified, tokenHash);
                return new SignupSetPasswordResult.InvalidToken();
            }

            var (hash, salt) = _passwordHasher.HashNewPassword(request.Password);

            // One transaction, so a failure leaves nothing behind and the released claim can be retried.
            await using var tx = await _dbContext.Database.BeginTransactionAsync();

            newMember = new Member
            {
                FirstName = tempMember.FirstName,
                LastName = tempMember.LastName,
                Email = tempMember.Email,
                Mobile = tempMember.Mobile,
                Nic = tempMember.Nic,
                Designation = tempMember.Designation,
                MemberType = MemberType.Member
            };

            _dbContext.Members.Add(newMember);
            await _dbContext.SaveChangesAsync();

            memberUser = new MemberUser
            {
                MemberId = newMember.MemberId,
                Member = newMember,
                UserName = tempMember.Email ?? string.Empty,
                Password = hash,
                PasswordSalt = salt,
                CreatedDateTime = DateTimeOffset.UtcNow,
                GlobalIdentity = Guid.NewGuid(),
                LastOtpGeneratedDateTime = DateTimeOffset.UtcNow,
                IsActiveOtp = false, // the member turns the sign-in code on in Settings
                MemberType = MemberType.Member,
                UserStatusType = UserStatusType.Active
            };

            _dbContext.MemberUsers.Add(memberUser);
            _dbContext.TemporaryMembers.Remove(tempMember);

            await _dbContext.SaveChangesAsync();
            await tx.CommitAsync();
        }
        catch
        {
            // Failed: give the session back so the user can try again.
            _tickets.Release(AuthTicketStore.SignupVerified, tokenHash);
            throw;
        }

        _tickets.Complete(AuthTicketStore.SignupVerified, tokenHash);

        _logger.LogInformation("Member {MemberId} created via signup for {Email}", newMember.MemberId, EmailMask.Mask(memberUser.UserName));

        // After the commit, because the logger uses its own connection and the row needs the member to
        // exist. Before the session, because the account exists even if signing in then fails.
        await _activity.LogAsync(newMember.MemberId, MemberActivityEvent.SignupCompleted, SetPasswordOperation);

        var sessionToken = await _issuer.IssueAsync(newMember.MemberId, memberUser.UserName);
        return new SignupSetPasswordResult.Success(sessionToken, "Member");
    }
}
