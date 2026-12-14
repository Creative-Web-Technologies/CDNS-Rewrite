using Cdns.Application.Feature.Dashboard;
using Cdns.Application.Feature.Subscriptions;
using Cdns.Application.Interfaces;
using Cdns.Domain.Entities.Company;
using Cdns.Domain.Entities.CompanySubscriptionManagement;
using Cdns.Domain.Entities.CusdecTables;
using Cdns.Domain.Enums;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Services.Dashboard;

namespace Cdns.Infrastructure.Tests;

/// <summary>
/// Member "Performance annually" counts (MemberDashboardService.MonthlyCompleted),
/// plus a check that the Master (company) dashboard still counts exits.
/// Database provider: InMemory (no Postgres connection).
/// </summary>
public class MemberMonthlyCompletionTests
{
    private const long Me = 1L;
    private const long Other = 2L;
    private const string Tin = "123456789";

    private static readonly DateTimeOffset Now2026 = new(2026, 6, 15, 6, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Now2027 = new(2027, 1, 5, 6, 0, 0, TimeSpan.Zero);

    private sealed class StubAccess(IReadOnlyList<MemberSubscription> usable) : ISubscriptionAccessService
    {
        public Task<SubscriptionAccessResult> CheckAsync(
            long memberSubscriptionId, long callerMemberId, CancellationToken ct = default)
            => Task.FromResult(SubscriptionAccessResult.Fail(SubscriptionAccessCode.NotFound));

        public Task<List<MemberSubscription>> GetUsableAsync(
            IQueryable<MemberSubscription> scopedSource, DateTimeOffset today, CancellationToken ct = default)
            => Task.FromResult(usable.ToList());
    }

    private static CdnsDbContext NewDb() =>
        TestHelpers.CreateDb($"member-monthly-{Guid.NewGuid()}");

    private static MemberDashboardService MemberService(
        CdnsDbContext db, DateTimeOffset now, IReadOnlyList<MemberSubscription>? usable = null) =>
        new(db, new FakeCurrentUser(Me), new FakeBusinessClock(now), new StubAccess(usable ?? []));

    private static async Task<IReadOnlyList<MonthlyCompletedPoint>> MemberMonthly(
        CdnsDbContext db, DateTimeOffset now, IReadOnlyList<MemberSubscription>? usable = null)
    {
        var summary = await MemberService(db, now, usable).GetSummaryAsync();
        return summary.MonthlyCompleted;
    }

    private static int Count(IReadOnlyList<MonthlyCompletedPoint> months, int month) =>
        months.Single(m => m.Month == month).Count;

    /// <summary>A CusDec with optional member completion and disclaim fields.</summary>
    private static void AddCusDec(
        CdnsDbContext db,
        long id,
        long? declarantCompletedBy = null,
        DateTime? declarantCompletedAt = null,
        long? declarantDisclaimedBy = null,
        long? consigneeCompletedBy = null,
        DateTime? consigneeCompletedAt = null)
    {
        db.CusDecs.Add(new CusDec
        {
            CusDecId = id,
            CusDecNumber = $"CD-{id}",
            GlobalIdentity = Guid.NewGuid(),
            CusDecExternalSystemNumber = id,
            DeclarantCompletedById = declarantCompletedBy,
            DeclarantCompletedDateTime = declarantCompletedAt,
            DeclarantDisclaimedById = declarantDisclaimedBy,
            ConsigneeCompletedById = consigneeCompletedBy,
            ConsigneeCompletedDateTime = consigneeCompletedAt,
        });
    }

    private static DateTime Utc(int y, int m, int d, int h = 0) =>
        new(y, m, d, h, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task My_completion_is_counted_in_its_month()
    {
        using var db = NewDb();
        AddCusDec(db, 1, declarantCompletedBy: Me, declarantCompletedAt: Utc(2026, 3, 10, 10));
        await db.SaveChangesAsync();

        var months = await MemberMonthly(db, Now2026);

        Assert.Equal(12, months.Count);
        Assert.Equal(1, Count(months, 3));
        Assert.Equal(1, months.Sum(m => m.Count));
    }

    [Fact]
    public async Task Another_members_completion_is_excluded()
    {
        using var db = NewDb();
        AddCusDec(db, 2, declarantCompletedBy: Other, declarantCompletedAt: Utc(2026, 3, 10, 10));
        AddCusDec(db, 3, consigneeCompletedBy: Other, consigneeCompletedAt: Utc(2026, 4, 10, 10));
        await db.SaveChangesAsync();

        var months = await MemberMonthly(db, Now2026);

        Assert.Equal(0, months.Sum(m => m.Count));
    }

    [Fact]
    public async Task Both_sides_completed_by_me_count_once_at_the_earliest()
    {
        using var db = NewDb();
        AddCusDec(db, 4,
            declarantCompletedBy: Me, declarantCompletedAt: Utc(2026, 3, 5),
            consigneeCompletedBy: Me, consigneeCompletedAt: Utc(2026, 2, 10));
        await db.SaveChangesAsync();

        var months = await MemberMonthly(db, Now2026);

        Assert.Equal(1, months.Sum(m => m.Count));
        Assert.Equal(1, Count(months, 2));
        Assert.Equal(0, Count(months, 3));
    }

    [Fact]
    public async Task Other_members_side_is_ignored_when_I_completed_the_opposite_side()
    {
        using var db = NewDb();
        AddCusDec(db, 5,
            declarantCompletedBy: Me, declarantCompletedAt: Utc(2026, 4, 1),
            consigneeCompletedBy: Other, consigneeCompletedAt: Utc(2026, 2, 1));
        await db.SaveChangesAsync();

        var months = await MemberMonthly(db, Now2026);

        Assert.Equal(1, Count(months, 4));
        Assert.Equal(0, Count(months, 2));
        Assert.Equal(1, months.Sum(m => m.Count));
    }

    [Fact]
    public async Task Disclaimed_side_is_ignored_but_my_other_side_still_counts()
    {
        using var db = NewDb();
        AddCusDec(db, 6,
            declarantCompletedBy: Me, declarantCompletedAt: Utc(2026, 3, 1),
            declarantDisclaimedBy: Me,
            consigneeCompletedBy: Me, consigneeCompletedAt: Utc(2026, 3, 2));
        await db.SaveChangesAsync();

        var months = await MemberMonthly(db, Now2026);

        Assert.Equal(1, months.Sum(m => m.Count));
        Assert.Equal(1, Count(months, 3));
    }

    [Fact]
    public async Task Reopened_completion_is_excluded()
    {
        using var db = NewDb();
        // Reopen clears both the id and the date on the side.
        AddCusDec(db, 7, declarantCompletedBy: null, declarantCompletedAt: null);
        await db.SaveChangesAsync();

        var months = await MemberMonthly(db, Now2026);

        Assert.Equal(0, months.Sum(m => m.Count));
    }

    [Fact]
    public async Task Previous_year_completion_is_excluded()
    {
        using var db = NewDb();
        AddCusDec(db, 8, declarantCompletedBy: Me, declarantCompletedAt: Utc(2025, 12, 20));
        await db.SaveChangesAsync();

        var months = await MemberMonthly(db, Now2026);

        Assert.Equal(0, months.Sum(m => m.Count));
    }

    [Fact]
    public async Task One_side_in_December_and_other_side_in_January_counts_only_in_December()
    {
        using var db = NewDb();
        // Earliest completion by me is 20 Dec 2025 (previous year); the January 2026
        // completion on the other side must not count the CusDec again in 2026.
        AddCusDec(db, 11,
            declarantCompletedBy: Me, declarantCompletedAt: Utc(2025, 12, 20, 10),
            consigneeCompletedBy: Me, consigneeCompletedAt: Utc(2026, 1, 10, 10));
        await db.SaveChangesAsync();

        var months2026 = await MemberMonthly(db, Now2026);
        var months2025 = await MemberMonthly(db, new DateTimeOffset(2025, 6, 15, 6, 0, 0, TimeSpan.Zero));

        Assert.All(months2026, m => Assert.Equal(0, m.Count));
        Assert.Equal(1, Count(months2025, 12));
        Assert.Equal(1, months2025.Sum(m => m.Count));
    }

    [Fact]
    public async Task Utc_31_Dec_20h_counts_in_January_for_Colombo_year_2027()
    {
        using var db = NewDb();
        AddCusDec(db, 9, declarantCompletedBy: Me, declarantCompletedAt: Utc(2026, 12, 31, 20));
        await db.SaveChangesAsync();

        var months = await MemberMonthly(db, Now2027);

        Assert.Equal(1, Count(months, 1));
        Assert.Equal(0, Count(months, 12));
    }

    [Fact]
    public async Task Completion_counts_even_when_the_subscription_has_expired()
    {
        using var db = NewDb();
        db.MemberSubscriptions.Add(new MemberSubscription
        {
            MemberSubscriptionId = 900,
            MemberId = Me,
            CompanyId = 10,
            SubscriptionTypeEnum = (int)SubscriptionType.Declarant,
            MemberSubscriptionStatusEnum = (int)MemberSubscriptionStatusEnum.Activate,
            StartDate = new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero),
            ExpiryDate = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            PaidAmount = 0m,
            SubscriptionName = "Expired",
            NoOfActiveDuration = 1,
            SubscriptionRequestId = 0,
            SubscriptionId = 0,
        });
        AddCusDec(db, 10, declarantCompletedBy: Me, declarantCompletedAt: Utc(2026, 5, 10));
        await db.SaveChangesAsync();

        // No usable subscriptions passed in: the member query does not depend on them.
        var months = await MemberMonthly(db, Now2026, usable: []);

        Assert.Equal(1, Count(months, 5));
    }

    [Fact]
    public async Task Master_dashboard_still_counts_exits_not_member_completions()
    {
        using var db = NewDb();

        // Company + declarant TIN for the Master's visible set.
        db.Companies.Add(new Company { CompanyId = 10, CompanyName = "Co", TinNumber = Tin });
        db.CompanyMemberMappings.Add(new CompanyMemberMapping
        {
            CompanyMemberMappingId = 10_001, CompanyId = 10, MemberId = Me, IsDeleted = false,
        });
        db.CusDecs.Add(new CusDec
        {
            CusDecId = 20,
            CusDecNumber = "CD-20",
            DeclarantTinNumber = Tin,
            GlobalIdentity = Guid.NewGuid(),
            CusDecExternalSystemNumber = 20,
        });
        // A CDNS exit in February, with no member completion at all.
        db.CusDecStatuses.Add(new CusDecStatus
        {
            CusDecStatusId = 2000,
            CusDecId = 20,
            Status = "Totally exited",
            StatusDateTime = Utc(2026, 2, 10),
            TableName = "normal",
            CusDecStatusNumber = 1,
        });
        await db.SaveChangesAsync();

        var usable = new List<MemberSubscription>
        {
            new()
            {
                MemberSubscriptionId = 1000,
                MemberId = Me,
                CompanyId = 10,
                SubscriptionTypeEnum = (int)SubscriptionType.Declarant,
                MemberSubscriptionStatusEnum = (int)MemberSubscriptionStatusEnum.Activate,
                StartDate = new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero),
                ExpiryDate = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero),
                PaidAmount = 0m,
                SubscriptionName = "Test",
                NoOfActiveDuration = 1,
                SubscriptionRequestId = 0,
                SubscriptionId = 0,
                Company = new Company { CompanyId = 10, CompanyName = "Co", TinNumber = Tin },
            },
        };

        var master = new CompanyDashboardService(
            db, new FakeMasterUser(Me), new FakeBusinessClock(Now2026), new StubAccess(usable));
        var masterSummary = await master.GetSummaryAsync();

        // Master: the exit is counted in February (unchanged rule).
        Assert.Equal(1, Count(masterSummary.MonthlyCompleted, 2));

        // Member: the same CusDec was never completed by this member, so nothing counts.
        var memberMonths = await MemberMonthly(db, Now2026);
        Assert.Equal(0, memberMonths.Sum(m => m.Count));
    }
}
