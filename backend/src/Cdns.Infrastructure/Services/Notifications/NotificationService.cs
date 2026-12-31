using Cdns.Application.Feature.Notifications;
using Cdns.Application.Interfaces;
using Cdns.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Cdns.Infrastructure.Services.Notifications;

/// <summary>
/// Reads and updates the current member's notifications. Ordering matches the
/// legacy "recent" list (NotificationDateTime DESC, then unread first).
/// </summary>
public sealed class NotificationService : INotificationService
{
    private readonly CdnsDbContext _db;
    private readonly ICurrentUser _currentUser;
    private readonly IBusinessClock _clock;

    public NotificationService(CdnsDbContext db, ICurrentUser currentUser, IBusinessClock clock)
    {
        _db = db;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task<NotificationListResult> GetNotificationsAsync(int page, int pageSize, CancellationToken ct = default)
    {
        if (page < 1) page = 1;
        if (pageSize < 1) pageSize = 20;
        if (pageSize > 50) pageSize = 50;

        var memberId = _currentUser.MemberId;
        var baseQuery = _db.MemberNotifications.Where(n => n.MemberId == memberId && !n.IsDeleted);

        var total = await baseQuery.CountAsync(ct);
        var unread = await baseQuery.CountAsync(n => !n.IsSeen, ct);

        var items = await baseQuery
            .OrderByDescending(n => n.NotificationDateTime)
            .ThenBy(n => n.IsSeen) // false (unread) sorts before true
            .ThenByDescending(n => n.MemberNotificationId)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(n => new NotificationListItem(
                n.MemberNotificationId,
                n.Title,
                n.Message,
                n.NotificationDateTime,
                n.IsSeen,
                n.SeenDateTime,
                (int)n.NotificationType))
            .ToListAsync(ct);

        return new NotificationListResult(items, total, unread);
    }

    public async Task<int> MarkAllReadAsync(CancellationToken ct = default)
    {
        var memberId = _currentUser.MemberId;

        // Intentional deviation from legacy: legacy re-stamps SeenDateTime on EVERY
        // row; we only touch currently-unseen rows, preserving the original
        // SeenDateTime of notifications the member already read.
        var unseen = await _db.MemberNotifications
            .Where(n => n.MemberId == memberId && !n.IsDeleted && !n.IsSeen)
            .ToListAsync(ct);

        if (unseen.Count > 0)
        {
            var now = _clock.Now();
            foreach (var n in unseen)
            {
                n.IsSeen = true;
                n.SeenDateTime = now;
            }
            await _db.SaveChangesAsync(ct);
        }

        return 0;
    }
}
