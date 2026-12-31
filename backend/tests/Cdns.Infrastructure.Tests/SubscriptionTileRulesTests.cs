using Cdns.Application.Feature.Dashboard;
using Cdns.Application.Feature.Subscriptions;
using Cdns.Domain.Entities.Company;
using Cdns.Domain.Entities.CompanySubscriptionManagement;
using Cdns.Domain.Entities.MemberSignupTables;
using Cdns.Domain.Enums;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Services.Dashboard;
using Cdns.Infrastructure.Services.Subscriptions;
using Microsoft.EntityFrameworkCore;

namespace Cdns.Infrastructure.Tests;

/// <summary>
/// Subscription tiles (Pending / Active / Expired) on the Member and Master
/// dashboards, and the Master list, detail and deactivate that sit behind them.
/// Shared rule: Active = usable (status, end date, company, HMAC key);
/// Expired = expired status or past end date (Activate only), with the same company
/// and key checks. Pending counts the pending rows of the request list. Master scope is company-wide (every mapped
/// company's subscriptions, whichever Master approved them), matched by company id.
/// </summary>
public class SubscriptionTileRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 4, 0, 0, TimeSpan.Zero);

    private const long MasterId = 10;        // signed-in Master under test
    private const long OtherMasterId = 11;   // another Master of the same company
    private const long MemberA = 1;
    private const long MemberB = 2;

    private const int CompanyC1 = 1;         // Active, mapped to MasterId and OtherMasterId
    private const int CompanyC2 = 2;         // Active, mapped to OtherMasterId only
    private const int CompanyInactive = 3;   // mapped to MasterId, not Active
    private const int CompanyDeleted = 4;    // mapped to MasterId, soft-deleted

    private enum KeyMode { Valid, Wrong, Missing }

    private sealed record World(CdnsDbContext Db, FakeBusinessClock Clock, IMemberSubscriptionKeyService Keys)
    {
        public DateTimeOffset Today => Clock.StartOfToday();
    }

    private static World NewWorld(string name)
    {
        var db = TestHelpers.CreateDb(name);
        var clock = new FakeBusinessClock(Now);
        var keys = TestHelpers.TestKeys();

        db.Members.AddRange(
            new Member { MemberId = MemberA, FirstName = "Alice", Email = "alice@test.cdns", MemberType = MemberType.Member },
            new Member { MemberId = MemberB, FirstName = "Bob", Email = "bob@test.cdns", MemberType = MemberType.Member },
            new Member { MemberId = MasterId, FirstName = "Master", Email = "master@test.cdns", MemberType = MemberType.Member },
            new Member { MemberId = OtherMasterId, FirstName = "Other", Email = "other@test.cdns", MemberType = MemberType.Member });

        db.Companies.AddRange(
            new Company { CompanyId = CompanyC1, CompanyName = "Acme", TinNumber = "111111111", IsDeleted = false, CompanyStatusEnum = (int)CompanyStatusEnum.Active },
            new Company { CompanyId = CompanyC2, CompanyName = "Other Co", TinNumber = "222222222", IsDeleted = false, CompanyStatusEnum = (int)CompanyStatusEnum.Active },
            new Company { CompanyId = CompanyInactive, CompanyName = "Idle", TinNumber = "333333333", IsDeleted = false, CompanyStatusEnum = (int)CompanyStatusEnum.Inprogress },
            new Company { CompanyId = CompanyDeleted, CompanyName = "Gone", TinNumber = "444444444", IsDeleted = true, CompanyStatusEnum = (int)CompanyStatusEnum.Active });

        db.CompanyMemberMappings.AddRange(
            Map(MasterId, CompanyC1),
            Map(OtherMasterId, CompanyC1),
            Map(OtherMasterId, CompanyC2),
            Map(MasterId, CompanyInactive),
            Map(MasterId, CompanyDeleted));

        db.SaveChanges();
        return new World(db, clock, keys);
    }

    private static CompanyMemberMapping Map(long memberId, int companyId) =>
        new() { MemberId = memberId, CompanyId = companyId, IsDeleted = false };

    private static MemberSubscription AddSub(
        World w, long id, long memberId, int companyId, long approverId,
        MemberSubscriptionStatusEnum status, DateTimeOffset expiry, KeyMode key = KeyMode.Valid)
    {
        var sub = new MemberSubscription
        {
            MemberSubscriptionId = id,
            MemberSubscriptionNumber = $"MS-{id}",
            MemberId = memberId,
            SubscriptionId = 1,
            SubscriptionRequestId = 0,
            CompanyId = companyId,
            CompanyMasterMemberId = approverId,
            MemberSubscriptionStatusEnum = (int)status,
            StartDate = Now.AddDays(-10),
            ExpiryDate = expiry,
            PaidAmount = 0m,
            SubscriptionTypeEnum = (int)SubscriptionTypeEnum.Declarant,
            SubscriptionActionTypeEnum = (int)SubscriptionActionTypeEnum.General,
            SubscriptionName = "Plan",
            NoOfActiveDuration = 1,
            SubscriptionDurationTypeEnum = (int)SubscriptionDurationTypeEnum.Months,
            GlobalIdentity = Guid.NewGuid(),
        };
        // Generate the key after every field it covers is set.
        sub.Key = key switch
        {
            KeyMode.Valid => w.Keys.Generate(sub),
            KeyMode.Wrong => Convert.ToBase64String(new byte[64]),
            _ => null,
        };
        w.Db.MemberSubscriptions.Add(sub);
        w.Db.SaveChanges();
        return sub;
    }

    private static void AddRequest(World w, long id, long memberId, int? companyId, SubscriptionRequestStatusEnum status)
    {
        w.Db.SubscriptionRequests.Add(new SubscriptionRequest
        {
            SubscriptionRequestId = id,
            MemberId = memberId,
            CompanyId = companyId,
            SubscriptionRequestStatusEnum = (int)status,
            RequestedDateTime = Now,
            GlobalIdentity = Guid.NewGuid(),
            IsDeleted = false,
        });
        w.Db.SaveChanges();
    }

    private static async Task<SubscriptionCounts> MemberTiles(World w, long memberId) =>
        (await new MemberDashboardService(w.Db, new FakeCurrentUser(memberId), w.Clock,
            TestHelpers.AccessService(w.Db, w.Clock, w.Keys)).GetSummaryAsync()).Subscriptions;

    private static async Task<SubscriptionCounts> MasterTiles(World w, long masterId) =>
        (await new CompanyDashboardService(w.Db, new FakeCurrentUser(masterId), w.Clock,
            TestHelpers.AccessService(w.Db, w.Clock, w.Keys)).GetSummaryAsync()).Subscriptions;

    private static MasterSubscriptionService MasterList(World w, long masterId) =>
        new(w.Db, new FakeCurrentUser(masterId), w.Clock, TestHelpers.AccessService(w.Db, w.Clock, w.Keys));

    private static async Task<List<MasterSubscriptionSummaryDto>> ListRows(World w, int? status) =>
        (await MasterList(w, MasterId).GetSubscriptionsAsync(
            status, null, null, null, null, null, 1, 100)).Items;

    // ── Member dashboard ──────────────────────────────────────────────────────

    [Fact]
    public async Task Member_ValidSubscription_CountedAsActive_AndMatchesMemberList()
    {
        var w = NewWorld(nameof(Member_ValidSubscription_CountedAsActive_AndMatchesMemberList));
        AddSub(w, 100, MemberA, CompanyC1, OtherMasterId, MemberSubscriptionStatusEnum.Activate, w.Today.AddDays(30));

        var counts = await MemberTiles(w, MemberA);
        var list = await TestHelpers.NewMemberSubscriptionService(w.Db, new FakeCurrentUser(MemberA), w.Clock, w.Keys)
            .GetActiveSubscriptionsAsync();

        Assert.Equal(1, counts.Active);
        Assert.Equal(0, counts.Expired);
        Assert.Equal(counts.Active, list.Count);
    }

    [Fact]
    public async Task Member_WrongOrMissingKey_Excluded()
    {
        var w = NewWorld(nameof(Member_WrongOrMissingKey_Excluded));
        AddSub(w, 101, MemberA, CompanyC1, OtherMasterId, MemberSubscriptionStatusEnum.Activate, w.Today.AddDays(30), KeyMode.Wrong);
        AddSub(w, 102, MemberA, CompanyC1, OtherMasterId, MemberSubscriptionStatusEnum.Activate, w.Today.AddDays(30), KeyMode.Missing);

        var counts = await MemberTiles(w, MemberA);

        Assert.Equal(0, counts.Active);
        Assert.Equal(0, counts.Expired);
    }

    [Fact]
    public async Task Member_InactiveOrDeletedCompany_Excluded()
    {
        var w = NewWorld(nameof(Member_InactiveOrDeletedCompany_Excluded));
        AddSub(w, 103, MemberA, CompanyInactive, MasterId, MemberSubscriptionStatusEnum.Activate, w.Today.AddDays(30));
        AddSub(w, 104, MemberA, CompanyDeleted, MasterId, MemberSubscriptionStatusEnum.Activate, w.Today.AddDays(30));
        AddSub(w, 105, MemberA, CompanyDeleted, MasterId, MemberSubscriptionStatusEnum.Expired, w.Today.AddDays(-5));
        AddSub(w, 106, MemberA, CompanyInactive, MasterId, MemberSubscriptionStatusEnum.Expired, w.Today.AddDays(-5));

        var counts = await MemberTiles(w, MemberA);

        Assert.Equal(0, counts.Active);
        Assert.Equal(0, counts.Expired);
    }

    [Fact]
    public async Task Member_PastEndDate_CountedAsExpiredOnly()
    {
        var w = NewWorld(nameof(Member_PastEndDate_CountedAsExpiredOnly));
        AddSub(w, 107, MemberA, CompanyC1, OtherMasterId, MemberSubscriptionStatusEnum.Activate, w.Today.AddDays(-1));

        var counts = await MemberTiles(w, MemberA);

        Assert.Equal(0, counts.Active);
        Assert.Equal(1, counts.Expired);
    }

    [Fact]
    public async Task Member_ExpiredStatus_CountedWhateverTheDate()
    {
        var w = NewWorld(nameof(Member_ExpiredStatus_CountedWhateverTheDate));
        AddSub(w, 108, MemberA, CompanyC1, OtherMasterId, MemberSubscriptionStatusEnum.Expired, w.Today.AddDays(20));

        var counts = await MemberTiles(w, MemberA);

        Assert.Equal(0, counts.Active);
        Assert.Equal(1, counts.Expired);
    }

    [Fact]
    public async Task Member_Pending_Unchanged()
    {
        var w = NewWorld(nameof(Member_Pending_Unchanged));
        AddRequest(w, 1, MemberA, CompanyC1, SubscriptionRequestStatusEnum.Pending);
        AddRequest(w, 2, MemberA, CompanyC2, SubscriptionRequestStatusEnum.Pending);
        AddRequest(w, 3, MemberA, CompanyC1, SubscriptionRequestStatusEnum.Approved);
        AddRequest(w, 4, MemberB, CompanyC1, SubscriptionRequestStatusEnum.Pending);

        var counts = await MemberTiles(w, MemberA);

        Assert.Equal(2, counts.Pending);
    }

    [Fact]
    public async Task Member_NoSubscriptions_AllZero()
    {
        var w = NewWorld(nameof(Member_NoSubscriptions_AllZero));

        var counts = await MemberTiles(w, MemberA);

        Assert.Equal(new SubscriptionCounts(0, 0, 0), counts);
    }

    // ── Master dashboard ──────────────────────────────────────────────────────

    [Fact]
    public async Task Master_ValidSubscription_ApprovedByAnotherMaster_CountedListedOpenedAndDeactivated()
    {
        var w = NewWorld(nameof(Master_ValidSubscription_ApprovedByAnotherMaster_CountedListedOpenedAndDeactivated));
        AddSub(w, 200, MemberA, CompanyC1, OtherMasterId, MemberSubscriptionStatusEnum.Activate, w.Today.AddDays(30));

        var counts = await MasterTiles(w, MasterId);
        var rows = await ListRows(w, 1);
        var detail = await MasterList(w, MasterId).GetSubscriptionAsync(200);
        var result = await MasterList(w, MasterId).DeactivateAsync(200, "deactivating");

        Assert.Equal(1, counts.Active);
        Assert.Contains(rows, r => r.MemberSubscriptionId == 200);
        Assert.NotNull(detail);
        Assert.IsType<DeactivateResult.Success>(result);
        Assert.Equal((int)MemberSubscriptionStatusEnum.Deactivate,
            (await w.Db.MemberSubscriptions.FindAsync(200L))!.MemberSubscriptionStatusEnum);
    }

    [Fact]
    public async Task Master_OtherCompany_NotCounted_NotListed_NotFound()
    {
        var w = NewWorld(nameof(Master_OtherCompany_NotCounted_NotListed_NotFound));
        AddSub(w, 201, MemberA, CompanyC2, OtherMasterId, MemberSubscriptionStatusEnum.Activate, w.Today.AddDays(30));

        var counts = await MasterTiles(w, MasterId);
        var active = await ListRows(w, 1);
        var all = await ListRows(w, null);
        var detail = await MasterList(w, MasterId).GetSubscriptionAsync(201);
        var result = await MasterList(w, MasterId).DeactivateAsync(201, "nope");

        Assert.Equal(0, counts.Active);
        Assert.DoesNotContain(active, r => r.MemberSubscriptionId == 201);
        Assert.DoesNotContain(all, r => r.MemberSubscriptionId == 201);
        Assert.Null(detail);
        Assert.IsType<DeactivateResult.NotFound>(result);
    }

    [Fact]
    public async Task Master_WrongOrMissingKey_Excluded()
    {
        var w = NewWorld(nameof(Master_WrongOrMissingKey_Excluded));
        AddSub(w, 202, MemberA, CompanyC1, MasterId, MemberSubscriptionStatusEnum.Activate, w.Today.AddDays(30), KeyMode.Wrong);
        AddSub(w, 203, MemberA, CompanyC1, MasterId, MemberSubscriptionStatusEnum.Activate, w.Today.AddDays(30), KeyMode.Missing);

        var counts = await MasterTiles(w, MasterId);
        var active = await ListRows(w, 1);

        Assert.Equal(0, counts.Active);
        Assert.Empty(active);
    }

    [Fact]
    public async Task Master_InactiveOrDeletedCompany_Excluded()
    {
        var w = NewWorld(nameof(Master_InactiveOrDeletedCompany_Excluded));
        AddSub(w, 204, MemberA, CompanyInactive, MasterId, MemberSubscriptionStatusEnum.Activate, w.Today.AddDays(30));
        AddSub(w, 205, MemberA, CompanyDeleted, MasterId, MemberSubscriptionStatusEnum.Activate, w.Today.AddDays(30));
        AddSub(w, 206, MemberA, CompanyDeleted, MasterId, MemberSubscriptionStatusEnum.Expired, w.Today.AddDays(-5));

        var counts = await MasterTiles(w, MasterId);
        var active = await ListRows(w, 1);
        var expired = await ListRows(w, 4);

        Assert.Equal(0, counts.Active);
        Assert.Equal(0, counts.Expired);
        Assert.Empty(active);
        Assert.Empty(expired);
    }

    [Fact]
    public async Task Master_PastEndDate_CountedAsExpiredOnly_AndLabelledExpired()
    {
        var w = NewWorld(nameof(Master_PastEndDate_CountedAsExpiredOnly_AndLabelledExpired));
        AddSub(w, 207, MemberA, CompanyC1, MasterId, MemberSubscriptionStatusEnum.Activate, w.Today.AddDays(-1));

        var counts = await MasterTiles(w, MasterId);
        var expired = await ListRows(w, 4);
        var all = await ListRows(w, null);

        Assert.Equal(0, counts.Active);
        Assert.Equal(1, counts.Expired);
        Assert.Contains(expired, r => r.MemberSubscriptionId == 207 && r.Status == "Expired");
        Assert.Contains(all, r => r.MemberSubscriptionId == 207 && r.Status == "Expired");
    }

    [Fact]
    public async Task Master_ExpiredStatus_CountedWhateverTheDate_AndDeactivatedRowsAreNotExpired()
    {
        var w = NewWorld(nameof(Master_ExpiredStatus_CountedWhateverTheDate_AndDeactivatedRowsAreNotExpired));
        AddSub(w, 208, MemberA, CompanyC1, MasterId, MemberSubscriptionStatusEnum.Expired, w.Today.AddDays(20));
        AddSub(w, 209, MemberA, CompanyC1, MasterId, MemberSubscriptionStatusEnum.Deactivate, w.Today.AddDays(-5));

        var counts = await MasterTiles(w, MasterId);
        var all = await ListRows(w, null);

        Assert.Equal(0, counts.Active);
        Assert.Equal(1, counts.Expired);
        Assert.Contains(all, r => r.MemberSubscriptionId == 209 && r.Status == "Deactivated");
    }

    [Fact]
    public async Task Member_Pending_LeavesOutDeletedCompanies_LikeTheList()
    {
        var w = NewWorld(nameof(Member_Pending_LeavesOutDeletedCompanies_LikeTheList));
        await using var _ = w.Db;
        AddRequest(w, 1, MemberA, CompanyC1, SubscriptionRequestStatusEnum.Pending);
        AddRequest(w, 2, MemberA, CompanyDeleted, SubscriptionRequestStatusEnum.Pending);
        AddRequest(w, 3, MemberA, companyId: null, SubscriptionRequestStatusEnum.Pending); // the list shows it

        var list = await new MemberSubscriptionRequestService(w.Db, new FakeCurrentUser(MemberA))
            .GetRequestsAsync((int)SubscriptionRequestStatusEnum.Pending, null, 1, 100);

        Assert.Equal([3L, 1L], list.Items.Select(r => r.SubscriptionRequestId).OrderDescending());
        Assert.Equal(list.TotalCount, (await MemberTiles(w, MemberA)).Pending);
    }

    [Fact]
    public async Task Master_Pending_LeavesOutDeletedMembers_LikeTheList()
    {
        const long deletedMember = 3;
        var w = NewWorld(nameof(Master_Pending_LeavesOutDeletedMembers_LikeTheList));
        await using var _ = w.Db;
        w.Db.Members.Add(new Member { MemberId = deletedMember, FirstName = "Gone", Email = "gone@test.cdns", MemberType = MemberType.Member, IsDeleted = true });
        AddRequest(w, 1, MemberA, CompanyC1, SubscriptionRequestStatusEnum.Pending);
        AddRequest(w, 2, deletedMember, CompanyC1, SubscriptionRequestStatusEnum.Pending);

        var list = await new MasterSubscriptionRequestService(w.Db, new FakeMasterUser(MasterId), w.Clock, w.Keys)
            .GetPendingRequestsAsync(null, null, null, null, null, 1, 100);

        Assert.Equal([1L], list.Items.Select(r => r.SubscriptionRequestId));
        Assert.Equal(list.TotalCount, (await MasterTiles(w, MasterId)).Pending);
    }

    [Fact]
    public async Task Master_Pending_Unchanged()
    {
        var w = NewWorld(nameof(Master_Pending_Unchanged));
        AddRequest(w, 1, MemberA, CompanyC1, SubscriptionRequestStatusEnum.Pending);
        AddRequest(w, 2, MemberB, CompanyInactive, SubscriptionRequestStatusEnum.Pending);
        AddRequest(w, 3, MemberA, CompanyC2, SubscriptionRequestStatusEnum.Pending);   // not mapped to this master
        AddRequest(w, 4, MasterId, CompanyC1, SubscriptionRequestStatusEnum.Pending);  // the master's own request

        var counts = await MasterTiles(w, MasterId);

        Assert.Equal(2, counts.Pending);
    }

    [Fact]
    public async Task Master_NoSubscriptions_AllZero()
    {
        var w = NewWorld(nameof(Master_NoSubscriptions_AllZero));

        var counts = await MasterTiles(w, MasterId);

        Assert.Equal(new SubscriptionCounts(0, 0, 0), counts);
    }

    // ── Query translation (no database connection: Npgsql provider, placeholder host) ──

    [Fact]
    public void TileAndList_Queries_TranslateToSql_WithoutConnecting()
    {
        using var db = TestHelpers.CreateNpgsqlContext("Host=placeholder;Database=placeholder");
        var today = new DateTimeOffset(2026, 12, 10, 0, 0, 0, TimeSpan.FromHours(5.5));

        var scope = MasterSubscriptionScope.For(db, MasterId).ToQueryString();
        Assert.Contains("company_member_mappings", scope);
        Assert.Contains("is_deleted", scope);

        var activeTile = MasterSubscriptionScope.For(db, MasterId)
            .Where(SubscriptionUsability.UsableExpression(today)).ToQueryString();
        Assert.Contains("expiry_date", activeTile);
        Assert.Contains("company_status_enum", activeTile);

        var expiredTile = MasterSubscriptionScope.For(db, MasterId)
            .Where(SubscriptionUsability.ExpiredExpression(today)).ToQueryString();
        Assert.Contains("member_subscription_status_enum", expiredTile);
        Assert.Contains(" OR ", expiredTile);
        Assert.Contains("company_status_enum", expiredTile);

        var memberActive = db.MemberSubscriptions
            .Where(SubscriptionUsability.UsableExpression(MemberA, today)).ToQueryString();
        Assert.Contains("member_id", memberActive);
        Assert.Contains("expiry_date", memberActive);

        var memberExpired = db.MemberSubscriptions
            .Where(SubscriptionUsability.ExpiredExpression(today)).ToQueryString();
        Assert.Contains("member_subscription_status_enum", memberExpired);
        Assert.Contains("company_status_enum", memberExpired);
    }
}
