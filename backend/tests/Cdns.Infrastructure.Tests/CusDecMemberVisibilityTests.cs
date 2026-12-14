using Cdns.Application.Feature.Cusdec;
using Cdns.Application.Feature.Subscriptions;
using Cdns.Application.Interfaces;
using Cdns.Domain.Entities.Company;
using Cdns.Domain.Entities.CompanySubscriptionManagement;
using Cdns.Domain.Entities.CusdecTables;
using Cdns.Domain.Entities.MemberSignupTables;
using Cdns.Domain.Enums;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Services.Cusdec;
using Microsoft.EntityFrameworkCore;

namespace Cdns.Infrastructure.Tests;

/// <summary>
/// Member vs Master visibility on the CusDec page. A Member sees only unclaimed
/// declarations and their own; a colleague's claim or disclaim is hidden (404 on
/// detail, timeline and offices). Acknowledge on a colleague's claim still returns Ok
/// with the same shape, and reveals no colleague name. A Master sees the whole company side.
/// </summary>
public class CusDecMemberVisibilityTests
{
    private const int CompanyId = 1;
    private const long MeId     = 1;   // the signed-in Member (subscription owner)
    private const long OtherId  = 2;   // a colleague Member in the same company
    private const long MasterId = 10;  // the company Master
    private const long SubId    = 100;

    private static readonly DateTimeOffset Now        = new(2026, 12, 14, 6, 0, 0, TimeSpan.Zero);
    private static readonly DateTime       StatusBase = new(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);

    // Dataset (Declarant side). Office "XYZ" is used only by colleague rows.
    private const long UnclaimedA      = 1;  // New
    private const long MineInProgress  = 2;  // claimed by me
    private const long MineCompleted   = 3;  // claimed and completed by me
    private const long MineDisclaimed  = 4;  // disclaimed by me
    private const long OtherInProgress = 5;  // claimed by colleague
    private const long OtherCompleted  = 6;  // claimed and completed by colleague
    private const long OtherDisclaimed = 7;  // disclaimed by colleague
    private const long UnclaimedB      = 8;  // New

    private sealed class Harness
    {
        public required CdnsDbContext Db      { get; init; }
        public required CusDecService Service { get; init; }
    }

    // The subscription is owned by `ownerId`. A Member viewer owns it as a Member; a Master
    // viewer owns it as the Master. Both colleague Members exist in the same company.
    private static Harness Build(string name, ICurrentUser user, long ownerId)
    {
        var db    = TestHelpers.CreateDb(name);
        var clock = new FakeBusinessClock(Now);
        var keys  = FakeKeyServiceFactory.Create();

        db.Companies.Add(new Company
        {
            CompanyId = CompanyId, CompanyName = "Acme", TinNumber = "111",
            IsDeleted = false, CompanyStatusEnum = (int)CompanyStatusEnum.Active,
        });
        db.Members.Add(new Member { MemberId = MeId, FirstName = "Mandy", LastName = "Member",
            Email = "me@t", MemberType = MemberType.Member });
        db.Members.Add(new Member { MemberId = OtherId, FirstName = "Olive", LastName = "Other",
            Email = "other@t", MemberType = MemberType.Member });
        db.Members.Add(new Member { MemberId = MasterId, FirstName = "Marty", LastName = "Master",
            Email = "master@t", MemberType = MemberType.CompanyMasterMember });

        var sub = new MemberSubscription
        {
            MemberSubscriptionId = SubId, MemberId = ownerId, CompanyId = CompanyId,
            CompanyMasterMemberId = MasterId,
            MemberSubscriptionStatusEnum = (int)MemberSubscriptionStatusEnum.Activate,
            ExpiryDate = clock.StartOfToday().AddDays(30), PaidAmount = 0m,
            SubscriptionTypeEnum = (int)SubscriptionTypeEnum.Declarant,
            SubscriptionActionTypeEnum = (int)SubscriptionActionTypeEnum.General,
            SubscriptionName = "Gold", NoOfActiveDuration = 1,
            SubscriptionDurationTypeEnum = (int)SubscriptionDurationTypeEnum.Months,
            SubscriptionRequestId = 0, SubscriptionId = 0,
        };
        db.MemberSubscriptions.Add(sub);
        db.SaveChanges();
        sub.Key = keys.Generate(sub);
        db.SaveChanges();

        AddDataset(db);
        db.SaveChanges();

        return new Harness
        {
            Db      = db,
            Service = new CusDecService(db, user, clock, TestHelpers.SubscriptionScope(db, user, keys, clock)),
        };
    }

    private static void AddDataset(CdnsDbContext db)
    {
        AddDeclarant(db, UnclaimedA);
        AddDeclarant(db, MineInProgress,  claimedBy: MeId);
        AddDeclarant(db, MineCompleted,   claimedBy: MeId, completedBy: MeId);
        AddDeclarant(db, MineDisclaimed,  disclaimedBy: MeId);
        AddDeclarant(db, OtherInProgress, claimedBy: OtherId, office: "XYZ");
        AddDeclarant(db, OtherCompleted,  claimedBy: OtherId, completedBy: OtherId, office: "XYZ");
        AddDeclarant(db, OtherDisclaimed, disclaimedBy: OtherId, office: "XYZ");
        AddDeclarant(db, UnclaimedB);
    }

    private static CusDec AddDeclarant(CdnsDbContext db, long id,
        long? claimedBy = null, long? disclaimedBy = null, long? completedBy = null,
        string office = "COL")
    {
        var c = new CusDec
        {
            CusDecId = id, CusDecNumber = $"CD-{id}",
            DeclarantCompanyId = CompanyId, ConsigneeCompanyId = null,
            DeclarantCompanyName = "Decl Co", ConsigneeCompanyName = "Cons Co",
            DeclarantClaimedById       = claimedBy,
            DeclarantClaimedDateTime   = claimedBy is null ? null : StatusBase,
            DeclarantDisclaimedById    = disclaimedBy,
            DeclarantDisclaimedDateTime = disclaimedBy is null ? null : StatusBase,
            DeclarantCompletedById     = completedBy,
            DeclarantCompletedDateTime = completedBy is null ? null : StatusBase,
            CusDecDate = StatusBase, OfficeCode = office,
            GlobalIdentity = Guid.NewGuid(), CusDecExternalSystemNumber = id,
        };
        db.CusDecs.Add(c);
        return c;
    }

    private static CusDecListQuery Query(string tab = "tracking", string state = "all",
        string? search = null, int page = 1, int pageSize = 10)
        => new(tab, state, search, null, null, null, null, page, pageSize, null, null, null);

    private static long[] Ids(CusDecListResponse r) =>
        r.Items.Select(i => i.CusDecId).OrderBy(i => i).ToArray();

    // ── Member: list, tabs, counts, paging, search ────────────────────────────

    [Fact]
    public async Task Member_StripAndTabs_ShowOnlyUnclaimedAndOwn()
    {
        var h = Build(nameof(Member_StripAndTabs_ShowOnlyUnclaimedAndOwn), new FakeCurrentUser(MeId), MeId);
        await using var _ = h.Db;

        var counts = (await h.Service.GetSubscriptionStripAsync(SubId)).Value!.Counts;
        Assert.Equal(2, counts.TrackingNew);        // 1, 8
        Assert.Equal(1, counts.TrackingInProgress); // 2 (not 5)
        Assert.Equal(1, counts.Completed);          // 3 (not 6)
        Assert.Equal(1, counts.Disclaimed);         // 4 (not 7)

        var tracking = (await h.Service.GetCusDecsAsync(SubId, Query("tracking"))).Value!;
        Assert.Equal(3, tracking.TotalCount);
        Assert.Equal(new[] { UnclaimedA, MineInProgress, UnclaimedB }, Ids(tracking));

        var completed = (await h.Service.GetCusDecsAsync(SubId, Query("completed"))).Value!;
        Assert.Equal(new[] { MineCompleted }, Ids(completed));

        var disclaimed = (await h.Service.GetCusDecsAsync(SubId, Query("disclaimed"))).Value!;
        Assert.Equal(new[] { MineDisclaimed }, Ids(disclaimed));
    }

    [Fact]
    public async Task Member_TabTotals_MatchStripCounts()
    {
        var h = Build(nameof(Member_TabTotals_MatchStripCounts), new FakeCurrentUser(MeId), MeId);
        await using var _ = h.Db;

        var counts = (await h.Service.GetSubscriptionStripAsync(SubId)).Value!.Counts;
        var all = (await h.Service.GetCusDecsAsync(SubId, Query("tracking", "all"))).Value!;
        var neu = (await h.Service.GetCusDecsAsync(SubId, Query("tracking", "new"))).Value!;
        var inp = (await h.Service.GetCusDecsAsync(SubId, Query("tracking", "inprogress"))).Value!;

        Assert.Equal(counts.TrackingNew + counts.TrackingInProgress, all.TotalCount);
        Assert.Equal(counts.TrackingNew, neu.TotalCount);
        Assert.Equal(counts.TrackingInProgress, inp.TotalCount);
    }

    [Fact]
    public async Task Member_Paging_TotalMatchesRowsListed()
    {
        var h = Build(nameof(Member_Paging_TotalMatchesRowsListed), new FakeCurrentUser(MeId), MeId);
        await using var _ = h.Db;

        var page1 = (await h.Service.GetCusDecsAsync(SubId, Query("tracking", pageSize: 2, page: 1))).Value!;
        var page2 = (await h.Service.GetCusDecsAsync(SubId, Query("tracking", pageSize: 2, page: 2))).Value!;

        Assert.Equal(3, page1.TotalCount);
        Assert.Equal(2, page1.Items.Count);
        Assert.Equal(3, page2.TotalCount);
        Assert.Single(page2.Items);
        var listed = Ids(page1).Concat(Ids(page2)).OrderBy(i => i).ToArray();
        Assert.Equal(new[] { UnclaimedA, MineInProgress, UnclaimedB }, listed);
    }

    [Fact]
    public async Task Member_Search_CannotFindColleagueClaim()
    {
        var h = Build(nameof(Member_Search_CannotFindColleagueClaim), new FakeCurrentUser(MeId), MeId);
        await using var _ = h.Db;

        var result = (await h.Service.GetCusDecsAsync(SubId, Query("tracking", search: "CD-5"))).Value!;
        Assert.Equal(0, result.TotalCount);
    }

    // ── Member: detail, timeline, offices (404 for colleague's claim / disclaim) ─

    [Fact]
    public async Task Member_Detail_ColleagueClaimed_IsNotFound()
    {
        var h = Build(nameof(Member_Detail_ColleagueClaimed_IsNotFound), new FakeCurrentUser(MeId), MeId);
        await using var _ = h.Db;

        var r = await h.Service.GetCusDecDetailAsync(SubId, OtherInProgress);
        Assert.False(r.IsOk);
        Assert.Equal(SubscriptionAccessCode.NotFound, r.Code);
    }

    [Fact]
    public async Task Member_Detail_ColleagueDisclaimed_IsNotFound()
    {
        var h = Build(nameof(Member_Detail_ColleagueDisclaimed_IsNotFound), new FakeCurrentUser(MeId), MeId);
        await using var _ = h.Db;

        var r = await h.Service.GetCusDecDetailAsync(SubId, OtherDisclaimed);
        Assert.Equal(SubscriptionAccessCode.NotFound, r.Code);
    }

    [Fact]
    public async Task Member_Detail_Unclaimed_IsAllowed()
    {
        var h = Build(nameof(Member_Detail_Unclaimed_IsAllowed), new FakeCurrentUser(MeId), MeId);
        await using var _ = h.Db;

        var r = await h.Service.GetCusDecDetailAsync(SubId, UnclaimedA);
        Assert.True(r.IsOk);
        Assert.Equal(UnclaimedA, r.Value!.CusDecId);
    }

    [Fact]
    public async Task Member_Timeline_ColleagueClaimed_IsNotFound()
    {
        var h = Build(nameof(Member_Timeline_ColleagueClaimed_IsNotFound), new FakeCurrentUser(MeId), MeId);
        await using var _ = h.Db;

        var r = await h.Service.GetCusDecTimelineAsync(SubId, OtherInProgress);
        Assert.Equal(SubscriptionAccessCode.NotFound, r.Code);
    }

    [Fact]
    public async Task Member_OfficeCodes_ExcludeColleagueOnlyOffice()
    {
        var h = Build(nameof(Member_OfficeCodes_ExcludeColleagueOnlyOffice), new FakeCurrentUser(MeId), MeId);
        await using var _ = h.Db;

        var offices = (await h.Service.GetOfficeCodesAsync(SubId)).Value!;
        Assert.Contains("COL", offices);
        Assert.DoesNotContain("XYZ", offices);
    }

    // ── Member: actions (item 4: acknowledge on a colleague's claim) ──────────

    [Fact]
    public async Task Member_Acknowledge_ColleagueClaimed_ReturnsOk_RevealsNoNames_AndKeepsClaimer()
    {
        var h = Build(nameof(Member_Acknowledge_ColleagueClaimed_ReturnsOk_RevealsNoNames_AndKeepsClaimer),
            new FakeCurrentUser(MeId), MeId);
        await using var _ = h.Db;

        var response = await h.Service.AcknowledgeAsync(SubId, OtherInProgress);

        Assert.Equal(SubscriptionAccessCode.Ok, response.Access);
        Assert.Equal(CusDecActionStatus.Ok, response.Status);
        Assert.NotNull(response.Item);
        Assert.Equal(OtherInProgress, response.Item!.CusDecId);
        Assert.Null(response.Item.ClaimedByName);
        Assert.Null(response.Item.DisclaimedByName);
        Assert.Null(response.Item.CompletedByName);

        // The colleague's claim is not overwritten.
        var stored = await h.Db.CusDecs.AsNoTracking().SingleAsync(c => c.CusDecId == OtherInProgress);
        Assert.Equal(OtherId, stored.DeclarantClaimedById);
    }

    [Fact]
    public async Task Member_Acknowledge_ColleagueCompleted_ReturnsOk_RevealsNoNames()
    {
        var h = Build(nameof(Member_Acknowledge_ColleagueCompleted_ReturnsOk_RevealsNoNames),
            new FakeCurrentUser(MeId), MeId);
        await using var _ = h.Db;

        var response = await h.Service.AcknowledgeAsync(SubId, OtherCompleted);

        Assert.Equal(CusDecActionStatus.Ok, response.Status);
        Assert.NotNull(response.Item);
        Assert.Null(response.Item!.ClaimedByName);
        Assert.Null(response.Item.CompletedByName);
    }

    [Fact]
    public async Task Member_Acknowledge_ColleagueDisclaimed_IsNotFound()
    {
        var h = Build(nameof(Member_Acknowledge_ColleagueDisclaimed_IsNotFound), new FakeCurrentUser(MeId), MeId);
        await using var _ = h.Db;

        var response = await h.Service.AcknowledgeAsync(SubId, OtherDisclaimed);

        Assert.Equal(CusDecActionStatus.CusDecNotFound, response.Status);
    }

    [Fact]
    public async Task Member_Acknowledge_Unclaimed_ClaimsAndShowsOwnName()
    {
        var h = Build(nameof(Member_Acknowledge_Unclaimed_ClaimsAndShowsOwnName), new FakeCurrentUser(MeId), MeId);
        await using var _ = h.Db;

        var response = await h.Service.AcknowledgeAsync(SubId, UnclaimedA);

        Assert.Equal(CusDecActionStatus.Ok, response.Status);
        Assert.NotNull(response.Item!.ClaimedByName);          // own name is shown
        var stored = await h.Db.CusDecs.AsNoTracking().SingleAsync(c => c.CusDecId == UnclaimedA);
        Assert.Equal(MeId, stored.DeclarantClaimedById);
    }

    [Fact]
    public async Task Member_Acknowledge_OwnDisclaimed_StillConflicts()
    {
        var h = Build(nameof(Member_Acknowledge_OwnDisclaimed_StillConflicts), new FakeCurrentUser(MeId), MeId);
        await using var _ = h.Db;

        var response = await h.Service.AcknowledgeAsync(SubId, MineDisclaimed);

        Assert.Equal(CusDecActionStatus.AlreadyDisclaimed, response.Status);
    }

    [Fact]
    public async Task Member_CompleteAndDisclaim_OnColleagueClaim_UnchangedResponses()
    {
        var h = Build(nameof(Member_CompleteAndDisclaim_OnColleagueClaim_UnchangedResponses),
            new FakeCurrentUser(MeId), MeId);
        await using var _ = h.Db;

        var complete = await h.Service.CompleteAsync(SubId, OtherInProgress);
        var disclaim = await h.Service.DisclaimAsync(SubId, OtherInProgress);

        Assert.Equal(CusDecActionStatus.NotClaimant, complete.Status);
        Assert.Equal(CusDecActionStatus.AlreadyClaimed, disclaim.Status);
    }

    // ── Master: still sees the whole company side ─────────────────────────────

    [Fact]
    public async Task Master_StripAndTabs_SeeColleaguesRows()
    {
        var h = Build(nameof(Master_StripAndTabs_SeeColleaguesRows), new FakeMasterUser(MasterId), MasterId);
        await using var _ = h.Db;

        var counts = (await h.Service.GetSubscriptionStripAsync(SubId)).Value!.Counts;
        Assert.Equal(2, counts.TrackingNew);
        Assert.Equal(2, counts.TrackingInProgress);  // 2 and 5
        Assert.Equal(2, counts.Completed);           // 3 and 6
        Assert.Equal(2, counts.Disclaimed);          // 4 and 7

        var tracking = (await h.Service.GetCusDecsAsync(SubId, Query("tracking"))).Value!;
        Assert.Equal(new[] { UnclaimedA, MineInProgress, OtherInProgress, UnclaimedB }, Ids(tracking));
    }

    [Fact]
    public async Task Master_DetailAndTimeline_ColleagueClaim_Ok()
    {
        var h = Build(nameof(Master_DetailAndTimeline_ColleagueClaim_Ok), new FakeMasterUser(MasterId), MasterId);
        await using var _ = h.Db;

        Assert.True((await h.Service.GetCusDecDetailAsync(SubId, OtherInProgress)).IsOk);
        Assert.True((await h.Service.GetCusDecTimelineAsync(SubId, OtherInProgress)).IsOk);
        Assert.True((await h.Service.GetCusDecDetailAsync(SubId, OtherDisclaimed)).IsOk);
    }

    [Fact]
    public async Task Master_Acknowledge_ColleagueClaim_ShowsColleagueName()
    {
        var h = Build(nameof(Master_Acknowledge_ColleagueClaim_ShowsColleagueName), new FakeMasterUser(MasterId), MasterId);
        await using var _ = h.Db;

        var response = await h.Service.AcknowledgeAsync(SubId, OtherInProgress);

        Assert.Equal(CusDecActionStatus.Ok, response.Status);
        Assert.NotNull(response.Item!.ClaimedByName);
    }
}
