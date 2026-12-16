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
/// Member and Master views of the company side of the CusDec page. A Member sees every
/// company declaration, including colleagues' claims and disclaims, with colleague names.
/// "Claimed by me" is an optional filter (OnlyMine). Acknowledge, disclaim, complete and
/// reopen keep their rules: only the claimant can complete or reopen, and nobody can
/// override an existing claim or disclaim. A Master sees the same company side.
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
        string? search = null, int page = 1, int pageSize = 10, bool onlyMine = false)
        => new(tab, state, search, null, null, null, null, page, pageSize, null, null, null, onlyMine);

    private static long[] Ids(CusDecListResponse r) =>
        r.Items.Select(i => i.CusDecId).OrderBy(i => i).ToArray();

    // ── Member: company-side list, tabs and counts (colleagues included) ─────

    [Fact]
    public async Task Member_List_ShowsColleaguesClaimedAndDisclaimedRows()
    {
        var h = Build(nameof(Member_List_ShowsColleaguesClaimedAndDisclaimedRows), new FakeCurrentUser(MeId), MeId);
        await using var _ = h.Db;

        var tracking = (await h.Service.GetCusDecsAsync(SubId, Query("tracking"))).Value!;
        Assert.Equal(new[] { UnclaimedA, MineInProgress, OtherInProgress, UnclaimedB }, Ids(tracking));

        var completed = (await h.Service.GetCusDecsAsync(SubId, Query("completed"))).Value!;
        Assert.Equal(new[] { MineCompleted, OtherCompleted }, Ids(completed));

        var disclaimed = (await h.Service.GetCusDecsAsync(SubId, Query("disclaimed"))).Value!;
        Assert.Equal(new[] { MineDisclaimed, OtherDisclaimed }, Ids(disclaimed));
    }

    [Fact]
    public async Task Member_StripCounts_AreCompanyWide()
    {
        var h = Build(nameof(Member_StripCounts_AreCompanyWide), new FakeCurrentUser(MeId), MeId);
        await using var _ = h.Db;

        var counts = (await h.Service.GetSubscriptionStripAsync(SubId)).Value!.Counts;
        Assert.Equal(2, counts.TrackingNew);        // 1, 8
        Assert.Equal(2, counts.TrackingInProgress); // 2 and 5
        Assert.Equal(2, counts.Completed);          // 3 and 6
        Assert.Equal(2, counts.Disclaimed);         // 4 and 7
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

        Assert.Equal(4, page1.TotalCount);
        Assert.Equal(2, page1.Items.Count);
        Assert.Equal(4, page2.TotalCount);
        Assert.Equal(2, page2.Items.Count);
        var listed = Ids(page1).Concat(Ids(page2)).OrderBy(i => i).ToArray();
        Assert.Equal(new[] { UnclaimedA, MineInProgress, OtherInProgress, UnclaimedB }, listed);
    }

    [Fact]
    public async Task Member_Search_FindsColleagueClaim()
    {
        var h = Build(nameof(Member_Search_FindsColleagueClaim), new FakeCurrentUser(MeId), MeId);
        await using var _ = h.Db;

        var result = (await h.Service.GetCusDecsAsync(SubId, Query("tracking", search: "CD-5"))).Value!;
        Assert.Equal(new[] { OtherInProgress }, Ids(result));
    }

    [Fact]
    public async Task Member_OfficeCodes_IncludeColleagueOffice()
    {
        var h = Build(nameof(Member_OfficeCodes_IncludeColleagueOffice), new FakeCurrentUser(MeId), MeId);
        await using var _ = h.Db;

        var offices = (await h.Service.GetOfficeCodesAsync(SubId)).Value!;
        Assert.Contains("COL", offices);
        Assert.Contains("XYZ", offices);
    }

    // ── Member: detail and timeline for colleague rows ───────────────────────

    [Fact]
    public async Task Member_Detail_ColleagueClaimedAndDisclaimed_IsOk()
    {
        var h = Build(nameof(Member_Detail_ColleagueClaimedAndDisclaimed_IsOk), new FakeCurrentUser(MeId), MeId);
        await using var _ = h.Db;

        Assert.True((await h.Service.GetCusDecDetailAsync(SubId, OtherInProgress)).IsOk);
        Assert.True((await h.Service.GetCusDecDetailAsync(SubId, OtherDisclaimed)).IsOk);
        Assert.True((await h.Service.GetCusDecTimelineAsync(SubId, OtherInProgress)).IsOk);
    }

    // ── Member: "Claimed by me" / "Disclaimed by me" filter (OnlyMine) ───────

    [Fact]
    public async Task Member_OnlyMine_OnTrackingAll_TotalMatchesPaging_CountsUnchanged()
    {
        var h = Build(nameof(Member_OnlyMine_OnTrackingAll_TotalMatchesPaging_CountsUnchanged),
            new FakeCurrentUser(MeId), MeId);
        await using var _ = h.Db;
        h.Db.CusDecs.Add(new CusDec
        {
            CusDecId = 9, CusDecNumber = "CD-9", DeclarantCompanyId = CompanyId,
            DeclarantClaimedById = MeId, DeclarantClaimedDateTime = StatusBase,
            CusDecDate = StatusBase, OfficeCode = "COL", GlobalIdentity = Guid.NewGuid(),
            CusDecExternalSystemNumber = 9, DeclarantCompanyName = "Decl Co", ConsigneeCompanyName = "Cons Co",
        });
        await h.Db.SaveChangesAsync();

        var countsBefore = (await h.Service.GetSubscriptionStripAsync(SubId)).Value!.Counts;
        var page1 = (await h.Service.GetCusDecsAsync(SubId, Query("tracking", pageSize: 1, page: 1, onlyMine: true))).Value!;
        var page2 = (await h.Service.GetCusDecsAsync(SubId, Query("tracking", pageSize: 1, page: 2, onlyMine: true))).Value!;
        var countsAfter = (await h.Service.GetSubscriptionStripAsync(SubId, onlyMine: true)).Value!.Counts;

        // Only my two in-progress rows (2 and 9) are listed; the total and the pages agree.
        Assert.Equal(2, page1.TotalCount);
        Assert.Equal(2, page2.TotalCount);
        Assert.Single(page1.Items);
        Assert.Single(page2.Items);
        Assert.Equal(new[] { MineInProgress, 9L }, Ids(page1).Concat(Ids(page2)).OrderBy(i => i).ToArray());

        // Badges follow the toggle: In progress counts only my claims (2 and 9), not 5 as well.
        Assert.Equal(3, countsBefore.TrackingInProgress); // 2, 5 and 9
        Assert.Equal(2, countsAfter.TrackingInProgress);  // 2 and 9
        Assert.Equal(countsBefore.TrackingNew, countsAfter.TrackingNew); // New is ignored by the toggle
    }

    [Fact]
    public async Task Member_OnlyMine_OnInProgress_ShowsOnlyMine()
    {
        var h = Build(nameof(Member_OnlyMine_OnInProgress_ShowsOnlyMine), new FakeCurrentUser(MeId), MeId);
        await using var _ = h.Db;

        var on = (await h.Service.GetCusDecsAsync(SubId, Query("tracking", "inprogress", onlyMine: true))).Value!;
        Assert.Equal(new[] { MineInProgress }, Ids(on));
    }

    [Fact]
    public async Task Member_OnlyMine_OnCompleted_ShowsOnlyMine()
    {
        var h = Build(nameof(Member_OnlyMine_OnCompleted_ShowsOnlyMine), new FakeCurrentUser(MeId), MeId);
        await using var _ = h.Db;

        var on = (await h.Service.GetCusDecsAsync(SubId, Query("completed", onlyMine: true))).Value!;
        Assert.Equal(new[] { MineCompleted }, Ids(on));
    }

    [Fact]
    public async Task Member_OnlyMine_OnDisclaimed_ShowsOnlyMine()
    {
        var h = Build(nameof(Member_OnlyMine_OnDisclaimed_ShowsOnlyMine), new FakeCurrentUser(MeId), MeId);
        await using var _ = h.Db;

        var on = (await h.Service.GetCusDecsAsync(SubId, Query("disclaimed", onlyMine: true))).Value!;
        Assert.Equal(new[] { MineDisclaimed }, Ids(on));
    }

    [Fact]
    public async Task Member_OnlyMine_WithNoMatches_IsEmptyWithZeroTotal()
    {
        var h = Build(nameof(Member_OnlyMine_WithNoMatches_IsEmptyWithZeroTotal), new FakeCurrentUser(MeId), MeId);
        await using var _ = h.Db;
        var mine = await h.Db.CusDecs.SingleAsync(c => c.CusDecId == MineDisclaimed);
        h.Db.CusDecs.Remove(mine);
        await h.Db.SaveChangesAsync();

        var r = (await h.Service.GetCusDecsAsync(SubId, Query("disclaimed", onlyMine: true))).Value!;
        Assert.Equal(0, r.TotalCount);
        Assert.Empty(r.Items);
    }

    // ── Member: colleague rows cannot be completed or reopened ───────────────

    [Fact]
    public async Task Member_ColleagueRows_HaveNoCompleteOrReopenFlags()
    {
        var h = Build(nameof(Member_ColleagueRows_HaveNoCompleteOrReopenFlags), new FakeCurrentUser(MeId), MeId);
        await using var _ = h.Db;

        var inProgress = (await h.Service.GetCusDecsAsync(SubId, Query("tracking", "inprogress"))).Value!;
        var colleague = inProgress.Items.Single(i => i.CusDecId == OtherInProgress);
        Assert.False(colleague.CanComplete);

        var completed = (await h.Service.GetCusDecsAsync(SubId, Query("completed"))).Value!;
        var colleagueDone = completed.Items.Single(i => i.CusDecId == OtherCompleted);
        Assert.False(colleagueDone.CanReopen);
    }

    [Fact]
    public async Task Member_CompleteAndReopen_ColleagueRows_ReturnNotClaimant()
    {
        var h = Build(nameof(Member_CompleteAndReopen_ColleagueRows_ReturnNotClaimant), new FakeCurrentUser(MeId), MeId);
        await using var _ = h.Db;

        Assert.Equal(CusDecActionStatus.NotClaimant, (await h.Service.CompleteAsync(SubId, OtherInProgress)).Status);
        Assert.Equal(CusDecActionStatus.NotClaimant, (await h.Service.CompleteAsync(SubId, OtherCompleted)).Status);
        Assert.Equal(CusDecActionStatus.NotClaimant, (await h.Service.ReopenAsync(SubId, OtherCompleted)).Status);

        // Nothing was written to the colleague's rows.
        var stored = await h.Db.CusDecs.AsNoTracking().SingleAsync(c => c.CusDecId == OtherCompleted);
        Assert.Equal(OtherId, stored.DeclarantClaimedById);
        Assert.NotNull(stored.DeclarantCompletedDateTime);
    }

    // ── Member: acknowledge, disclaim on colleague rows (behaviour as before 6d2248b) ─

    [Fact]
    public async Task Member_Acknowledge_ColleagueClaimed_ReturnsOk_ShowsColleagueName_KeepsClaimer()
    {
        var h = Build(nameof(Member_Acknowledge_ColleagueClaimed_ReturnsOk_ShowsColleagueName_KeepsClaimer),
            new FakeCurrentUser(MeId), MeId);
        await using var _ = h.Db;

        var response = await h.Service.AcknowledgeAsync(SubId, OtherInProgress);

        Assert.Equal(CusDecActionStatus.Ok, response.Status);
        Assert.Contains("Olive", response.Item!.ClaimedByName);
        var stored = await h.Db.CusDecs.AsNoTracking().SingleAsync(c => c.CusDecId == OtherInProgress);
        Assert.Equal(OtherId, stored.DeclarantClaimedById);   // no override
    }

    [Fact]
    public async Task Member_Acknowledge_ColleagueCompleted_ReturnsOk_NoWrite()
    {
        var h = Build(nameof(Member_Acknowledge_ColleagueCompleted_ReturnsOk_NoWrite), new FakeCurrentUser(MeId), MeId);
        await using var _ = h.Db;

        var response = await h.Service.AcknowledgeAsync(SubId, OtherCompleted);

        Assert.Equal(CusDecActionStatus.Ok, response.Status);
        var stored = await h.Db.CusDecs.AsNoTracking().SingleAsync(c => c.CusDecId == OtherCompleted);
        Assert.Equal(OtherId, stored.DeclarantClaimedById);
        Assert.Equal(OtherId, stored.DeclarantCompletedById);
    }

    [Fact]
    public async Task Member_Acknowledge_ColleagueDisclaimed_ReturnsAlreadyDisclaimed_NoWrite()
    {
        var h = Build(nameof(Member_Acknowledge_ColleagueDisclaimed_ReturnsAlreadyDisclaimed_NoWrite),
            new FakeCurrentUser(MeId), MeId);
        await using var _ = h.Db;

        var response = await h.Service.AcknowledgeAsync(SubId, OtherDisclaimed);

        Assert.Equal(CusDecActionStatus.AlreadyDisclaimed, response.Status);
        var stored = await h.Db.CusDecs.AsNoTracking().SingleAsync(c => c.CusDecId == OtherDisclaimed);
        Assert.Equal(OtherId, stored.DeclarantDisclaimedById);
        Assert.Null(stored.DeclarantClaimedById);
    }

    [Fact]
    public async Task Member_Disclaim_ColleagueClaimed_ReturnsAlreadyClaimed_NoWrite()
    {
        var h = Build(nameof(Member_Disclaim_ColleagueClaimed_ReturnsAlreadyClaimed_NoWrite),
            new FakeCurrentUser(MeId), MeId);
        await using var _ = h.Db;

        var response = await h.Service.DisclaimAsync(SubId, OtherInProgress);

        Assert.Equal(CusDecActionStatus.AlreadyClaimed, response.Status);
        var stored = await h.Db.CusDecs.AsNoTracking().SingleAsync(c => c.CusDecId == OtherInProgress);
        Assert.Equal(OtherId, stored.DeclarantClaimedById);
        Assert.Null(stored.DeclarantDisclaimedById);      // no override
    }

    [Fact]
    public async Task Member_Disclaim_ColleagueDisclaimed_ReturnsOk_KeepsColleagueDisclaim()
    {
        var h = Build(nameof(Member_Disclaim_ColleagueDisclaimed_ReturnsOk_KeepsColleagueDisclaim),
            new FakeCurrentUser(MeId), MeId);
        await using var _ = h.Db;

        var response = await h.Service.DisclaimAsync(SubId, OtherDisclaimed);

        Assert.Equal(CusDecActionStatus.Ok, response.Status);
        Assert.Contains("Olive", response.Item!.DisclaimedByName);
        var stored = await h.Db.CusDecs.AsNoTracking().SingleAsync(c => c.CusDecId == OtherDisclaimed);
        Assert.Equal(OtherId, stored.DeclarantDisclaimedById);   // permanent, not overwritten
    }

    [Fact]
    public async Task Member_Acknowledge_Unclaimed_ClaimsForMe()
    {
        var h = Build(nameof(Member_Acknowledge_Unclaimed_ClaimsForMe), new FakeCurrentUser(MeId), MeId);
        await using var _ = h.Db;

        var response = await h.Service.AcknowledgeAsync(SubId, UnclaimedA);

        Assert.Equal(CusDecActionStatus.Ok, response.Status);
        Assert.NotNull(response.Item!.ClaimedByName);
        var stored = await h.Db.CusDecs.AsNoTracking().SingleAsync(c => c.CusDecId == UnclaimedA);
        Assert.Equal(MeId, stored.DeclarantClaimedById);
    }

    [Fact]
    public async Task Member_Disclaim_Unclaimed_DisclaimsForMe()
    {
        var h = Build(nameof(Member_Disclaim_Unclaimed_DisclaimsForMe), new FakeCurrentUser(MeId), MeId);
        await using var _ = h.Db;

        var response = await h.Service.DisclaimAsync(SubId, UnclaimedB);

        Assert.Equal(CusDecActionStatus.Ok, response.Status);
        var stored = await h.Db.CusDecs.AsNoTracking().SingleAsync(c => c.CusDecId == UnclaimedB);
        Assert.Equal(MeId, stored.DeclarantDisclaimedById);
    }

    [Fact]
    public async Task Member_Acknowledge_OwnDisclaimed_StillConflicts()
    {
        var h = Build(nameof(Member_Acknowledge_OwnDisclaimed_StillConflicts), new FakeCurrentUser(MeId), MeId);
        await using var _ = h.Db;

        var response = await h.Service.AcknowledgeAsync(SubId, MineDisclaimed);

        Assert.Equal(CusDecActionStatus.AlreadyDisclaimed, response.Status);
    }

    // ── Master: the same company side, unchanged ─────────────────────────────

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

    [Fact]
    public async Task Master_CompleteAndDisclaim_ColleagueClaim_ReturnUnchangedStatuses()
    {
        var h = Build(nameof(Master_CompleteAndDisclaim_ColleagueClaim_ReturnUnchangedStatuses),
            new FakeMasterUser(MasterId), MasterId);
        await using var _ = h.Db;

        Assert.Equal(CusDecActionStatus.NotClaimant, (await h.Service.CompleteAsync(SubId, OtherInProgress)).Status);
        Assert.Equal(CusDecActionStatus.AlreadyClaimed, (await h.Service.DisclaimAsync(SubId, OtherInProgress)).Status);
    }
}
