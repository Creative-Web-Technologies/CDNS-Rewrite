using Cdns.Domain.Entities.Company;
using Cdns.Domain.Entities.CompanySubscriptionManagement;
using Cdns.Domain.Entities.MemberSignupTables;
using Cdns.Domain.Enums;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Services.Notifications;
using Cdns.Infrastructure.Services.Subscriptions;

namespace Cdns.Infrastructure.Tests;

/// <summary>
/// Rows that tie on every other sort key come back in id order, so paging through a list shows
/// each row once. Each case reads every page of twelve tied rows.
/// </summary>
public class PagedListOrderTests
{
    [Theory, MemberData(nameof(TiedRows.Lists), MemberType = typeof(TiedRows))]
    public async Task TiedRows_ComeBackInIdOrder(string list)
    {
        await using var db = TestHelpers.CreateDb($"{nameof(PagedListOrderTests)}-{list}");
        await TiedRows.AssertIdOrderAsync(db, list);
    }
}

/// <summary>The same check on PostgreSQL, where tied rows have no fixed order.</summary>
[Collection(ClaimPostgresCollection.Name)]
public class PagedListOrderPostgresTests
{
    [ClaimPostgresTheory, MemberData(nameof(TiedRows.Lists), MemberType = typeof(TiedRows))]
    public async Task TiedRows_ComeBackInIdOrder(string list)
    {
        await using var db = ClaimPgDatabase.OpenFresh(ClaimPgDatabase.ConnectionString());
        await TiedRows.AssertIdOrderAsync(db, list);
    }
}

internal static class TiedRows
{
    private const long MemberId = 1;
    private const long MasterId = 10;
    private const int CompanyId = 1;
    private const int PageSize = 5;
    private const int Pending = (int)SubscriptionRequestStatusEnum.Pending;

    // Not in id order, so an unsorted read cannot pass by luck.
    private static readonly long[] InsertOrder = [7, 3, 12, 1, 9, 5, 11, 2, 8, 4, 10, 6];
    private static readonly DateTimeOffset At = new(2026, 12, 10, 4, 0, 0, TimeSpan.Zero);

    public static TheoryData<string> Lists =>
        ["master subscriptions", "master requests", "member requests", "notifications"];

    public static async Task AssertIdOrderAsync(CdnsDbContext db, string list)
    {
        var clock = new FakeBusinessClock(At);
        var keys = TestHelpers.TestKeys();
        Seed(db, clock);

        var member = new FakeCurrentUser(MemberId);
        var master = new FakeMasterUser(MasterId);
        Func<int, Task<IEnumerable<long>>> readPage = list switch
        {
            "master subscriptions" => async page =>
                (await new MasterSubscriptionService(db, master, clock, TestHelpers.AccessService(db, clock, keys))
                    .GetSubscriptionsAsync(null, null, null, null, null, null, page, PageSize))
                .Items.Select(r => r.MemberSubscriptionId),
            "master requests" => async page =>
                (await new MasterSubscriptionRequestService(db, master, clock, keys)
                    .GetRequestsAsync(Pending, null, null, null, null, null, page, PageSize))
                .Items.Select(r => r.SubscriptionRequestId),
            "member requests" => async page =>
                (await new MemberSubscriptionRequestService(db, member).GetRequestsAsync(Pending, null, page, PageSize))
                .Items.Select(r => r.SubscriptionRequestId),
            "notifications" => async page =>
                (await new NotificationService(db, member, clock).GetNotificationsAsync(page, PageSize))
                .Items.Select(r => r.Id),
            _ => throw new ArgumentOutOfRangeException(nameof(list), list, null),
        };

        var ids = new List<long>();
        for (var page = 1; page <= 3; page++) ids.AddRange(await readPage(page));

        // The subscription list goes from the first to expire; the others go newest first.
        var expected = Enumerable.Range(1, InsertOrder.Length).Select(i => (long)i);
        Assert.Equal(list == "master subscriptions" ? expected : expected.Reverse(), ids);

        void Seed(CdnsDbContext d, FakeBusinessClock c)
        {
            ClaimSeed.Company(d, CompanyId, "Acme", "111111111");
            ClaimSeed.Member(d, MemberId, "Alice", "A", "alice@test.cdns", MemberType.Member);
            ClaimSeed.Member(d, MasterId, "Mara", "M", "mara@test.cdns", MemberType.CompanyMasterMember);
            d.CompanyMemberMappings.Add(new CompanyMemberMapping { MemberId = MasterId, CompanyId = CompanyId });
            d.SaveChanges();

            foreach (var id in InsertOrder)
            {
                if (list == "master subscriptions")
                    ClaimSeed.Membership(d, keys, c, id, MemberId, CompanyId, (int)SubscriptionTypeEnum.Declarant, MasterId);
                else if (list == "notifications")
                    d.MemberNotifications.Add(new MemberNotification
                    {
                        MemberNotificationId = id, MemberId = MemberId, Title = $"N{id}", Message = "m",
                        NotificationDateTime = At, NotificationType = NotificationType.Info,
                    });
                else
                    d.SubscriptionRequests.Add(new SubscriptionRequest
                    {
                        SubscriptionRequestId = id, MemberId = MemberId, CompanyId = CompanyId,
                        SubscriptionRequestStatusEnum = Pending, RequestedDateTime = At,
                        GlobalIdentity = Guid.NewGuid(), IsDeleted = false,
                    });
                d.SaveChanges(); // one at a time, to keep this order in the table
            }
        }
    }
}
