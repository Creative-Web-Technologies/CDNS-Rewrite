using Cdns.Domain.Entities.MemberSignupTables;
using Cdns.Domain.Enums;
using Cdns.Infrastructure.Services.Notifications;

namespace Cdns.Infrastructure.Tests;

public class NotificationServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 30, 8, 0, 0, TimeSpan.Zero);

    private static MemberNotification Notif(long id, long memberId, DateTimeOffset when, bool seen,
        bool deleted = false, DateTimeOffset? seenAt = null, NotificationType type = NotificationType.Info) => new()
    {
        MemberNotificationId = id,
        MemberId = memberId,
        Title = $"N{id}",
        Message = "m",
        NotificationDateTime = when,
        IsSeen = seen,
        SeenDateTime = seenAt,
        IsDeleted = deleted,
        NotificationType = type,
    };

    private static NotificationService NewService(Cdns.Infrastructure.Persistence.CdnsDbContext db, long memberId)
        => new(db, new FakeCurrentUser(memberId), new FakeBusinessClock(Now));

    // MemberNotification has a global query filter on Member.IsDeleted, so the
    // owning Member rows must exist for notifications to be visible.
    private static void SeedMembers(Cdns.Infrastructure.Persistence.CdnsDbContext db, params long[] ids)
    {
        foreach (var id in ids)
            db.Members.Add(new Member { MemberId = id, FirstName = "M", LastName = id.ToString(), Email = $"m{id}@x.lk" });
    }

    [Fact]
    public async Task GetNotifications_NewestFirst_UnreadBeforeRead_ExcludesDeletedAndOtherMembers()
    {
        await using var db = TestHelpers.CreateDb(nameof(GetNotifications_NewestFirst_UnreadBeforeRead_ExcludesDeletedAndOtherMembers));
        SeedMembers(db, 1, 2);
        db.MemberNotifications.AddRange(
            Notif(1, 1, Now.AddHours(-2), seen: true),
            Notif(2, 1, Now.AddHours(-1), seen: true),
            Notif(3, 1, Now.AddHours(-1), seen: false), // same time as #2 but unread → first
            Notif(4, 1, Now, seen: false, deleted: true), // deleted → excluded
            Notif(5, 2, Now, seen: false)); // other member → excluded
        await db.SaveChangesAsync();

        var result = await NewService(db, 1).GetNotificationsAsync(1, 20);

        Assert.Equal(3, result.TotalCount);
        Assert.Equal(1, result.UnreadCount);
        Assert.Equal(new long[] { 3, 2, 1 }, result.Items.Select(i => i.Id).ToArray());
    }

    [Fact]
    public async Task GetNotifications_ClampsPaging()
    {
        await using var db = TestHelpers.CreateDb(nameof(GetNotifications_ClampsPaging));
        SeedMembers(db, 1);
        for (var i = 1; i <= 60; i++)
            db.MemberNotifications.Add(Notif(i, 1, Now.AddMinutes(-i), seen: false));
        await db.SaveChangesAsync();

        // page < 1 clamps to 1; pageSize > 50 clamps to 50.
        var result = await NewService(db, 1).GetNotificationsAsync(0, 999);

        Assert.Equal(60, result.TotalCount);
        Assert.Equal(50, result.Items.Count);
    }

    [Fact]
    public async Task MarkAllRead_MarksOnlyUnseen_PreservesExistingSeenDateTime()
    {
        await using var db = TestHelpers.CreateDb(nameof(MarkAllRead_MarksOnlyUnseen_PreservesExistingSeenDateTime));
        SeedMembers(db, 1, 2);
        var originalSeenAt = Now.AddDays(-3);
        db.MemberNotifications.AddRange(
            Notif(1, 1, Now.AddHours(-2), seen: true, seenAt: originalSeenAt),
            Notif(2, 1, Now.AddHours(-1), seen: false),
            Notif(3, 2, Now, seen: false)); // other member untouched
        await db.SaveChangesAsync();

        var remaining = await NewService(db, 1).MarkAllReadAsync();

        Assert.Equal(0, remaining);
        var all = db.MemberNotifications.ToList();
        Assert.Equal(originalSeenAt, all.Single(n => n.MemberNotificationId == 1).SeenDateTime); // untouched
        var marked = all.Single(n => n.MemberNotificationId == 2);
        Assert.True(marked.IsSeen);
        Assert.Equal(Now, marked.SeenDateTime);
        Assert.False(all.Single(n => n.MemberNotificationId == 3).IsSeen); // other member
    }
}
