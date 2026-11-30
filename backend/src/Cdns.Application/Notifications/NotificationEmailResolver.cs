namespace Cdns.Application.Notifications;

/// <summary>
/// The single source of truth for which address a member's notification emails
/// should go to: the explicit notification email, else the account email, else
/// the login username (which is an email in this system).
/// </summary>
/// <remarks>
/// This resolves the *effective* notification address shown on the settings page
/// and is intended for future notification-email senders. It deliberately does
/// NOT govern password-reset mail, which stays on the account email.
/// </remarks>
public static class NotificationEmailResolver
{
    public static string Resolve(string? notificationEmail, string? accountEmail, string userName)
    {
        if (!string.IsNullOrWhiteSpace(notificationEmail)) return notificationEmail.Trim();
        if (!string.IsNullOrWhiteSpace(accountEmail)) return accountEmail.Trim();
        return userName;
    }
}
