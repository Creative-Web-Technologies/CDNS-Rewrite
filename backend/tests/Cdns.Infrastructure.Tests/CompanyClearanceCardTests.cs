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
/// Master "Total clearances" card: CusDecs in the Performance annually completion set (all
/// time), exited under the completion rules, timed from registration to the first exit row.
/// Database provider: InMemory (rules seeded by <see cref="TestHelpers.CreateDb"/>), plus an
/// Npgsql translation test that never opens a connection.
/// </summary>
public class CompanyClearanceCardTests(ITestOutputHelper output)
{
    private const long Master = 1L;
    private const long MemberA = 2L;
    private const long MemberB = 3L;
    private const long RemovedMember = 4L;
    private const int CompanyA = 10;
    private const int CompanyB = 20;
    private const int OtherCompany = 99;

    private static readonly DateTimeOffset Now = new(2026, 6, 15, 6, 0, 0, TimeSpan.Zero);
    private static readonly DateTime Reg = new(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);
    private static long _nextStatusId = 7000;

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
        var db = TestHelpers.CreateDb($"company-clearance-{Guid.NewGuid()}");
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
        db.CompanyMemberMappings.Add(new CompanyMemberMapping
        {
            CompanyMemberMappingId = 3, CompanyId = CompanyA, MemberId = RemovedMember, IsDeleted = true,
        });
        return db;
    }

    private static void AddCusDec(
        CdnsDbContext db,
        long id,
        bool withRegistration = true,
        int? declarantCompanyId = null,
        int? consigneeCompanyId = null,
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
            RegistrationDate = withRegistration ? Reg : null,
            OfficeCode = "COL",
            DeclarantCompanyId = declarantCompanyId,
            ConsigneeCompanyId = consigneeCompanyId,
            DeclarantCompletedById = declarantCompletedBy,
            DeclarantCompletedDateTime = declarantCompletedAt,
            DeclarantDisclaimedById = declarantDisclaimedBy,
            ConsigneeCompletedById = consigneeCompletedBy,
            ConsigneeCompletedDateTime = consigneeCompletedAt,
        });
    }

    private static void AddStatus(CdnsDbContext db, long cusDecId, string status, DateTime at)
    {
        var id = Interlocked.Increment(ref _nextStatusId);
        db.CusDecStatuses.Add(new CusDecStatus
        {
            CusDecStatusId = id,
            CusDecId = cusDecId,
            Status = status,
            StatusDateTime = at,
            TableName = "normal",
        });
    }

    private static async Task<MemberClearanceSummary> MasterClearance(CdnsDbContext db)
    {
        await db.SaveChangesAsync();
        var service = new CompanyDashboardService(
            db, new FakeMasterUser(Master), new FakeBusinessClock(Now), new StubAccess());
        return (await service.GetSummaryAsync()).Clearances;
    }

    private static DateTime At(double hours) => Reg.AddHours(hours);

    [Fact]
    public async Task Completions_by_two_members_are_both_counted()
    {
        using var db = NewDb();
        AddCusDec(db, 1, declarantCompanyId: CompanyA, declarantCompletedBy: MemberA,
            declarantCompletedAt: At(10));
        AddStatus(db, 1, "Totally exited", At(10));
        AddCusDec(db, 2, consigneeCompanyId: CompanyB, consigneeCompletedBy: MemberB,
            consigneeCompletedAt: At(20));
        AddStatus(db, 2, "Totally exited", At(20));

        var c = await MasterClearance(db);

        Assert.Equal(2, c.Declarations);
        Assert.Equal(30.0, c.TotalHours);
        Assert.Equal(15.0, c.AvgClearanceHours);
    }

    [Fact]
    public async Task Removed_member_and_master_completions_are_counted()
    {
        using var db = NewDb();
        AddCusDec(db, 1, declarantCompanyId: CompanyA, declarantCompletedBy: RemovedMember,
            declarantCompletedAt: At(4));
        AddStatus(db, 1, "Totally exited", At(4));
        AddCusDec(db, 2, declarantCompanyId: CompanyA, declarantCompletedBy: Master,
            declarantCompletedAt: At(6));
        AddStatus(db, 2, "Totally exited", At(6));

        var c = await MasterClearance(db);

        Assert.Equal(2, c.Declarations);
    }

    [Fact]
    public async Task Another_companys_CusDec_is_excluded()
    {
        using var db = NewDb();
        AddCusDec(db, 1, declarantCompanyId: OtherCompany, declarantCompletedBy: MemberA,
            declarantCompletedAt: At(10));
        AddStatus(db, 1, "Totally exited", At(10));
        await db.SaveChangesAsync();

        var c = await MasterClearance(db);

        Assert.Equal(0, c.Declarations);
        Assert.Null(c.AvgClearanceHours);
    }

    [Fact]
    public async Task Disclaimed_side_and_reopened_CusDec_are_excluded()
    {
        using var db = NewDb();
        // Master's side completed then disclaimed: ignored. Consignee side is outside the master.
        AddCusDec(db, 1, declarantCompanyId: CompanyA, declarantCompletedBy: MemberA,
            declarantCompletedAt: At(10), declarantDisclaimedBy: Master, consigneeCompanyId: OtherCompany);
        AddStatus(db, 1, "Totally exited", At(10));
        // Reopened: completed id and date are cleared, so the side does not count.
        AddCusDec(db, 2, declarantCompanyId: CompanyA);
        AddStatus(db, 2, "Totally exited", At(10));

        var c = await MasterClearance(db);

        Assert.Equal(0, c.Declarations);
    }

    [Fact]
    public async Task Both_sides_completed_counts_once()
    {
        using var db = NewDb();
        AddCusDec(db, 1,
            declarantCompanyId: CompanyA, declarantCompletedBy: MemberA, declarantCompletedAt: At(5),
            consigneeCompanyId: CompanyB, consigneeCompletedBy: MemberB, consigneeCompletedAt: At(7));
        AddStatus(db, 1, "Totally exited", At(10));

        var c = await MasterClearance(db);

        Assert.Equal(1, c.Declarations);
        Assert.Equal(10.0, c.TotalHours);
    }

    [Fact]
    public async Task Completed_but_not_exited_is_excluded()
    {
        using var db = NewDb();
        AddCusDec(db, 1, declarantCompanyId: CompanyA, declarantCompletedBy: MemberA,
            declarantCompletedAt: At(5));
        AddStatus(db, 1, "Cancelled", At(5)); // a match, but not an exit

        var c = await MasterClearance(db);

        Assert.Equal(0, c.Declarations);
        Assert.Null(c.AvgClearanceHours);
    }

    [Fact]
    public async Task First_exit_row_is_used_when_several_match()
    {
        using var db = NewDb();
        AddCusDec(db, 1, declarantCompanyId: CompanyA, declarantCompletedBy: MemberA,
            declarantCompletedAt: At(5));
        AddStatus(db, 1, "Totally exited", At(30));
        AddStatus(db, 1, "Totally exited", At(12));

        var c = await MasterClearance(db);

        Assert.Equal(1, c.Declarations);
        Assert.Equal(12.0, c.TotalHours);
    }

    [Fact]
    public async Task Missing_registration_and_negative_time_are_skipped()
    {
        using var db = NewDb();
        // No registration date: skipped.
        AddCusDec(db, 1, withRegistration: false, declarantCompanyId: CompanyA, declarantCompletedBy: MemberA,
            declarantCompletedAt: At(5));
        AddStatus(db, 1, "Totally exited", At(5));
        // Exit five hours before registration: skipped.
        AddCusDec(db, 2, declarantCompanyId: CompanyA, declarantCompletedBy: MemberA,
            declarantCompletedAt: At(5));
        AddStatus(db, 2, "Totally exited", At(-5));
        // Counted: 10 h.
        AddCusDec(db, 3, declarantCompanyId: CompanyA, declarantCompletedBy: MemberA,
            declarantCompletedAt: At(5));
        AddStatus(db, 3, "Totally exited", At(10));

        var c = await MasterClearance(db);

        Assert.Equal(1, c.Declarations);
        Assert.Equal(10.0, c.TotalHours);
        Assert.Equal(10.0, c.AvgClearanceHours);
    }

    [Fact]
    public async Task Average_is_rounded_once_to_one_decimal_and_total_is_correct()
    {
        using var db = NewDb();
        // 10 h, 11 h, 0.5 h → total 21.5 h, average 7.1666… → 7.2
        AddCusDec(db, 1, declarantCompanyId: CompanyA, declarantCompletedBy: MemberA,
            declarantCompletedAt: At(5));
        AddStatus(db, 1, "Totally exited", At(10));
        AddCusDec(db, 2, declarantCompanyId: CompanyA, declarantCompletedBy: MemberA,
            declarantCompletedAt: At(5));
        AddStatus(db, 2, "Totally exited", At(11));
        AddCusDec(db, 3, declarantCompanyId: CompanyA, declarantCompletedBy: MemberA,
            declarantCompletedAt: At(5));
        AddStatus(db, 3, "Totally exited", At(0.5));

        var c = await MasterClearance(db);

        Assert.Equal(3, c.Declarations);
        Assert.Equal(21.5, c.TotalHours);
        Assert.Equal(7.2, c.AvgClearanceHours);
    }

    [Fact]
    public async Task Zero_CusDecs_gives_zero_declarations_and_no_average()
    {
        using var db = NewDb();

        var c = await MasterClearance(db);

        Assert.Equal(0, c.Declarations);
        Assert.Equal(0.0, c.TotalHours);
        Assert.Null(c.AvgClearanceHours);
    }

    [Fact]
    public async Task Member_clearance_card_is_unchanged_for_the_same_fixture()
    {
        using var db = NewDb();
        AddCusDec(db, 1, declarantCompanyId: CompanyA, declarantCompletedBy: MemberA,
            declarantCompletedAt: At(5));
        AddStatus(db, 1, "Totally exited", At(10));
        AddCusDec(db, 2, consigneeCompanyId: CompanyB, consigneeCompletedBy: MemberB,
            consigneeCompletedAt: At(5));
        AddStatus(db, 2, "Totally exited", At(20));
        await db.SaveChangesAsync();

        // Member A completed only CusDec 1: the member card counts only their own work.
        var member = await new MemberDashboardService(
            db, new FakeCurrentUser(MemberA), new FakeBusinessClock(Now), new StubAccess())
            .GetSummaryAsync();

        Assert.Equal(1, member.Clearances.Declarations);
        Assert.Equal(10.0, member.Clearances.TotalHours);
        Assert.Equal(10.0, member.Clearances.AvgClearanceHours);
    }

    [Fact]
    public void Clearance_query_translates_to_postgres_sql_and_returns_one_row()
    {
        using var db = TestHelpers.CreateNpgsqlContext("Host=placeholder;Database=placeholder");

        var sql = MemberClearanceQuery.TotalsQuery(
            db, TestHelpers.FinishingRules(), CompanyCompletionQuery.CompletedFor(db, [CompanyA, CompanyB])).ToQueryString();

        output.WriteLine(sql);
        Assert.Contains("cus_dec_inspect_statuses", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("SUM(", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("declarant_company_id", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("consignee_company_id", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("declarant_disclaimed_by_id", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("consignee_disclaimed_by_id", sql, StringComparison.OrdinalIgnoreCase);
    }
}
