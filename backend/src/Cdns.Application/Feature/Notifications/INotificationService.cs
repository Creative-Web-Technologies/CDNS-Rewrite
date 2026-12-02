namespace Cdns.Application.Feature.Notifications;

/// <summary>
/// The authenticated member's notifications. Portal-neutral: every query is
/// scoped to the current member via <c>ICurrentUser</c>, so the same service
/// serves the member and (later) the master portal.
/// </summary>
public interface INotificationService
{
    /// <summary>
    /// One server-side page of the member's non-deleted notifications, newest
    /// first and unread-before-read within equal timestamps. <paramref name="page"/>
    /// is clamped to >= 1 and <paramref name="pageSize"/> to 1..50.
    /// </summary>
    Task<NotificationListResult> GetNotificationsAsync(int page, int pageSize, CancellationToken ct = default);

    /// <summary>
    /// Marks all of the member's currently-unseen notifications as seen and
    /// returns the resulting unread count (always 0).
    /// </summary>
    Task<int> MarkAllReadAsync(CancellationToken ct = default);
}
