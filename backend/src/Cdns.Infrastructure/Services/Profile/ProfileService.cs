using System.Net.Mail;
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
using Microsoft.Extensions.Caching.Memory;

namespace Cdns.Infrastructure.Services.Profile;

/// <summary>
/// Account settings for the current member. Password changes share the login
/// failed-attempt lockout, and a successful change invalidates the member's
/// other sessions (the current one is kept).
/// </summary>
public sealed class ProfileService : IProfileService
{
    private readonly CdnsDbContext _db;
    private readonly ICurrentUser _currentUser;
    private readonly IPasswordHasher _hasher;
    private readonly IProfileImageStorage _storage;
    private readonly IMemoryCache _cache;
    private readonly IHttpContextAccessor _http;
    private readonly IMemberActivityLogger _activity;

    private const string ChangePasswordOperation = "ProfileService.ChangePasswordAsync";
    private const string ChangeEmailOperation = "ProfileService.ChangeNotificationEmailAsync";

    // Mirror LoginService so a wrong current password counts toward the same lockout.
    private const int MaxFailedAttempts = 5;
    private const int LockoutMinutes = 20;

    private const int MaxImageBytes = 2 * 1024 * 1024; // 2 MB
    private const int MaxEmailLength = 254;

    public ProfileService(
        CdnsDbContext db,
        ICurrentUser currentUser,
        IPasswordHasher hasher,
        IProfileImageStorage storage,
        IMemoryCache cache,
        IHttpContextAccessor http,
        IMemberActivityLogger activity)
    {
        _db = db;
        _currentUser = currentUser;
        _hasher = hasher;
        _storage = storage;
        _cache = cache;
        _http = http;
        _activity = activity;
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
            (int)mu.MemberType);
    }

    public async Task<ChangePasswordResult> ChangePasswordAsync(string currentPassword, string newPassword, CancellationToken ct = default)
    {
        var mu = await LoadMemberUserAsync(ct);
        var cacheKey = AuthCacheKeys.WrongAttempts(mu.UserName);

        // Respect the login lockout: an active lock (within the window) rejects
        // generically; an expired one auto-clears, exactly like LoginService.
        if (mu.IsWrongAttempt)
        {
            if ((mu.LastLoginAttemptDateTime ?? DateTimeOffset.MinValue).AddMinutes(LockoutMinutes) < DateTimeOffset.UtcNow)
            {
                mu.IsWrongAttempt = false;
                await _db.SaveChangesAsync(ct);
                _cache.Remove(cacheKey);
            }
            else
            {
                // Lock still holds → reject distinctly (the current session is unaffected).
                return new ChangePasswordResult.AccountLocked();
            }
        }

        if (!_hasher.Verify(currentPassword, mu.Password, mu.PasswordSalt))
        {
            // Count toward the SAME failed-attempt lockout as login.
            if (!_cache.TryGetValue<(int Count, DateTimeOffset ExpiresAt)>(cacheKey, out var entry))
                entry = (0, DateTimeOffset.UtcNow.AddMinutes(LockoutMinutes));

            var newCount = entry.Count + 1;
            _cache.Set(cacheKey, (newCount, entry.ExpiresAt), new MemoryCacheEntryOptions
            {
                AbsoluteExpiration = entry.ExpiresAt,
            });

            if (newCount >= MaxFailedAttempts)
            {
                mu.IsWrongAttempt = true;
                mu.LastLoginAttemptDateTime = DateTimeOffset.UtcNow;
                await _db.SaveChangesAsync(ct);
                // The attempt that trips the lock reports it distinctly.
                return new ChangePasswordResult.AccountLocked();
            }

            return new ChangePasswordResult.IncorrectCurrentPassword();
        }

        if (currentPassword == newPassword)
            return new ChangePasswordResult.SameAsCurrent();

        if (!PasswordPolicy.IsValid(newPassword))
            return new ChangePasswordResult.WeakPassword();

        var (hash, salt) = _hasher.HashNewPassword(newPassword);
        mu.Password = hash;
        mu.PasswordSalt = salt;
        mu.IsWrongAttempt = false;
        _cache.Remove(cacheKey);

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
