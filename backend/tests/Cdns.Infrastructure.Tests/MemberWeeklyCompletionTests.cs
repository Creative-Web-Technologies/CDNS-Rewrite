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
/// Member "Weekly comparison" counts (MemberDashboardService.Weekly): CusDecs completed
/// by the signed-in member in the four 7-day Colombo windows, plus a check that the
/// Master (company) weekly card counts completions, not registrations
/// (see CompanyWeeklyCompletionTests for the Master rules).
/// Database provider: InMemory (no Postgres connection).
/// </summary>
public class MemberWeeklyCompletionTests
{
    private const long Me = 1L;
    private const long Other = 2L;
    private const string Tin = "123456789";

    // 15 Jun 2026 11:30 Colombo → today = 15 Jun. Windows (oldest first):
    // 19–25 May, 26 May–1 Jun, 2–8 Jun, 9–15 Jun.
    private static readonly DateTimeOffset Now2026 = new(2026, 6, 15, 6, 0, 0, TimeSpan.Zero);

    // 5 Jan 2027 11:30 Colombo → windows 9–15 Dec, 16–22 Dec, 23–29 Dec, 30 Dec–5 Jan.
    private static readonly DateTimeOffset Now2027 = new(2027, 1, 5, 6, 0, 0, TimeSpan.Zero);

    private sealed class StubAccess(IReadOnlyList<MemberSubscription> usable) : ISubscriptionAccessService
    {
        public Task<SubscriptionAccessResult> CheckAsync(
            long memberSubscriptionId, long callerMemberId, CancellationToken ct = default)
            => Task.FromResult(SubscriptionAccessResult.Fail(SubscriptionAccessCode.NotFound));

        public Task<List<MemberSubscription>> GetUsableAsync(
            IQueryable<MemberSubscription> scopedSource, DateTimeOffset today, CancellationToken ct = default)
            => Task.FromResult(usable.ToList());

        public Task<List<MemberSubscription>> GetExpiredUsableAsync(
            IQueryable<MemberSubscription> scopedSource, DateTimeOffset today, CancellationToken ct = default)
            => Task.FromResult(new List<MemberSubscription>());
    }

    private static CdnsDbContext NewDb() =>
        TestHelpers.CreateDb($"member-weekly-{Guid.NewGuid()}");

    private static async Task<MemberDashboardSummary> MemberSummary(CdnsDbContext db, DateTimeOffset now) =>
        await new MemberDashboardService(
            db, new FakeCurrentUser(Me), new FakeBusinessClock(now), new StubAccess([]))
            .GetSummaryAsync();

    private static int Count(IReadOnlyList<WeeklyPoint> weekly, DateOnly weekStart) =>
        weekly.Single(w => w.WeekStart == weekStart).Registered;

    private static void AddCusDec(
        CdnsDbContext db,
        long id,
        long? declarantCompletedBy = null,
        DateTime? declarantCompletedAt = null,
        long? declarantDisclaimedBy = null,
        long? consigneeCompletedBy = null,
        DateTime? consigneeCompletedAt = null,
        DateTime? registrationDate = null,
        string? declarantTin = null)
    {
        db.CusDecs.Add(new CusDec
        {
            CusDecId = id,
            CusDecNumber = $"CD-{id}",
            GlobalIdentity = Guid.NewGuid(),
            CusDecExternalSystemNumber = id,
            RegistrationDate = registrationDate,
            DeclarantTinNumber = declarantTin,
            DeclarantCompletedById = declarantCompletedBy,
            DeclarantCompletedDateTime = declarantCompletedAt,
            DeclarantDisclaimedById = declarantDisclaimedBy,
            ConsigneeCompletedById = consigneeCompletedBy,
            ConsigneeCompletedDateTime = consigneeCompletedAt,
        });
    }

    private static DateTime Utc(int y, int m, int d, int h = 0, int min = 0) =>
        new(y, m, d, h, min, 0, DateTimeKind.Utc);

    private static readonly DateOnly Win1 = new(2026, 5, 19);  // oldest
    private static readonly DateOnly Win2 = new(2026, 5, 26);
    private static readonly DateOnly Win3 = new(2026, 6, 2);
    private static readonly DateOnly Win4 = new(2026, 6, 9);   // newest (ends today)

    [Fact]
    public async Task My_completion_is_counted_in_its_window()
    {
        using var db = NewDb();
        AddCusDec(db, 1, declarantCompletedBy: Me, declarantCompletedAt: Utc(2026, 6, 10, 4));
        await db.SaveChangesAsync();

        var weekly = (await MemberSummary(db, Now2026)).Weekly;

        Assert.Equal(4, weekly.Count);
        Assert.Equal(1, Count(weekly, Win4));
        Assert.Equal(1, weekly.Sum(w => w.Registered));
    }

    [Fact]
    public async Task Another_members_completion_is_excluded()
    {
        using var db = NewDb();
        AddCusDec(db, 2, declarantCompletedBy: Other, declarantCompletedAt: Utc(2026, 6, 10, 4));
        AddCusDec(db, 3, consigneeCompletedBy: Other, consigneeCompletedAt: Utc(2026, 6, 3, 4));
        await db.SaveChangesAsync();

        var weekly = (await MemberSummary(db, Now2026)).Weekly;

        Assert.Equal(0, weekly.Sum(w => w.Registered));
    }

    [Fact]
    public async Task Both_sides_completed_by_me_count_once_at_the_earliest()
    {
        using var db = NewDb();
        AddCusDec(db, 4,
            declarantCompletedBy: Me, declarantCompletedAt: Utc(2026, 6, 10, 4),  // window 4
            consigneeCompletedBy: Me, consigneeCompletedAt: Utc(2026, 6, 3, 4));   // window 3 (earlier)
        await db.SaveChangesAsync();

        var weekly = (await MemberSummary(db, Now2026)).Weekly;

        Assert.Equal(1, weekly.Sum(w => w.Registered));
        Assert.Equal(1, Count(weekly, Win3));
        Assert.Equal(0, Count(weekly, Win4));
    }

    [Fact]
    public async Task Other_members_side_is_ignored_when_I_completed_the_opposite_side()
    {
        using var db = NewDb();
        AddCusDec(db, 5,
            declarantCompletedBy: Me, declarantCompletedAt: Utc(2026, 6, 10, 4),
            consigneeCompletedBy: Other, consigneeCompletedAt: Utc(2026, 6, 3, 4));
        await db.SaveChangesAsync();

        var weekly = (await MemberSummary(db, Now2026)).Weekly;

        Assert.Equal(1, Count(weekly, Win4));
        Assert.Equal(0, Count(weekly, Win3));
        Assert.Equal(1, weekly.Sum(w => w.Registered));
    }

    [Fact]
    public async Task Disclaimed_side_is_ignored_but_my_other_side_still_counts()
    {
        using var db = NewDb();
        AddCusDec(db, 6,
            declarantCompletedBy: Me, declarantCompletedAt: Utc(2026, 6, 3, 4),
            declarantDisclaimedBy: Me,
            consigneeCompletedBy: Me, consigneeCompletedAt: Utc(2026, 6, 10, 4));
        await db.SaveChangesAsync();

        var weekly = (await MemberSummary(db, Now2026)).Weekly;

        Assert.Equal(1, weekly.Sum(w => w.Registered));
        Assert.Equal(1, Count(weekly, Win4));   // consignee side only; the disclaimed earlier side is ignored
        Assert.Equal(0, Count(weekly, Win3));
    }

    [Fact]
    public async Task Fully_disclaimed_cusdec_is_excluded()
    {
        using var db = NewDb();
        AddCusDec(db, 11,
            declarantCompletedBy: Me, declarantCompletedAt: Utc(2026, 6, 10, 4),
            declarantDisclaimedBy: Me);
        await db.SaveChangesAsync();

        var weekly = (await MemberSummary(db, Now2026)).Weekly;

        Assert.Equal(0, weekly.Sum(w => w.Registered));
    }

    [Fact]
    public async Task Reopened_completion_is_excluded()
    {
        using var db = NewDb();
        // Reopen clears both the id and the date on the side.
        AddCusDec(db, 7, declarantCompletedBy: null, declarantCompletedAt: null);
        await db.SaveChangesAsync();

        var weekly = (await MemberSummary(db, Now2026)).Weekly;

        Assert.Equal(0, weekly.Sum(w => w.Registered));
    }

    [Fact]
    public async Task Window_edges_follow_colombo_midnight()
    {
        using var db = NewDb();
        // Colombo midnight is 18:30 UTC on the previous day.
        AddCusDec(db, 20, declarantCompletedBy: Me, declarantCompletedAt: Utc(2026, 6, 8, 18, 30)); // 9 Jun 00:00 → window 4
        AddCusDec(db, 21, declarantCompletedBy: Me, declarantCompletedAt: Utc(2026, 6, 8, 18, 29)); // 8 Jun 23:59 → window 3
        AddCusDec(db, 22, declarantCompletedBy: Me, declarantCompletedAt: Utc(2026, 6, 15, 18, 29)); // 15 Jun 23:59 → window 4
        AddCusDec(db, 23, declarantCompletedBy: Me, declarantCompletedAt: Utc(2026, 6, 15, 18, 30)); // 16 Jun 00:00 → after today, excluded
        AddCusDec(db, 24, declarantCompletedBy: Me, declarantCompletedAt: Utc(2026, 5, 18, 18, 30)); // 19 May 00:00 → window 1
        AddCusDec(db, 25, declarantCompletedBy: Me, declarantCompletedAt: Utc(2026, 5, 18, 18, 29)); // 18 May 23:59 → before window 1, excluded
        await db.SaveChangesAsync();

        var weekly = (await MemberSummary(db, Now2026)).Weekly;

        Assert.Equal(1, Count(weekly, Win1));
        Assert.Equal(0, Count(weekly, new DateOnly(2026, 5, 26)));
        Assert.Equal(1, Count(weekly, Win3));
        Assert.Equal(2, Count(weekly, Win4));
        Assert.Equal(4, weekly.Sum(w => w.Registered));
    }

    [Fact]
    public async Task Windows_crossing_31_Dec_are_not_limited_by_calendar_year()
    {
        using var db = NewDb();
        AddCusDec(db, 30, declarantCompletedBy: Me, declarantCompletedAt: Utc(2026, 12, 31, 4));   // 31 Dec 09:30 Colombo → 30 Dec window
        AddCusDec(db, 31, declarantCompletedBy: Me, declarantCompletedAt: Utc(2026, 12, 31, 20));  // 1 Jan 01:30 Colombo → 30 Dec window
        AddCusDec(db, 32, declarantCompletedBy: Me, declarantCompletedAt: Utc(2026, 12, 28, 4));   // 28 Dec → 23 Dec window
        AddCusDec(db, 33, declarantCompletedBy: Me, declarantCompletedAt: Utc(2026, 12, 1, 4));    // 1 Dec, outside the four windows
        await db.SaveChangesAsync();

        var weekly = (await MemberSummary(db, Now2027)).Weekly;

        Assert.Equal(new DateOnly(2026, 12, 9), weekly[0].WeekStart);
        Assert.Equal(new DateOnly(2026, 12, 30), weekly[3].WeekStart);
        Assert.Equal(2, Count(weekly, new DateOnly(2026, 12, 30)));
        Assert.Equal(1, Count(weekly, new DateOnly(2026, 12, 23)));
        Assert.Equal(3, weekly.Sum(w => w.Registered));
    }

    [Fact]
    public async Task Earliest_completion_before_the_oldest_window_excludes_the_cusdec()
    {
        using var db = NewDb();
        // Consignee side done on 1 Apr (before every window) is the earliest, so the
        // CusDec is not counted in any window even though the declarant side is recent.
        AddCusDec(db, 40,
            declarantCompletedBy: Me, declarantCompletedAt: Utc(2026, 6, 10, 4),
            consigneeCompletedBy: Me, consigneeCompletedAt: Utc(2026, 4, 1, 4));
        await db.SaveChangesAsync();

        var weekly = (await MemberSummary(db, Now2026)).Weekly;

        Assert.Equal(0, weekly.Sum(w => w.Registered));
    }

    [Fact]
    public async Task All_zeros_when_there_are_no_completions()
    {
        using var db = NewDb();

        var summary = await MemberSummary(db, Now2026);

        Assert.Equal(4, summary.Weekly.Count);
        Assert.All(summary.Weekly, w => Assert.Equal(0, w.Registered));
        Assert.Equal(0, summary.WeeklyAverage);
    }

    [Fact]
    public async Task Master_weekly_ignores_registrations_and_counts_only_completions()
    {
        using var db = NewDb();

        db.Companies.Add(new Company { CompanyId = 10, CompanyName = "Co", TinNumber = Tin });
        db.CompanyMemberMappings.Add(new CompanyMemberMapping
        {
            CompanyMemberMappingId = 10_001, CompanyId = 10, MemberId = Me, IsDeleted = false,
        });
        // Registered 10 Jun, completed by nobody: a registration alone must not count.
        AddCusDec(db, 50, registrationDate: Utc(2026, 6, 10, 4), declarantTin: Tin);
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

        var master = await new CompanyDashboardService(
            db, new FakeMasterUser(Me), new FakeBusinessClock(Now2026), new StubAccess(usable))
            .GetSummaryAsync();

        // Master: nothing was completed, so the registration on 10 Jun counts for nothing.
        Assert.Equal(0, master.Weekly.Sum(w => w.Registered));

        // Member: this member completed nothing, so the member card is all zeros.
        var member = await MemberSummary(db, Now2026);
        Assert.Equal(0, member.Weekly.Sum(w => w.Registered));
    }
}
