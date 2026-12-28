using System.Net.Mail;
using Cdns.Application.Auth;
using Cdns.Application.Email;
using Cdns.Application.Feature.Profile;
using Cdns.Application.Interfaces;
using Cdns.Application.Notifications;
using Cdns.Application.Security;
using Cdns.Domain.Entities.MemberLoginTables;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Security;
using Cdns.Infrastructure.Services.Auth;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Cdns.Infrastructure.Services.Profile;

/// <summary>
/// Account settings for the current member. Every check of the current password shares
/// the login failed-attempt lockout, and a successful change invalidates the member's
/// other sessions (the current one is kept).
/// </summary>
public sealed class ProfileService : IProfileService
{
    private readonly CdnsDbContext _db;
    private readonly ICurrentUser _currentUser;
    private readonly IPasswordHasher _hasher;
    private readonly IProfileImageStorage _storage;
    private readonly IHttpContextAccessor _http;
    private readonly IMemberActivityLogger _activity;
    private readonly ILoginLockoutStore _lockout;
    private readonly OtpChallengeStore _otp;
    private readonly EmailedCodeSender _codes;

    private const string UpdateDetailsOperation = "ProfileService.UpdateDetailsAsync";
    private const string ChangePasswordOperation = "ProfileService.ChangePasswordAsync";
    private const string ChangeEmailOperation = "ProfileService.ChangeNotificationEmailAsync";

    private const string SendOtpSetupOperation = "ProfileService.SendLoginOtpSetupCodeAsync";
    private const string EnableOtpOperation = "ProfileService.EnableLoginOtpAsync";
    private const string DisableOtpOperation = "ProfileService.DisableLoginOtpAsync";

    private const int MaxImageBytes = 2 * 1024 * 1024; // 2 MB
    private const int MaxEmailLength = 254;

    public ProfileService(
        CdnsDbContext db,
        ICurrentUser currentUser,
        IPasswordHasher hasher,
        IProfileImageStorage storage,
        IHttpContextAccessor http,
        IMemberActivityLogger activity,
        ILoginLockoutStore lockout,
        OtpChallengeStore otp,
        EmailedCodeSender codes)
    {
        _db = db;
        _currentUser = currentUser;
        _hasher = hasher;
        _storage = storage;
        _http = http;
        _activity = activity;
        _lockout = lockout;
        _otp = otp;
        _codes = codes;
    }

    private async Task<MemberUser> LoadMemberUserAsync(CancellationToken ct)
    {
        var memberId = _currentUser.MemberId;
        return await _db.MemberUsers.Include(u => u.Member)
            .FirstOrDefaultAsync(u => u.MemberId == memberId, ct)
            ?? throw new InvalidOperationException($"Current member {memberId} was not found.");
    }

    public async Task<ProfileDto> GetProfileAsync(CancellationToken ct = default)
    {
        var mu = await LoadMemberUserAsync(ct);
        var m = mu.Member;
        var fullName = $"{m.FirstName} {m.LastName}".Trim();
        var effective = NotificationEmailResolver.Resolve(m.NotificationEmail, m.Email, mu.UserName);

        return new ProfileDto(
            m.MemberId,
            m.FirstName,
            m.LastName,
            fullName,
            mu.UserName,
            m.Email,
            m.Mobile,
            m.Nic,
            m.Designation,
            m.NotificationEmail,
            effective,
            _storage.IsManaged(m.MemberId, m.ProfileImage),
            (int)mu.MemberType,
            mu.IsActiveOtp,
            PasswordResetService.ResolveRecipient(m.Email, mu.UserName),
            m.AutoCompleteEnabledAt is not null);
    }

    public async Task<UpdateDetailsResult> UpdateDetailsAsync(UpdateDetailsRequest request, CancellationToken ct = default)
    {
        // Cleaned the same way as signup and Master activation.
        var firstName   = (request.FirstName ?? "").Trim();
        var lastName    = (request.LastName ?? "").Trim();
        var mobile      = (request.Mobile ?? "").Replace(" ", "");
        var designation = (request.Designation ?? "").Trim();

        if (ProfileValidator.ValidateDetails(firstName, lastName, mobile, designation) is { } invalid)
            return new UpdateDetailsResult.ValidationError(invalid.Code, invalid.Field);

        var mu = await LoadMemberUserAsync(ct);
        var m = mu.Member;

        var changed = new List<string>();
        if (m.FirstName != firstName)     changed.Add("firstName");
        if (m.LastName != lastName)       changed.Add("lastName");
        if (m.Mobile != mobile)           changed.Add("mobile");
        if (m.Designation != designation) changed.Add("designation");

        if (changed.Count > 0)
        {
            m.FirstName   = firstName;
            m.LastName    = lastName;
            m.Mobile      = mobile;
            m.Designation = designation;
            await _db.SaveChangesAsync(ct);

            // Which fields changed, never the old or new values.
            await _activity.LogAsync(
                mu.MemberId, MemberActivityEvent.PersonalDetailsChanged, UpdateDetailsOperation, string.Join(",", changed));
        }

        return new UpdateDetailsResult.Success(firstName, lastName, $"{firstName} {lastName}", mobile, designation);
    }

    /// <summary>
    /// Checks the current password with the SAME attempts as login, reserved before the check. An
    /// attempt is returned only when it was right; the caller must release it or reset the counter.
    /// Locked: refused, or this failure set the lock. The current session is unaffected.
    /// </summary>
    private async Task<(PasswordAttempt? Accepted, bool Locked)> CheckCurrentPasswordAsync(
        MemberUser mu, string currentPassword, MemberActivityEvent failure, string operation)
    {
        // Null: the account is locked, or every attempt in the window is used or still being checked.
        var attempt = await _lockout.TryReserveAsync(mu.MemberId);
        if (attempt is null)
            return (null, true);

        if (_hasher.Verify(currentPassword, mu.Password, mu.PasswordSalt))
            return (attempt, false);

        var locked = await _lockout.TryLockAsync(mu.MemberId, attempt);
        await _activity.LogAsync(mu.MemberId, failure, operation, "WrongCurrentPassword");
        if (locked)
            await _activity.LogAsync(mu.MemberId, MemberActivityEvent.AccountLocked, operation, "TooManyFailures");
        return (null, locked);
    }

    public async Task<ChangePasswordResult> ChangePasswordAsync(string currentPassword, string newPassword, CancellationToken ct = default)
    {
        var mu = await LoadMemberUserAsync(ct);

        var (attempt, locked) = await CheckCurrentPasswordAsync(
            mu, currentPassword, MemberActivityEvent.PasswordChangeFailed, ChangePasswordOperation);
        if (attempt is null)
            return locked ? new ChangePasswordResult.AccountLocked() : new ChangePasswordResult.IncorrectCurrentPassword();

        // The current password was right but nothing changes: the attempt does not count.
        if (currentPassword == newPassword)
        {
            await _lockout.TryReleaseAsync(mu.MemberId, attempt);
            return new ChangePasswordResult.SameAsCurrent();
        }

        if (!PasswordPolicy.IsValid(newPassword))
        {
            await _lockout.TryReleaseAsync(mu.MemberId, attempt);
            return new ChangePasswordResult.WeakPassword();
        }

        var (hash, salt) = _hasher.HashNewPassword(newPassword);
        mu.Password = hash;
        mu.PasswordSalt = salt;
        LoginLockoutStore.MarkReset(_db, mu); // saved together with the new password below

        // Invalidate the member's OTHER sessions; keep the current one so the
        // user stays signed in on this device.
        Guid? currentSession = null;
        if (_http.HttpContext?.Request.Cookies.TryGetValue("session_id", out var raw) == true &&
            Guid.TryParse(raw, out var sid))
            currentSession = sid;

        var others = await _db.MemberLoginSessions
            .Where(s => s.MemberId == mu.MemberId && (currentSession == null || s.SessionId != currentSession))
            .ToListAsync(ct);
        if (others.Count > 0)
            _db.MemberLoginSessions.RemoveRange(others);

        await _db.SaveChangesAsync(ct);
        await _activity.LogAsync(mu.MemberId, MemberActivityEvent.PasswordChanged, ChangePasswordOperation);
        return new ChangePasswordResult.Success();
    }

    public async Task<SendLoginOtpSetupCodeResult> SendLoginOtpSetupCodeAsync(
        string currentPassword, CancellationToken ct = default)
    {
        var mu = await LoadMemberUserAsync(ct);
        var (attempt, locked) = await CheckCurrentPasswordAsync(
            mu, currentPassword, MemberActivityEvent.LoginOtpChangeFailed, SendOtpSetupOperation);
        if (attempt is null)
            return locked
                ? new SendLoginOtpSetupCodeResult.AccountLocked()
                : new SendLoginOtpSetupCodeResult.IncorrectCurrentPassword();

        // Right, so this attempt does not count; earlier failures still do.
        await _lockout.TryReleaseAsync(mu.MemberId, attempt);

        if (mu.IsActiveOtp)
            return new SendLoginOtpSetupCodeResult.AlreadyOn();

        // The same address the sign-in codes will go to, so the code proves that it works.
        var toEmail = PasswordResetService.ResolveRecipient(mu.Member.Email, mu.UserName);
        var send = await _codes.SendAsync(
            AuthCacheKeys.LoginOtpSetup(mu.MemberId),
            (code, minutes) => AuthEmailTemplates.LoginOtpSetup(toEmail, code, minutes),
            acceptLiveCode: true, ct);
        return send.Status switch
        {
            CodeSendStatus.Sent => new SendLoginOtpSetupCodeResult.Sent(false, send.WaitSeconds),
            CodeSendStatus.StillLive => new SendLoginOtpSetupCodeResult.Sent(true, send.WaitSeconds),
            CodeSendStatus.NotDelivered => new SendLoginOtpSetupCodeResult.EmailNotSent(),
            _ => new SendLoginOtpSetupCodeResult.TooSoon(send.WaitSeconds)
        };
    }

    public async Task<EnableLoginOtpResult> EnableLoginOtpAsync(string? code, CancellationToken ct = default)
    {
        var mu = await LoadMemberUserAsync(ct);

        // A code exists only if the current password was right when it was asked for. Its own limits
        // apply (10 minutes, 5 tries, single use); wrong ones do not lock a member who is signed in.
        var key = AuthCacheKeys.LoginOtpSetup(mu.MemberId);
        if (!_otp.HasLiveCode(key))
            return new EnableLoginOtpResult.CodeExpired();

        if (_otp.Check(key, code, consume: true) != OtpCheckResult.Valid)
        {
            await _activity.LogAsync(mu.MemberId, MemberActivityEvent.LoginOtpChangeFailed, EnableOtpOperation, "WrongOtp");
            return new EnableLoginOtpResult.InvalidCode();
        }

        await SetLoginOtpAsync(mu, true, MemberActivityEvent.LoginOtpEnabled, EnableOtpOperation, ct);
        return new EnableLoginOtpResult.Success();
    }

    public async Task<DisableLoginOtpResult> DisableLoginOtpAsync(string currentPassword, CancellationToken ct = default)
    {
        var mu = await LoadMemberUserAsync(ct);
        var (attempt, locked) = await CheckCurrentPasswordAsync(
            mu, currentPassword, MemberActivityEvent.LoginOtpChangeFailed, DisableOtpOperation);
        if (attempt is null)
            return locked ? new DisableLoginOtpResult.AccountLocked() : new DisableLoginOtpResult.IncorrectCurrentPassword();

        await _lockout.TryReleaseAsync(mu.MemberId, attempt);
        await SetLoginOtpAsync(mu, false, MemberActivityEvent.LoginOtpDisabled, DisableOtpOperation, ct);
        return new DisableLoginOtpResult.Success();
    }

    /// <summary>Saves the setting and records it. Nothing is recorded when it already had that value.</summary>
    private async Task SetLoginOtpAsync(
        MemberUser mu, bool enabled, MemberActivityEvent changed, string operation, CancellationToken ct)
    {
        if (mu.IsActiveOtp == enabled) return;

        mu.IsActiveOtp = enabled;
        await _db.SaveChangesAsync(ct);
        await _activity.LogAsync(mu.MemberId, changed, operation);
    }

    public async Task<ChangeNotificationEmailResult> ChangeNotificationEmailAsync(string? email, CancellationToken ct = default)
    {
        var mu = await LoadMemberUserAsync(ct);
        var m = mu.Member;

        string? toStore;
        if (string.IsNullOrWhiteSpace(email))
        {
            toStore = null; // clear → fall back to the account email
        }
        else
        {
            var trimmed = email.Trim();
            if (trimmed.Length > MaxEmailLength)
                return new ChangeNotificationEmailResult.InvalidEmail();
            try
            {
                var parsed = new MailAddress(trimmed);
                if (!string.Equals(parsed.Address, trimmed, StringComparison.OrdinalIgnoreCase))
                    return new ChangeNotificationEmailResult.InvalidEmail();
            }
            catch (FormatException)
            {
                return new ChangeNotificationEmailResult.InvalidEmail();
            }
            toStore = trimmed;
        }

        m.NotificationEmail = toStore;
        await _db.SaveChangesAsync(ct);
        await _activity.LogAsync(mu.MemberId, MemberActivityEvent.NotificationEmailChanged, ChangeEmailOperation);

        var effective = NotificationEmailResolver.Resolve(m.NotificationEmail, m.Email, mu.UserName);
        return new ChangeNotificationEmailResult.Success(m.NotificationEmail, effective);
    }

    public async Task<UploadPhotoResult> UploadPhotoAsync(byte[] content, CancellationToken ct = default)
    {
        if (content.Length > MaxImageBytes)
            return new UploadPhotoResult.ImageTooLarge();

        var ext = ImageSniffer.Detect(content);
        if (ext is null)
            return new UploadPhotoResult.InvalidImage();

        var mu = await LoadMemberUserAsync(ct);
        var previous = mu.Member.ProfileImage;

        // Order: write the new file, then point the row at it, then delete the old.
        var newName = await _storage.SaveAsync(mu.MemberId, content, ext, ct);
        mu.Member.ProfileImage = newName;
        await _db.SaveChangesAsync(ct);

        if (_storage.IsManaged(mu.MemberId, previous) && previous != newName)
            _storage.Delete(previous);

        return new UploadPhotoResult.Success();
    }

    public async Task DeletePhotoAsync(CancellationToken ct = default)
    {
        var mu = await LoadMemberUserAsync(ct);
        var previous = mu.Member.ProfileImage;
        mu.Member.ProfileImage = null;
        await _db.SaveChangesAsync(ct);

        if (_storage.IsManaged(mu.MemberId, previous))
            _storage.Delete(previous);
    }

    public async Task<ProfilePhoto?> GetPhotoAsync(CancellationToken ct = default)
    {
        var memberId = _currentUser.MemberId;
        var member = await _db.Members.FirstOrDefaultAsync(m => m.MemberId == memberId, ct);
        if (member is null) return null;

        var bytes = await _storage.ReadAsync(memberId, member.ProfileImage, ct);
        if (bytes is null) return null;

        var ext = Path.GetExtension(member.ProfileImage)!.TrimStart('.').ToLowerInvariant();
        return new ProfilePhoto(bytes, ImageSniffer.ContentType(ext));
    }
}
