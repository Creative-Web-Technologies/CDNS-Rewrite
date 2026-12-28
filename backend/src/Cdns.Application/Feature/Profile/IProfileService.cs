namespace Cdns.Application.Feature.Profile;

/// <summary>
/// The current member's account settings: profile details, password, the
/// notification email, and the profile photo. Portal-neutral and scoped to the
/// authenticated member via <c>ICurrentUser</c>.
/// </summary>
public interface IProfileService
{
    Task<ProfileDto> GetProfileAsync(CancellationToken ct = default);

    /// <summary>Changes the member's own name, mobile and designation, with the same rules as signup.</summary>
    Task<UpdateDetailsResult> UpdateDetailsAsync(UpdateDetailsRequest request, CancellationToken ct = default);

    Task<ChangePasswordResult> ChangePasswordAsync(string currentPassword, string newPassword, CancellationToken ct = default);

    /// <summary>Sets the notification email; a null/blank value clears it (falls back to the account email).</summary>
    Task<ChangeNotificationEmailResult> ChangeNotificationEmailAsync(string? email, CancellationToken ct = default);

    /// <summary>First step of turning the sign-in code on: checks the password and emails a code. Changes no setting.</summary>
    Task<SendLoginOtpSetupCodeResult> SendLoginOtpSetupCodeAsync(string currentPassword, CancellationToken ct = default);

    /// <summary>Second step: turns the sign-in code on, only when the emailed code is right.</summary>
    Task<EnableLoginOtpResult> EnableLoginOtpAsync(string? code, CancellationToken ct = default);

    Task<DisableLoginOtpResult> DisableLoginOtpAsync(string currentPassword, CancellationToken ct = default);

    Task<UploadPhotoResult> UploadPhotoAsync(byte[] content, CancellationToken ct = default);

    Task DeletePhotoAsync(CancellationToken ct = default);

    /// <summary>The current member's photo, or <c>null</c> when there is none to serve.</summary>
    Task<ProfilePhoto?> GetPhotoAsync(CancellationToken ct = default);
}
