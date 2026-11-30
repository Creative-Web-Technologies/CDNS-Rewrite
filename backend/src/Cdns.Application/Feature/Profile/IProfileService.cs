namespace Cdns.Application.Feature.Profile;

/// <summary>
/// The current member's account settings: profile details, password, the
/// notification email, and the profile photo. Portal-neutral and scoped to the
/// authenticated member via <c>ICurrentUser</c>.
/// </summary>
public interface IProfileService
{
    Task<ProfileDto> GetProfileAsync(CancellationToken ct = default);

    Task<ChangePasswordResult> ChangePasswordAsync(string currentPassword, string newPassword, CancellationToken ct = default);

    /// <summary>Sets the notification email; a null/blank value clears it (falls back to the account email).</summary>
    Task<ChangeNotificationEmailResult> ChangeNotificationEmailAsync(string? email, CancellationToken ct = default);

    Task<UploadPhotoResult> UploadPhotoAsync(byte[] content, CancellationToken ct = default);

    Task DeletePhotoAsync(CancellationToken ct = default);

    /// <summary>The current member's photo, or <c>null</c> when there is none to serve.</summary>
    Task<ProfilePhoto?> GetPhotoAsync(CancellationToken ct = default);
}
