namespace Cdns.Application.Feature.Profile;

// ── Output DTOs ──────────────────────────────────────────────────────────────

/// <summary>The current member's settings-page profile.</summary>
public sealed record ProfileDto(
    long MemberId,
    string? FirstName,
    string? LastName,
    string FullName,
    string UserName,
    string? Email,
    string? Mobile,
    string? Nic,
    string? Designation,
    string? NotificationEmail,
    string EffectiveNotificationEmail,
    bool HasProfileImage,
    int MemberType);

/// <summary>A profile image ready to stream to the authenticated owner.</summary>
public sealed record ProfilePhoto(byte[] Content, string ContentType);

// ── Result unions ────────────────────────────────────────────────────────────

public abstract record ChangePasswordResult
{
    public sealed record Success : ChangePasswordResult;
    public sealed record IncorrectCurrentPassword : ChangePasswordResult;
    public sealed record SameAsCurrent : ChangePasswordResult;
    public sealed record WeakPassword : ChangePasswordResult;

    /// <summary>
    /// Too many wrong current-password attempts: the account is locked for the
    /// same window as login. Returned both on the attempt that trips the lock
    /// and on every attempt while it holds.
    /// </summary>
    public sealed record AccountLocked : ChangePasswordResult;
}

public abstract record ChangeNotificationEmailResult
{
    public sealed record Success(string? NotificationEmail, string EffectiveNotificationEmail) : ChangeNotificationEmailResult;
    public sealed record InvalidEmail : ChangeNotificationEmailResult;
}

public abstract record UploadPhotoResult
{
    public sealed record Success : UploadPhotoResult;
    public sealed record InvalidImage : UploadPhotoResult;
    public sealed record ImageTooLarge : UploadPhotoResult;
}
