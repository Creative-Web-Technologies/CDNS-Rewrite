using Cdns.Application.Feature.Dashboard;
using Cdns.Application.Feature.Subscriptions;
using Cdns.Application.Interfaces;
using Cdns.Domain.Entities.Company;
using Cdns.Domain.Entities.CompanySubscriptionManagement;
using Cdns.Domain.Entities.CusdecTables;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Services.Dashboard;
using Microsoft.EntityFrameworkCore;
using Xunit.Abstractions;

namespace Cdns.Infrastructure.Tests;

/// <summary>
/// Master "Weekly comparison" (Completed): the same completion rules as the Master
/// "Performance annually" card (CompanyCompletionQuery), bucketed into the four 7-day
/// Colombo windows. Database provider: InMemory, plus an Npgsql translation test that
/// never opens a connection.
/// </summary>
public class CompanyWeeklyCompletionTests(ITestOutputHelper output)
{
    private const long Master = 1L;
    private const long MemberA = 2L;
    private const long MemberB = 3L;
    private const long RemovedMember = 4L;
    private const int CompanyA = 10;
    private const int CompanyB = 20;
    private const int OtherCompany = 99;

    // 15 Jun 2026 11:30 Colombo → windows (oldest first): 19 May–25 May, 26 May–1 Jun,
    // 2 Jun–8 Jun, 9 Jun–15 Jun.
    private static readonly DateTimeOffset Now2026 = new(2026, 6, 15, 6, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today2026 = new(2026, 6, 15);

    // 5 Jan 2027 11:30 Colombo → windows 9–15 Dec, 16–22 Dec, 23–29 Dec, 30 Dec–5 Jan.
    private static readonly DateTimeOffset Now2027 = new(2027, 1, 5, 6, 0, 0, TimeSpan.Zero);

    private static readonly DateOnly Win1 = new(2026, 5, 19);
    private static readonly DateOnly Win3 = new(2026, 6, 2);
    private static readonly DateOnly Win4 = new(2026, 6, 9);

    private sealed class StubAccess : ISubscriptionAccessService
    {
        public Task<SubscriptionAccessResult> CheckAsync(
            long memberSubscriptionId, long callerMemberId, CancellationToken ct = default)
            => Task.FromResult(SubscriptionAccessResult.Fail(SubscriptionAccessCode.NotFound));

        public Task<List<MemberSubscription>> GetUsableAsync(
            IQueryable<MemberSubscription> scopedSource, DateTimeOffset today, CancellationToken ct = default)
            => Task.FromResult(new List<MemberSubscription>());

        public Task<List<MemberSubscription>> GetExpiredUsableAsync(
            IQueryable<MemberSubscription> scopedSource, DateTimeOffset today, CancellationToken ct = default)
            => Task.FromResult(new List<MemberSubscription>());
    }

    private static CdnsDbContext NewDb()
    {
        var db = TestHelpers.CreateDb($"company-weekly-{Guid.NewGuid()}");
        db.Companies.Add(new Company { CompanyId = CompanyA, CompanyName = "A", TinNumber = "111111111" });
        db.Companies.Add(new Company { CompanyId = CompanyB, CompanyName = "B", TinNumber = "222222222" });
        db.Companies.Add(new Company { CompanyId = OtherCompany, CompanyName = "X", TinNumber = "999999999" });
        db.CompanyMemberMappings.Add(new CompanyMemberMapping
        {
            CompanyMemberMappingId = 1, CompanyId = CompanyA, MemberId = Master, IsDeleted = false,
        });
        db.CompanyMemberMappings.Add(new CompanyMemberMapping
        {
            CompanyMemberMappingId = 2, CompanyId = CompanyB, MemberId = Master, IsDeleted = false,
        });
        // Removed from company A: the mapping is soft-deleted.
        db.CompanyMemberMappings.Add(new CompanyMemberMapping
        {
            CompanyMemberMappingId = 3, CompanyId = CompanyA, MemberId = RemovedMember, IsDeleted = true,
        });
        return db;
    }

    private static DateTime Utc(int y, int m, int d, int h = 0, int min = 0) =>
        new(y, m, d, h, min, 0, DateTimeKind.Utc);

    private static void AddCusDec(
        CdnsDbContext db,
        long id,
        int? declarantCompanyId = null,
        int? consigneeCompanyId = null,
        long? declarantCompletedBy = null,
        DateTime? declarantCompletedAt = null,
        long? declarantDisclaimedBy = null,
        long? consigneeCompletedBy = null,
        DateTime? consigneeCompletedAt = null,
        long? consigneeDisclaimedBy = null)
    {
        db.CusDecs.Add(new CusDec
        {
            CusDecId = id,
            CusDecNumber = $"CD-{id}",
            GlobalIdentity = Guid.NewGuid(),
            CusDecExternalSystemNumber = id,
            DeclarantCompanyId = declarantCompanyId,
            ConsigneeCompanyId = consigneeCompanyId,
            DeclarantCompletedById = declarantCompletedBy,
            DeclarantCompletedDateTime = declarantCompletedAt,
            DeclarantDisclaimedById = declarantDisclaimedBy,
            ConsigneeCompletedById = consigneeCompletedBy,
            ConsigneeCompletedDateTime = consigneeCompletedAt,
            ConsigneeDisclaimedById = consigneeDisclaimedBy,
        });
    }

    private static async Task<IReadOnlyList<WeeklyPoint>> MasterWeekly(
        CdnsDbContext db, DateTimeOffset now)
    {
        var service = new CompanyDashboardService(
            db, new FakeMasterUser(Master), new FakeBusinessClock(now), new StubAccess());
        var summary = await service.GetSummaryAsync();
        return summary.Weekly;
    }

    private static int Count(IReadOnlyList<WeeklyPoint> weekly, DateOnly weekStart) =>
        weekly.Single(w => w.WeekStart == weekStart).Registered;

    [Fact]
    public async Task Completions_by_two_members_are_added_together()
    {
        using var db = NewDb();
        AddCusDec(db, 1, declarantCompanyId: CompanyA, declarantCompletedBy: MemberA,
            declarantCompletedAt: Utc(2026, 6, 10, 4));
        AddCusDec(db, 2, consigneeCompanyId: CompanyB, consigneeCompletedBy: MemberB,
            consigneeCompletedAt: Utc(2026, 6, 11, 4));
        await db.SaveChangesAsync();

        var weekly = await MasterWeekly(db, Now2026);

        Assert.Equal(2, Count(weekly, Win4));
        Assert.Equal(2, weekly.Sum(w => w.Registered));
    }

    [Fact]
    public async Task Master_own_and_removed_member_completions_are_counted()
    {
        using var db = NewDb();
        AddCusDec(db, 1, declarantCompanyId: CompanyA, declarantCompletedBy: Master,
            declarantCompletedAt: Utc(2026, 6, 4, 4));
        AddCusDec(db, 2, declarantCompanyId: CompanyA, declarantCompletedBy: RemovedMember,
            declarantCompletedAt: Utc(2026, 5, 25, 4));
        await db.SaveChangesAsync();

        var weekly = await MasterWeekly(db, Now2026);

        Assert.Equal(1, Count(weekly, Win3));  // Master, 4 Jun
        Assert.Equal(1, Count(weekly, Win1));  // removed member, 25 May (19–25 May)
        Assert.Equal(2, weekly.Sum(w => w.Registered));
    }

    [Fact]
    public async Task Another_companys_CusDec_is_excluded()
    {
        using var db = NewDb();
        AddCusDec(db, 1, declarantCompanyId: OtherCompany, declarantCompletedBy: MemberA,
            declarantCompletedAt: Utc(2026, 6, 10, 4));
        AddCusDec(db, 2, consigneeCompanyId: OtherCompany, consigneeCompletedBy: MemberA,
            consigneeCompletedAt: Utc(2026, 6, 10, 4));
        await db.SaveChangesAsync();

        var weekly = await MasterWeekly(db, Now2026);

        Assert.Equal(0, weekly.Sum(w => w.Registered));
    }

    [Fact]
    public async Task Same_CusDec_completed_on_both_sides_counts_once_at_earliest()
    {
        using var db = NewDb();
        // Declarant completes 3 Jun (window 3), consignee completes 10 Jun (window 4).
        AddCusDec(db, 1,
            declarantCompanyId: CompanyA, declarantCompletedBy: MemberA,
            declarantCompletedAt: Utc(2026, 6, 2, 20),
            consigneeCompanyId: CompanyB, consigneeCompletedBy: MemberB,
            consigneeCompletedAt: Utc(2026, 6, 10, 4));
        await db.SaveChangesAsync();

        var weekly = await MasterWeekly(db, Now2026);

        Assert.Equal(1, Count(weekly, Win3));
        Assert.Equal(0, Count(weekly, Win4));
        Assert.Equal(1, weekly.Sum(w => w.Registered));
    }

    [Fact]
    public async Task Disclaimed_side_is_excluded_and_reopened_side_does_not_count()
    {
        using var db = NewDb();
        // Declarant side completed then disclaimed: ignored. Consignee side is outside the master.
        AddCusDec(db, 1,
            declarantCompanyId: CompanyA, declarantCompletedBy: MemberA,
            declarantCompletedAt: Utc(2026, 6, 10, 4), declarantDisclaimedBy: Master,
            consigneeCompanyId: OtherCompany);
        // Reopened side: completed id and date are cleared, so it has no completion.
        AddCusDec(db, 2, declarantCompanyId: CompanyA);
        await db.SaveChangesAsync();

        var weekly = await MasterWeekly(db, Now2026);

        Assert.Equal(0, weekly.Sum(w => w.Registered));
    }

    [Fact]
    public async Task Window_edges_follow_colombo_midnight()
    {
        using var db = NewDb();
        // Oldest window starts 19 May 00:00 Colombo = 18 May 18:30 UTC.
        AddCusDec(db, 1, declarantCompanyId: CompanyA, declarantCompletedBy: MemberA,
            declarantCompletedAt: Utc(2026, 5, 18, 18, 29));   // 18 May 23:59 Colombo: before the window
        AddCusDec(db, 2, declarantCompanyId: CompanyA, declarantCompletedBy: MemberA,
            declarantCompletedAt: Utc(2026, 5, 18, 18, 30));   // 19 May 00:00 Colombo: first moment of Win1
        // Newest window ends 15 Jun 23:59:59 Colombo; 16 Jun 00:00 Colombo = 15 Jun 18:30 UTC.
        AddCusDec(db, 3, declarantCompanyId: CompanyA, declarantCompletedBy: MemberA,
            declarantCompletedAt: Utc(2026, 6, 15, 18, 29));   // 15 Jun 23:59 Colombo: last moment of Win4
        AddCusDec(db, 4, declarantCompanyId: CompanyA, declarantCompletedBy: MemberA,
            declarantCompletedAt: Utc(2026, 6, 15, 18, 30));   // 16 Jun 00:00 Colombo: after the newest window
        await db.SaveChangesAsync();

        var weekly = await MasterWeekly(db, Now2026);

        Assert.Equal(1, Count(weekly, Win1));
        Assert.Equal(1, Count(weekly, Win4));
        Assert.Equal(2, weekly.Sum(w => w.Registered));
    }

    [Fact]
    public async Task Windows_crossing_31_Dec_are_not_limited_by_calendar_year()
    {
        using var db = NewDb();
        // 31 Dec 20:00 UTC is 1 Jan 01:30 Colombo → newest window (30 Dec–5 Jan).
        AddCusDec(db, 1, declarantCompanyId: CompanyA, declarantCompletedBy: MemberA,
            declarantCompletedAt: Utc(2026, 12, 31, 20));
        // 28 Dec 04:00 UTC is 28 Dec Colombo → window 23–29 Dec.
        AddCusDec(db, 2, declarantCompanyId: CompanyA, declarantCompletedBy: MemberA,
            declarantCompletedAt: Utc(2026, 12, 28, 4));
        await db.SaveChangesAsync();

        var weekly = await MasterWeekly(db, Now2027);

        Assert.Equal(new DateOnly(2026, 12, 9), weekly[0].WeekStart);
        Assert.Equal(new DateOnly(2026, 12, 30), weekly[3].WeekStart);
        Assert.Equal(1, Count(weekly, new DateOnly(2026, 12, 30)));
        Assert.Equal(1, Count(weekly, new DateOnly(2026, 12, 23)));
        Assert.Equal(2, weekly.Sum(w => w.Registered));
    }

    [Fact]
    public async Task All_zeros_when_there_are_no_completions()
    {
        using var db = NewDb();
        AddCusDec(db, 1, declarantCompanyId: CompanyA); // registered-only, no completion
        await db.SaveChangesAsync();

        var weekly = await MasterWeekly(db, Now2026);

        Assert.Equal(4, weekly.Count);
        Assert.All(weekly, w => Assert.Equal(0, w.Registered));
        Assert.Equal(Win1, weekly[0].WeekStart);
    }

    [Fact]
    public async Task Master_with_no_companies_gets_four_zero_windows()
    {
        using var db = TestHelpers.CreateDb($"company-weekly-empty-{Guid.NewGuid()}");

        var weekly = await MasterWeekly(db, Now2026);

        Assert.Equal(4, weekly.Count);
        Assert.All(weekly, w => Assert.Equal(0, w.Registered));
    }

    [Fact]
    public void WeeklyQuery_translates_to_postgres_sql_without_connecting()
    {
        using var db = TestHelpers.CreateNpgsqlContext("Host=placeholder;Database=placeholder");

        var sql = CompanyCompletionQuery.WeeklyQuery(db, [CompanyA, CompanyB], Today2026).ToQueryString();

        output.WriteLine(sql);
        Assert.Contains("UNION ALL", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("MIN(", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("declarant_company_id", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("consignee_company_id", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("declarant_completed_date_time", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("consignee_completed_date_time", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("declarant_disclaimed_by_id", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("consignee_disclaimed_by_id", sql, StringComparison.OrdinalIgnoreCase);
    }
}
