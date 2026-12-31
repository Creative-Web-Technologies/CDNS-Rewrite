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
    int MemberType,
    bool LoginOtpEnabled,
    string LoginOtpEmail,
    bool AutoCompleteEnabled);

/// <summary>A profile image ready to stream to the authenticated owner.</summary>
public sealed record ProfilePhoto(byte[] Content, string ContentType);

/// <summary>
/// The details people may change themselves. It has no member id, email, user name or NIC on
/// purpose: the account comes from the session, and the rest is read-only.
/// </summary>
public sealed record UpdateDetailsRequest(string? FirstName, string? LastName, string? Mobile, string? Designation);

// ── Result unions ────────────────────────────────────────────────────────────

public abstract record UpdateDetailsResult
{
    /// <summary>The details as saved (trimmed).</summary>
    public sealed record Success(
        string FirstName, string LastName, string FullName, string Mobile, string Designation) : UpdateDetailsResult;
    public sealed record ValidationError(string Code, string Field) : UpdateDetailsResult;
}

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

public abstract record SendLoginOtpSetupCodeResult
{
    /// <summary>SentRecently: no new email was sent, the earlier code still works.</summary>
    public sealed record Sent(bool SentRecently, int ResendAfterSeconds) : SendLoginOtpSetupCodeResult;
    public sealed record AlreadyOn : SendLoginOtpSetupCodeResult;
    public sealed record IncorrectCurrentPassword : SendLoginOtpSetupCodeResult;
    public sealed record AccountLocked : SendLoginOtpSetupCodeResult;
    public sealed record TooSoon(int RetryAfterSeconds) : SendLoginOtpSetupCodeResult;
    public sealed record EmailNotSent : SendLoginOtpSetupCodeResult;
}

public abstract record EnableLoginOtpResult
{
    public sealed record Success : EnableLoginOtpResult;
    public sealed record InvalidCode : EnableLoginOtpResult;
    public sealed record CodeExpired : EnableLoginOtpResult;
}

public abstract record DisableLoginOtpResult
{
    public sealed record Success : DisableLoginOtpResult;
    public sealed record IncorrectCurrentPassword : DisableLoginOtpResult;
    public sealed record AccountLocked : DisableLoginOtpResult;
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
