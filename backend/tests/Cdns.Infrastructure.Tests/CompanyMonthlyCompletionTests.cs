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
/// Master "Performance annually" (CompanyCompletionQuery): completions by the members of the
/// master's companies, matched by side company id, each CusDec counted once at its earliest
/// counting completion. Database provider: InMemory, plus an Npgsql translation test that
/// never opens a connection.
/// </summary>
public class CompanyMonthlyCompletionTests(ITestOutputHelper output)
{
    private const long Master = 1L;
    private const long MemberA = 2L;
    private const long MemberB = 3L;
    private const long RemovedMember = 4L;
    private const int CompanyA = 10;
    private const int CompanyB = 20;
    private const int OtherCompany = 99;

    private static readonly DateTimeOffset Now2026 = new(2026, 6, 15, 6, 0, 0, TimeSpan.Zero);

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
        var db = TestHelpers.CreateDb($"company-monthly-{Guid.NewGuid()}");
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

    private static DateTime Utc(int y, int m, int d, int h = 0) =>
        new(y, m, d, h, 0, 0, DateTimeKind.Utc);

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

    private static async Task<IReadOnlyList<MonthlyCompletedPoint>> MasterMonthly(
        CdnsDbContext db, DateTimeOffset now)
    {
        var service = new CompanyDashboardService(
            db, new FakeMasterUser(Master), new FakeBusinessClock(now), new StubAccess());
        var summary = await service.GetSummaryAsync();
        return summary.MonthlyCompleted;
    }

    private static int Count(IReadOnlyList<MonthlyCompletedPoint> months, int month) =>
        months.Single(m => m.Month == month).Count;

    [Fact]
    public async Task Completions_by_two_members_are_added_together()
    {
        using var db = NewDb();
        AddCusDec(db, 1, declarantCompanyId: CompanyA, declarantCompletedBy: MemberA,
            declarantCompletedAt: Utc(2026, 3, 10, 4));
        AddCusDec(db, 2, consigneeCompanyId: CompanyB, consigneeCompletedBy: MemberB,
            consigneeCompletedAt: Utc(2026, 3, 11, 4));
        await db.SaveChangesAsync();

        var months = await MasterMonthly(db, Now2026);

        Assert.Equal(2, Count(months, 3));
        Assert.Equal(2, months.Sum(m => m.Count));
    }

    [Fact]
    public async Task Master_own_completion_is_counted()
    {
        using var db = NewDb();
        AddCusDec(db, 1, declarantCompanyId: CompanyA, declarantCompletedBy: Master,
            declarantCompletedAt: Utc(2026, 4, 2, 4));
        await db.SaveChangesAsync();

        var months = await MasterMonthly(db, Now2026);

        Assert.Equal(1, Count(months, 4));
    }

    [Fact]
    public async Task Completion_by_a_removed_member_is_kept()
    {
        using var db = NewDb();
        AddCusDec(db, 1, declarantCompanyId: CompanyA, declarantCompletedBy: RemovedMember,
            declarantCompletedAt: Utc(2026, 5, 2, 4));
        await db.SaveChangesAsync();

        var months = await MasterMonthly(db, Now2026);

        Assert.Equal(1, Count(months, 5));
    }

    [Fact]
    public async Task Another_companys_CusDec_is_excluded()
    {
        using var db = NewDb();
        AddCusDec(db, 1, declarantCompanyId: OtherCompany, declarantCompletedBy: MemberA,
            declarantCompletedAt: Utc(2026, 3, 10, 4));
        AddCusDec(db, 2, consigneeCompanyId: OtherCompany, consigneeCompletedBy: MemberA,
            consigneeCompletedAt: Utc(2026, 3, 10, 4));
        await db.SaveChangesAsync();

        var months = await MasterMonthly(db, Now2026);

        Assert.Equal(0, months.Sum(m => m.Count));
    }

    [Fact]
    public async Task Same_CusDec_on_two_of_the_masters_companies_counts_once_at_earliest()
    {
        using var db = NewDb();
        AddCusDec(db, 1,
            declarantCompanyId: CompanyA, declarantCompletedBy: MemberA,
            declarantCompletedAt: Utc(2026, 3, 5, 4),
            consigneeCompanyId: CompanyB, consigneeCompletedBy: MemberB,
            consigneeCompletedAt: Utc(2026, 2, 10, 4));
        await db.SaveChangesAsync();

        var months = await MasterMonthly(db, Now2026);

        Assert.Equal(1, Count(months, 2));
        Assert.Equal(0, Count(months, 3));
        Assert.Equal(1, months.Sum(m => m.Count));
    }

    [Fact]
    public async Task Disclaimed_side_is_excluded_and_the_other_side_still_counts()
    {
        using var db = NewDb();
        // Declarant side completed, then disclaimed: ignored. Consignee side is outside the master.
        AddCusDec(db, 1,
            declarantCompanyId: CompanyA, declarantCompletedBy: MemberA,
            declarantCompletedAt: Utc(2026, 4, 1, 4), declarantDisclaimedBy: Master,
            consigneeCompanyId: OtherCompany);
        // Declarant side disclaimed; the consignee side (master's company B) counts in May.
        AddCusDec(db, 2,
            declarantCompanyId: CompanyA, declarantCompletedBy: MemberA,
            declarantCompletedAt: Utc(2026, 4, 1, 4), declarantDisclaimedBy: Master,
            consigneeCompanyId: CompanyB, consigneeCompletedBy: MemberB,
            consigneeCompletedAt: Utc(2026, 5, 1, 4));
        await db.SaveChangesAsync();

        var months = await MasterMonthly(db, Now2026);

        Assert.Equal(0, Count(months, 4));
        Assert.Equal(1, Count(months, 5));
        Assert.Equal(1, months.Sum(m => m.Count));
    }

    [Fact]
    public async Task Reopened_side_is_excluded()
    {
        using var db = NewDb();
        // Reopen clears the completed id and date, so the side has no completion.
        AddCusDec(db, 1, declarantCompanyId: CompanyA);
        await db.SaveChangesAsync();

        var months = await MasterMonthly(db, Now2026);

        Assert.Equal(0, months.Sum(m => m.Count));
    }

    [Fact]
    public async Task Completion_in_previous_year_is_excluded()
    {
        using var db = NewDb();
        AddCusDec(db, 1, declarantCompanyId: CompanyA, declarantCompletedBy: MemberA,
            declarantCompletedAt: Utc(2025, 6, 1, 4));
        await db.SaveChangesAsync();

        var months = await MasterMonthly(db, Now2026);

        Assert.Equal(0, months.Sum(m => m.Count));
    }

    [Fact]
    public async Task Earliest_completion_in_a_previous_year_excludes_the_CusDec_from_this_year()
    {
        using var db = NewDb();
        // Completed on the declarant side in 2025, and again on the consignee side in 2026.
        // Its earliest counting completion is in 2025, so it is not a 2026 completion.
        AddCusDec(db, 1,
            declarantCompanyId: CompanyA, declarantCompletedBy: MemberA,
            declarantCompletedAt: Utc(2025, 12, 20, 4),
            consigneeCompanyId: CompanyB, consigneeCompletedBy: MemberB,
            consigneeCompletedAt: Utc(2026, 2, 3, 4));
        await db.SaveChangesAsync();

        var months = await MasterMonthly(db, Now2026);

        Assert.Equal(0, Count(months, 2));
        Assert.Equal(0, months.Sum(m => m.Count));
    }

    [Fact]
    public async Task Completion_at_31_Dec_2026_2000_UTC_counts_in_January_2027_Colombo()
    {
        using var db = NewDb();
        // 31 Dec 2026 20:00 UTC is 1 Jan 2027 01:30 in Asia/Colombo.
        AddCusDec(db, 1, declarantCompanyId: CompanyA, declarantCompletedBy: MemberA,
            declarantCompletedAt: Utc(2026, 12, 31, 20));
        await db.SaveChangesAsync();

        var months = await MasterMonthly(db, new DateTimeOffset(2027, 1, 2, 6, 0, 0, TimeSpan.Zero));

        Assert.Equal(1, Count(months, 1));
        Assert.Equal(1, months.Sum(m => m.Count));
    }

    [Fact]
    public async Task Exit_without_a_member_completion_is_not_counted()
    {
        using var db = NewDb();
        db.CusDecs.Add(new CusDec
        {
            CusDecId = 1,
            CusDecNumber = "CD-1",
            GlobalIdentity = Guid.NewGuid(),
            CusDecExternalSystemNumber = 1,
            DeclarantCompanyId = CompanyA,
        });
        db.CusDecStatuses.Add(new CusDecStatus
        {
            CusDecStatusId = 1,
            CusDecId = 1,
            Status = "Totally exited",
            StatusDateTime = Utc(2026, 2, 10, 4),
            TableName = "normal",
            CusDecStatusNumber = 1,
        });
        await db.SaveChangesAsync();

        var months = await MasterMonthly(db, Now2026);

        Assert.Equal(0, months.Sum(m => m.Count));
    }

    [Fact]
    public async Task Member_result_is_unchanged_for_the_same_fixture()
    {
        using var db = NewDb();
        AddCusDec(db, 1, declarantCompanyId: CompanyA, declarantCompletedBy: MemberA,
            declarantCompletedAt: Utc(2026, 3, 10, 4));
        AddCusDec(db, 2, consigneeCompanyId: CompanyB, consigneeCompletedBy: MemberB,
            consigneeCompletedAt: Utc(2026, 3, 11, 4));
        await db.SaveChangesAsync();

        // Member A completed only CusDec 1: the member query still counts only their own work.
        var memberMonths = await MemberCompletionQuery.MonthlyAsync(db, MemberA, 2026, CancellationToken.None);

        Assert.Equal(1, Count(memberMonths, 3));
        Assert.Equal(1, memberMonths.Sum(m => m.Count));
    }

    [Fact]
    public void YearQuery_translates_to_postgres_sql_without_connecting()
    {
        using var db = TestHelpers.CreateNpgsqlContext("Host=placeholder;Database=placeholder");

        var sql = CompanyCompletionQuery.YearQuery(db, [CompanyA, CompanyB], 2026).ToQueryString();

        output.WriteLine(sql);
        Assert.Contains("UNION ALL", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("MIN(", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("declarant_company_id", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("consignee_company_id", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("declarant_completed_date_time", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("consignee_completed_date_time", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("declarant_disclaimed_by_id", sql, StringComparison.OrdinalIgnoreCase);
    }
}
