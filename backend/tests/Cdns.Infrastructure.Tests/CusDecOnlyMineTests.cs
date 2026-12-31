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

// ── OnlyMine filter ("Claimed by me" / "Disclaimed by me") ────────────────────
// The toggle is on for tracking All and In progress, Completed and Disclaimed.
// It is hidden on tracking New, and the server ignores it there.

public class CusDecOnlyMineTests
{
    private const int CompanyId  = 1;
    private const long MeId      = 1;   // the signed-in member
    private const long OtherId   = 2;   // another member of the same company
    private const long SubId     = 100;

    private static readonly DateTimeOffset Now       = new(2026, 11, 23, 6, 0, 0, TimeSpan.Zero);
    private static readonly DateTime       StatusBase = new(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);

    private sealed class Harness
    {
        public required CdnsDbContext Db      { get; init; }
        public required CusDecService Service { get; init; }
    }

    private static Harness Build(string name, long memberId = MeId,
        int subType = (int)SubscriptionTypeEnum.Declarant, bool asMaster = false)
    {
        var db    = TestHelpers.CreateDb(name);
        var clock = new FakeBusinessClock(Now);
        var keys  = FakeKeyServiceFactory.Create();
        ICurrentUser user = asMaster ? new FakeMasterUser(memberId) : new FakeCurrentUser(memberId);

        db.Companies.Add(new Company
        {
            CompanyId = CompanyId, CompanyName = "Acme", TinNumber = "111",
            IsDeleted = false, CompanyStatusEnum = (int)CompanyStatusEnum.Active,
        });
        db.Members.Add(new Member
        {
            MemberId = MeId, FirstName = "Me", LastName = "Member",
            Email = "me@t", MemberType = MemberType.Member,
        });
        db.Members.Add(new Member
        {
            MemberId = OtherId, FirstName = "Other", LastName = "Member",
            Email = "other@t", MemberType = MemberType.Member,
        });

        var sub = new MemberSubscription
        {
            MemberSubscriptionId = SubId, MemberId = memberId, CompanyId = CompanyId,
            CompanyMasterMemberId = memberId,
            MemberSubscriptionStatusEnum = (int)MemberSubscriptionStatusEnum.Activate,
            ExpiryDate = clock.StartOfToday().AddDays(30), PaidAmount = 0m,
            SubscriptionTypeEnum   = subType,
            SubscriptionActionTypeEnum = (int)SubscriptionActionTypeEnum.General,
            SubscriptionName = "Gold", NoOfActiveDuration = 1,
            SubscriptionDurationTypeEnum = (int)SubscriptionDurationTypeEnum.Months,
            SubscriptionRequestId = 0, SubscriptionId = 0,
        };
        db.MemberSubscriptions.Add(sub);
        db.SaveChanges();
        sub.Key = keys.Generate(sub);
        db.SaveChanges();

        return new Harness
        {
            Db      = db,
            Service = new CusDecService(db, user, clock, TestHelpers.SubscriptionScope(db, user, keys, clock)),
        };
    }

    private static CusDec AddDeclarant(CdnsDbContext db, long id,
        long? claimedBy = null, long? disclaimedBy = null, long? completedBy = null,
        DateTime? cusDecDate = null)
    {
        var c = new CusDec
        {
            CusDecId = id, CusDecNumber = $"CD-{id}",
            DeclarantCompanyId = CompanyId, ConsigneeCompanyId = null,
            DeclarantClaimedById      = claimedBy,
            DeclarantClaimedDateTime  = claimedBy    is null ? null : StatusBase,
            DeclarantDisclaimedById   = disclaimedBy,
            DeclarantDisclaimedDateTime = disclaimedBy is null ? null : StatusBase,
            DeclarantCompletedById    = completedBy,
            DeclarantCompletedDateTime = completedBy is null ? null : StatusBase,
            CusDecDate = cusDecDate ?? StatusBase,
            OfficeCode = "COL", GlobalIdentity = Guid.NewGuid(),
            CusDecExternalSystemNumber = id,
            DeclarantCompanyName = "Decl Co", ConsigneeCompanyName = "Cons Co",
        };
        db.CusDecs.Add(c);
        return c;
    }

    private static CusDec AddConsignee(CdnsDbContext db, long id,
        long? claimedBy = null, long? disclaimedBy = null, long? completedBy = null)
    {
        var c = new CusDec
        {
            CusDecId = id, CusDecNumber = $"CD-{id}",
            DeclarantCompanyId = 999, ConsigneeCompanyId = CompanyId,
            ConsigneeClaimedById       = claimedBy,
            ConsigneeClaimedDateTime   = claimedBy    is null ? null : StatusBase,
            ConsigneeDisclaimedById    = disclaimedBy,
            ConsigneeDisclaimedDateTime = disclaimedBy is null ? null : StatusBase,
            ConsigneeCompletedById     = completedBy,
            ConsigneeCompletedDateTime = completedBy  is null ? null : StatusBase,
            CusDecDate = StatusBase,
            OfficeCode = "COL", GlobalIdentity = Guid.NewGuid(),
            CusDecExternalSystemNumber = id,
            DeclarantCompanyName = "Decl Co", ConsigneeCompanyName = "Cons Co",
        };
        db.CusDecs.Add(c);
        return c;
    }

    private static CusDecListQuery Q(string tab, string state = "all", bool onlyMine = false,
        string? office = null, string? search = null, int page = 1, int pageSize = 10)
        => new(tab, state, search, office, null, null, null, page, pageSize,
               null, null, null, onlyMine);

    // ── Declarant side ────────────────────────────────────────────────────────

    [Fact]
    public async Task Declarant_InProgress_OnlyMine_ExcludesOtherMembersClaims()
    {
        var h = Build(nameof(Declarant_InProgress_OnlyMine_ExcludesOtherMembersClaims));
        await using var _ = h.Db;

        AddDeclarant(h.Db, 1, claimedBy: MeId);       // mine
        AddDeclarant(h.Db, 2, claimedBy: OtherId);     // other member's claim
        await h.Db.SaveChangesAsync();

        var on  = (await h.Service.GetCusDecsAsync(SubId, Q("tracking", "inprogress", onlyMine: true))).Value!;
        var off = (await h.Service.GetCusDecsAsync(SubId, Q("tracking", "inprogress", onlyMine: false))).Value!;

        Assert.Equal(new long[] { 1 }, on.Items.Select(i => i.CusDecId).ToArray());
        Assert.Equal(2, off.TotalCount);
    }

    [Fact]
    public async Task Declarant_InProgress_OnlyMine_TotalCountMatchesPaging()
    {
        // TotalCount and paging must both reflect the filtered result.
        var h = Build(nameof(Declarant_InProgress_OnlyMine_TotalCountMatchesPaging));
        await using var _ = h.Db;

        AddDeclarant(h.Db, 1, claimedBy: MeId);
        AddDeclarant(h.Db, 2, claimedBy: MeId);
        AddDeclarant(h.Db, 3, claimedBy: OtherId);
        await h.Db.SaveChangesAsync();

        var page1 = (await h.Service.GetCusDecsAsync(SubId,
            Q("tracking", "inprogress", onlyMine: true, page: 1, pageSize: 1))).Value!;
        Assert.Equal(2, page1.TotalCount);   // total reflects filter
        Assert.Single(page1.Items);          // page has 1 item

        var page2 = (await h.Service.GetCusDecsAsync(SubId,
            Q("tracking", "inprogress", onlyMine: true, page: 2, pageSize: 1))).Value!;
        Assert.Equal(2, page2.TotalCount);
        Assert.Single(page2.Items);
    }

    [Fact]
    public async Task Declarant_Disclaimed_OnlyMine_ExcludesOtherMembersDisclaimers()
    {
        var h = Build(nameof(Declarant_Disclaimed_OnlyMine_ExcludesOtherMembersDisclaimers));
        await using var _ = h.Db;

        AddDeclarant(h.Db, 1, disclaimedBy: MeId);
        AddDeclarant(h.Db, 2, disclaimedBy: OtherId);
        await h.Db.SaveChangesAsync();

        var on  = (await h.Service.GetCusDecsAsync(SubId, Q("disclaimed", onlyMine: true))).Value!;
        var off = (await h.Service.GetCusDecsAsync(SubId, Q("disclaimed", onlyMine: false))).Value!;

        Assert.Equal(new long[] { 1 }, on.Items.Select(i => i.CusDecId).ToArray());
        Assert.Equal(2, off.TotalCount);
    }

    // ── Consignee side ────────────────────────────────────────────────────────

    [Fact]
    public async Task Consignee_InProgress_OnlyMine_UsesConsigneeClaimedById()
    {
        // The filter must read ConsigneeClaimedById, not DeclarantClaimedById.
        // AcknowledgeAsync writes ConsigneeClaimedById = _currentUser.MemberId for a
        // consignee subscription (CusDecService.cs:245–246).
        var h = Build(nameof(Consignee_InProgress_OnlyMine_UsesConsigneeClaimedById),
            subType: (int)SubscriptionTypeEnum.Consignee);
        await using var _ = h.Db;

        AddConsignee(h.Db, 1, claimedBy: MeId);
        AddConsignee(h.Db, 2, claimedBy: OtherId);
        await h.Db.SaveChangesAsync();

        var on = (await h.Service.GetCusDecsAsync(SubId, Q("tracking", "inprogress", onlyMine: true))).Value!;
        Assert.Equal(new long[] { 1 }, on.Items.Select(i => i.CusDecId).ToArray());
    }

    [Fact]
    public async Task Consignee_Disclaimed_OnlyMine_UsesConsigneeDisclaimedById()
    {
        // DisclaimAsync writes ConsigneeDisclaimedById = _currentUser.MemberId for a
        // consignee subscription (CusDecService.cs:279).
        var h = Build(nameof(Consignee_Disclaimed_OnlyMine_UsesConsigneeDisclaimedById),
            subType: (int)SubscriptionTypeEnum.Consignee);
        await using var _ = h.Db;

        AddConsignee(h.Db, 1, disclaimedBy: MeId);
        AddConsignee(h.Db, 2, disclaimedBy: OtherId);
        await h.Db.SaveChangesAsync();

        var on = (await h.Service.GetCusDecsAsync(SubId, Q("disclaimed", onlyMine: true))).Value!;
        Assert.Equal(new long[] { 1 }, on.Items.Select(i => i.CusDecId).ToArray());
    }

    // ── Combined with search and office ──────────────────────────────────────

    [Fact]
    public async Task OnlyMine_CombinesWithSearch()
    {
        var h = Build(nameof(OnlyMine_CombinesWithSearch));
        await using var _ = h.Db;

        AddDeclarant(h.Db, 1, claimedBy: MeId);       // mine, no special number
        AddDeclarant(h.Db, 2, claimedBy: MeId);        // mine — number has "FIND"
        h.Db.CusDecs.Local.First(c => c.CusDecId == 2).CusDecNumber = "FIND-002";
        AddDeclarant(h.Db, 3, claimedBy: OtherId);     // other member, number has "FIND"
        h.Db.CusDecs.Local.First(c => c.CusDecId == 3).CusDecNumber = "FIND-003";
        await h.Db.SaveChangesAsync();

        var r = (await h.Service.GetCusDecsAsync(SubId,
            Q("tracking", "inprogress", onlyMine: true, search: "FIND"))).Value!;
        Assert.Equal(new long[] { 2 }, r.Items.Select(i => i.CusDecId).ToArray());
    }

    [Fact]
    public async Task OnlyMine_CombinesWithOffice()
    {
        var h = Build(nameof(OnlyMine_CombinesWithOffice));
        await using var _ = h.Db;

        AddDeclarant(h.Db, 1, claimedBy: MeId);        // mine, office COL (default)
        var c2 = AddDeclarant(h.Db, 2, claimedBy: MeId);
        c2.OfficeCode = "GAL";                           // mine, different office
        AddDeclarant(h.Db, 3, claimedBy: OtherId);      // other, office COL
        await h.Db.SaveChangesAsync();

        var r = (await h.Service.GetCusDecsAsync(SubId,
            Q("tracking", "inprogress", onlyMine: true, office: "COL"))).Value!;
        Assert.Equal(new long[] { 1 }, r.Items.Select(i => i.CusDecId).ToArray());
    }

    // ── Ignored on other views ────────────────────────────────────────────────

    [Fact]
    public async Task OnlyMine_AppliesOnTrackingAll()
    {
        var h = Build(nameof(OnlyMine_AppliesOnTrackingAll));
        await using var _ = h.Db;

        AddDeclarant(h.Db, 1);                          // new, unclaimed: not mine
        AddDeclarant(h.Db, 2, claimedBy: OtherId);      // in progress, other: not mine
        AddDeclarant(h.Db, 3, claimedBy: MeId);         // in progress, mine
        await h.Db.SaveChangesAsync();

        var on  = (await h.Service.GetCusDecsAsync(SubId, Q("tracking", "all", onlyMine: true))).Value!;
        var off = (await h.Service.GetCusDecsAsync(SubId, Q("tracking", "all", onlyMine: false))).Value!;
        Assert.Equal(new long[] { 3 }, on.Items.Select(i => i.CusDecId).ToArray());
        Assert.Equal(1, on.TotalCount);
        Assert.Equal(3, off.TotalCount);                 // toggle off shows the company side
    }

    [Fact]
    public async Task OnlyMine_IgnoredOnTrackingNew()
    {
        var h = Build(nameof(OnlyMine_IgnoredOnTrackingNew));
        await using var _ = h.Db;

        AddDeclarant(h.Db, 1);    // new
        AddDeclarant(h.Db, 2);    // new
        await h.Db.SaveChangesAsync();

        var r = (await h.Service.GetCusDecsAsync(SubId, Q("tracking", "new", onlyMine: true))).Value!;
        Assert.Equal(2, r.TotalCount);
    }

    [Fact]
    public async Task OnlyMine_AppliesOnCompleted()
    {
        var h = Build(nameof(OnlyMine_AppliesOnCompleted));
        await using var _ = h.Db;

        AddDeclarant(h.Db, 1, claimedBy: MeId,    completedBy: MeId);
        AddDeclarant(h.Db, 2, claimedBy: OtherId,  completedBy: OtherId);
        await h.Db.SaveChangesAsync();

        var on = (await h.Service.GetCusDecsAsync(SubId, Q("completed", onlyMine: true))).Value!;
        Assert.Equal(new long[] { 1 }, on.Items.Select(i => i.CusDecId).ToArray());
        Assert.Equal(1, on.TotalCount);
    }

    [Fact]
    public async Task Consignee_Completed_OnlyMine_UsesConsigneeClaimedById()
    {
        var h = Build(nameof(Consignee_Completed_OnlyMine_UsesConsigneeClaimedById),
            subType: (int)SubscriptionTypeEnum.Consignee);
        await using var _ = h.Db;

        AddConsignee(h.Db, 1, claimedBy: MeId,   completedBy: MeId);
        AddConsignee(h.Db, 2, claimedBy: OtherId, completedBy: OtherId);
        await h.Db.SaveChangesAsync();

        var on = (await h.Service.GetCusDecsAsync(SubId, Q("completed", onlyMine: true))).Value!;
        Assert.Equal(new long[] { 1 }, on.Items.Select(i => i.CusDecId).ToArray());
    }

    [Fact]
    public async Task OnlyMine_OnTrackingNew_IsIgnored()
    {
        // The toggle is hidden on New; the server does not apply it there either.
        var h = Build(nameof(OnlyMine_OnTrackingNew_IsIgnored));
        await using var _ = h.Db;

        AddDeclarant(h.Db, 1);                          // new
        AddDeclarant(h.Db, 2, claimedBy: OtherId);      // other's claim: not in New anyway
        await h.Db.SaveChangesAsync();

        var r = (await h.Service.GetCusDecsAsync(SubId, Q("tracking", "new", onlyMine: true))).Value!;
        Assert.Equal(new long[] { 1 }, r.Items.Select(i => i.CusDecId).ToArray());
    }

    [Fact]
    public async Task OnlyMine_WithNoMatches_ReturnsZeroTotal()
    {
        // Empty state: the toggle is on and the member has no matching declarations.
        var h = Build(nameof(OnlyMine_WithNoMatches_ReturnsZeroTotal));
        await using var _ = h.Db;

        AddDeclarant(h.Db, 1, claimedBy: OtherId);
        await h.Db.SaveChangesAsync();

        var r = (await h.Service.GetCusDecsAsync(SubId, Q("tracking", "inprogress", onlyMine: true))).Value!;
        Assert.Equal(0, r.TotalCount);
        Assert.Empty(r.Items);
    }

    // ── Badge counts follow the toggle and match the list total for each badge ──

    // Same dataset on both sides: 1 and 8 unclaimed; 2 claimed by me; 3 completed by me;
    // 4 disclaimed by me; 5 claimed by other; 6 completed by other; 7 disclaimed by other.
    private static void AddMixedDeclarant(CdnsDbContext db)
    {
        AddDeclarant(db, 1);
        AddDeclarant(db, 2, claimedBy: MeId);
        AddDeclarant(db, 3, claimedBy: MeId, completedBy: MeId);
        AddDeclarant(db, 4, disclaimedBy: MeId);
        AddDeclarant(db, 5, claimedBy: OtherId);
        AddDeclarant(db, 6, claimedBy: OtherId, completedBy: OtherId);
        AddDeclarant(db, 7, disclaimedBy: OtherId);
        AddDeclarant(db, 8);
    }

    private static void AddMixedConsignee(CdnsDbContext db)
    {
        AddConsignee(db, 1);
        AddConsignee(db, 2, claimedBy: MeId);
        AddConsignee(db, 3, claimedBy: MeId, completedBy: MeId);
        AddConsignee(db, 4, disclaimedBy: MeId);
        AddConsignee(db, 5, claimedBy: OtherId);
        AddConsignee(db, 6, claimedBy: OtherId, completedBy: OtherId);
        AddConsignee(db, 7, disclaimedBy: OtherId);
        AddConsignee(db, 8);
    }

    // Each badge must equal the total of the list it opens, with and without the toggle.
    private static async Task AssertBadgesMatchListsAsync(Harness h, bool onlyMine)
    {
        var counts = (await h.Service.GetSubscriptionStripAsync(SubId, onlyMine)).Value!.Counts;

        async Task<int> Total(string tab, string state, bool mine) =>
            (await h.Service.GetCusDecsAsync(SubId, Q(tab, state, onlyMine: mine))).Value!.TotalCount;

        // Tracking All opens the list with the toggle applied: with it on, only my claims.
        var allTotal = await Total("tracking", "all", onlyMine);
        Assert.Equal(allTotal, onlyMine ? counts.TrackingInProgress : counts.TrackingNew + counts.TrackingInProgress);

        // In progress and Completed and Disclaimed follow the toggle.
        Assert.Equal(await Total("tracking", "inprogress", onlyMine), counts.TrackingInProgress);
        Assert.Equal(await Total("completed", "all", onlyMine), counts.Completed);
        Assert.Equal(await Total("disclaimed", "all", onlyMine), counts.Disclaimed);

        // New is ignored by the toggle: its badge equals the list with or without it.
        Assert.Equal(await Total("tracking", "new", false), counts.TrackingNew);
        Assert.Equal(await Total("tracking", "new", true), counts.TrackingNew);
    }

    [Fact]
    public async Task Declarant_Badges_ToggleOff_MatchLists()
    {
        var h = Build(nameof(Declarant_Badges_ToggleOff_MatchLists));
        await using var _ = h.Db;
        AddMixedDeclarant(h.Db);
        await h.Db.SaveChangesAsync();

        await AssertBadgesMatchListsAsync(h, onlyMine: false);

        var counts = (await h.Service.GetSubscriptionStripAsync(SubId)).Value!.Counts;
        Assert.Equal(2, counts.TrackingNew);        // 1, 8
        Assert.Equal(2, counts.TrackingInProgress); // 2, 5
        Assert.Equal(2, counts.Completed);          // 3, 6
        Assert.Equal(2, counts.Disclaimed);         // 4, 7
    }

    [Fact]
    public async Task Declarant_Badges_ToggleOn_CountOnlyMine_MatchLists()
    {
        var h = Build(nameof(Declarant_Badges_ToggleOn_CountOnlyMine_MatchLists));
        await using var _ = h.Db;
        AddMixedDeclarant(h.Db);
        await h.Db.SaveChangesAsync();

        await AssertBadgesMatchListsAsync(h, onlyMine: true);

        var counts = (await h.Service.GetSubscriptionStripAsync(SubId, onlyMine: true)).Value!.Counts;
        Assert.Equal(2, counts.TrackingNew);        // New unchanged
        Assert.Equal(1, counts.TrackingInProgress); // 2 only
        Assert.Equal(1, counts.Completed);          // 3 only
        Assert.Equal(1, counts.Disclaimed);         // 4 only
    }

    [Fact]
    public async Task Consignee_Badges_ToggleOff_MatchLists()
    {
        var h = Build(nameof(Consignee_Badges_ToggleOff_MatchLists), subType: (int)SubscriptionTypeEnum.Consignee);
        await using var _ = h.Db;
        AddMixedConsignee(h.Db);
        await h.Db.SaveChangesAsync();

        await AssertBadgesMatchListsAsync(h, onlyMine: false);
    }

    [Fact]
    public async Task Consignee_Badges_ToggleOn_CountOnlyMine_MatchLists()
    {
        var h = Build(nameof(Consignee_Badges_ToggleOn_CountOnlyMine_MatchLists), subType: (int)SubscriptionTypeEnum.Consignee);
        await using var _ = h.Db;
        AddMixedConsignee(h.Db);
        await h.Db.SaveChangesAsync();

        await AssertBadgesMatchListsAsync(h, onlyMine: true);

        var counts = (await h.Service.GetSubscriptionStripAsync(SubId, onlyMine: true)).Value!.Counts;
        Assert.Equal(1, counts.TrackingInProgress); // 2 only
        Assert.Equal(1, counts.Completed);          // 3 only
        Assert.Equal(1, counts.Disclaimed);         // 4 only
    }

    [Theory]
    [InlineData((int)SubscriptionTypeEnum.Declarant, false)]
    [InlineData((int)SubscriptionTypeEnum.Declarant, true)]
    [InlineData((int)SubscriptionTypeEnum.Consignee, false)]
    [InlineData((int)SubscriptionTypeEnum.Consignee, true)]
    public async Task Badge_New_LeavesOutCompletedButNeverClaimed(int subType, bool asMaster)
    {
        var h = Build($"{nameof(Badge_New_LeavesOutCompletedButNeverClaimed)}-{subType}-{asMaster}",
            subType: subType, asMaster: asMaster);
        await using var _ = h.Db;
        if (subType == (int)SubscriptionTypeEnum.Declarant)
        {
            AddDeclarant(h.Db, 1);
            AddDeclarant(h.Db, 2, completedBy: OtherId); // completed, never claimed
        }
        else
        {
            AddConsignee(h.Db, 1);
            AddConsignee(h.Db, 2, completedBy: OtherId);
        }
        await h.Db.SaveChangesAsync();

        await AssertBadgesMatchListsAsync(h, onlyMine: false);

        var counts = (await h.Service.GetSubscriptionStripAsync(SubId)).Value!.Counts;
        Assert.Equal(1, counts.TrackingNew);
    }
}
