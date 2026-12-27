using Cdns.Application.Feature.Cusdec;
using Cdns.Application.Feature.Dashboard;
using Cdns.Application.Feature.Subscriptions;
using Cdns.Application.Interfaces;
using Cdns.Domain.Entities.Company;
using Cdns.Domain.Entities.CompanySubscriptionManagement;
using Cdns.Domain.Entities.CusdecTables;
using Cdns.Domain.Entities.MemberSignupTables;
using Cdns.Domain.Enums;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Services.Cusdec;
using Cdns.Infrastructure.Services.Dashboard;
using Microsoft.EntityFrameworkCore;

namespace Cdns.Infrastructure.Tests;

/// <summary>
/// Completion rule end to end, against the in-memory provider: the list, detail and
/// timeline flags, the Complete and Reopen guards, both status tables, hidden rows,
/// office scope, a rule inserted at run time, and the dashboard exit count.
/// </summary>
public class CusDecCompletionRuleTests
{
    private const int CompanyId = 1;
    private const long MemberOwner = 1;
    private const long OtherMember = 77;
    private const long SubId = 100;
    private const string Tin = "123456789";

    private static readonly DateTimeOffset Now = new(2026, 11, 23, 6, 0, 0, TimeSpan.Zero);
    private static readonly DateTime StatusBase = new(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);
    private static long _nextId = 5000;

    private sealed class Harness
    {
        public required CdnsDbContext Db { get; init; }
        public required FakeBusinessClock Clock { get; init; }
        public required IMemberSubscriptionKeyService Keys { get; init; }
        public required CusDecService Service { get; init; }
    }

    private static Harness NewHarness(string name, long user = MemberOwner)
    {
        var db = TestHelpers.CreateDb(name);
        var clock = new FakeBusinessClock(Now);
        var keys = FakeKeyServiceFactory.Create();
        var currentUser = new FakeCurrentUser(user);

        db.Companies.Add(new Company
        {
            CompanyId = CompanyId, CompanyName = "Acme", TinNumber = Tin,
            IsDeleted = false, CompanyStatusEnum = (int)CompanyStatusEnum.Active,
        });
        db.Members.Add(new Member { MemberId = MemberOwner, FirstName = "Mandy", LastName = "Member",
            Email = "m@t", MemberType = MemberType.Member });
        db.Members.Add(new Member { MemberId = OtherMember, FirstName = "Olly", LastName = "Other",
            Email = "o@t", MemberType = MemberType.Member });

        var sub = new MemberSubscription
        {
            MemberSubscriptionId = SubId, MemberId = MemberOwner, CompanyId = CompanyId,
            CompanyMasterMemberId = 10,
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

        return new Harness
        {
            Db = db, Clock = clock, Keys = keys,
            Service = new CusDecService(db, currentUser, clock,
                TestHelpers.SubscriptionScope(db, currentUser, keys, clock)),
        };
    }

    /// <summary>A declaration on the declarant side, optionally claimed by someone.</summary>
    private static void AddCusDec(CdnsDbContext db, long id, long? claimedBy = MemberOwner,
        string? office = "COL", long? completedBy = null, DateTime? completedAt = null)
    {
        db.CusDecs.Add(new CusDec
        {
            CusDecId = id,
            CusDecNumber = $"CD-{id}",
            DeclarantCompanyId = CompanyId,
            DeclarantTinNumber = Tin,
            DeclarantCompanyName = "Decl Co",
            ConsigneeCompanyName = "Cons Co",
            DeclarantClaimedById = claimedBy,
            DeclarantClaimedDateTime = claimedBy is null ? null : StatusBase,
            DeclarantCompletedById = completedBy,
            DeclarantCompletedDateTime = completedBy is null ? null : (completedAt ?? StatusBase),
            CusDecDate = StatusBase,
            OfficeCode = office,
            GlobalIdentity = Guid.NewGuid(),
            CusDecExternalSystemNumber = id,
        });
    }

    private static void AddStatus(CdnsDbContext db, long cusDecId, string status, DateTime at,
        bool inspect = false, bool isHidden = false, string? mappedCdns = null)
    {
        var id = _nextId++;
        if (mappedCdns is not null)
            db.CusDecStatusMappings.Add(new CusDecStatusMapping
            {
                CusDecStatusMappingId = (int)id,
                AsycudaStatus = status,
                CdnsStatus = mappedCdns,
                IsShow = !isHidden,
            });

        if (inspect)
            db.CusDecInspectStatuses.Add(new CusDecInspectStatus
            {
                CusDecInspectStatusId = id, CusDecId = cusDecId,
                Status = status, StatusDateTime = at, TableName = "inspect",
            });
        else
            db.CusDecStatuses.Add(new CusDecStatus
            {
                CusDecStatusId = id, CusDecId = cusDecId,
                Status = status, StatusDateTime = at, TableName = "normal",
            });
    }

    private static CusDecListQuery TrackingQuery() =>
        new("tracking", "inprogress", null, null, null, null, null, 1, 10, null, null, null);

    // ── List flags ───────────────────────────────────────────────────────────

    [Fact]
    public async Task Totally_exited_allows_complete_and_marks_exited()
    {
        var h = NewHarness(nameof(Totally_exited_allows_complete_and_marks_exited));
        await using var _ = h.Db;
        AddCusDec(h.Db, 1);
        AddStatus(h.Db, 1, "Totally exited", StatusBase);
        await h.Db.SaveChangesAsync();

        var item = Assert.Single((await h.Service.GetCusDecsAsync(SubId, TrackingQuery())).Value!.Items);
        Assert.True(item.IsExited);
        Assert.True(item.CanComplete);
    }

    [Fact]
    public async Task Case_and_spaces_are_ignored_in_the_stored_status()
    {
        var h = NewHarness(nameof(Case_and_spaces_are_ignored_in_the_stored_status));
        await using var _ = h.Db;
        AddCusDec(h.Db, 1);
        AddStatus(h.Db, 1, "  totally EXITED ", StatusBase);
        await h.Db.SaveChangesAsync();

        var item = Assert.Single((await h.Service.GetCusDecsAsync(SubId, TrackingQuery())).Value!.Items);
        Assert.True(item.IsExited);
        Assert.True(item.CanComplete);
    }

    [Fact]
    public async Task Partially_exited_does_not_allow_complete()
    {
        var h = NewHarness(nameof(Partially_exited_does_not_allow_complete));
        await using var _ = h.Db;
        AddCusDec(h.Db, 1);
        AddStatus(h.Db, 1, "Partially exited", StatusBase);
        await h.Db.SaveChangesAsync();

        var item = Assert.Single((await h.Service.GetCusDecsAsync(SubId, TrackingQuery())).Value!.Items);
        Assert.False(item.IsExited);
        Assert.False(item.CanComplete);
    }

    [Fact]
    public async Task Rule_inserted_at_runtime_applies_without_restart()
    {
        var h = NewHarness(nameof(Rule_inserted_at_runtime_applies_without_restart));
        await using var _ = h.Db;
        AddCusDec(h.Db, 1);
        AddStatus(h.Db, 1, "Left port", StatusBase);
        await h.Db.SaveChangesAsync();

        var before = Assert.Single((await h.Service.GetCusDecsAsync(SubId, TrackingQuery())).Value!.Items);
        Assert.False(before.CanComplete);

        // A new row added by hand, with no code change and no restart.
        h.Db.CusDecCompletionRules.Add(new CusDecCompletionRule
        {
            StatusValue = "Left port", OfficeCode = "", CountsAsExit = true,
        });
        await h.Db.SaveChangesAsync();

        var after = Assert.Single((await h.Service.GetCusDecsAsync(SubId, TrackingQuery())).Value!.Items);
        Assert.True(after.IsExited);
        Assert.True(after.CanComplete);
    }

    [Fact]
    public async Task Cancelled_allows_complete_but_is_not_exited()
    {
        var h = NewHarness(nameof(Cancelled_allows_complete_but_is_not_exited));
        await using var _ = h.Db;
        AddCusDec(h.Db, 1);
        AddStatus(h.Db, 1, "Cancelled", StatusBase);
        await h.Db.SaveChangesAsync();

        var item = Assert.Single((await h.Service.GetCusDecsAsync(SubId, TrackingQuery())).Value!.Items);
        Assert.False(item.IsExited);
        Assert.True(item.CanComplete);
    }

    [Fact]
    public async Task Inspection_table_status_counts()
    {
        var h = NewHarness(nameof(Inspection_table_status_counts));
        await using var _ = h.Db;
        AddCusDec(h.Db, 1);
        AddStatus(h.Db, 1, "Totally exited", StatusBase, inspect: true);
        await h.Db.SaveChangesAsync();

        var item = Assert.Single((await h.Service.GetCusDecsAsync(SubId, TrackingQuery())).Value!.Items);
        Assert.True(item.IsExited);
        Assert.True(item.CanComplete);
    }

    [Fact]
    public async Task Hidden_row_still_counts()
    {
        var h = NewHarness(nameof(Hidden_row_still_counts));
        await using var _ = h.Db;
        AddCusDec(h.Db, 1);
        AddStatus(h.Db, 1, "Totally exited", StatusBase, isHidden: true, mappedCdns: "Totally exited");
        await h.Db.SaveChangesAsync();

        var item = Assert.Single((await h.Service.GetCusDecsAsync(SubId, TrackingQuery())).Value!.Items);
        Assert.True(item.IsExited);
    }

    [Fact]
    public async Task Office_scoped_rule_matches_only_its_office()
    {
        var h = NewHarness(nameof(Office_scoped_rule_matches_only_its_office));
        await using var _ = h.Db;
        h.Db.CusDecCompletionRules.Add(new CusDecCompletionRule
        {
            StatusValue = "EX", OfficeCode = "COL", CountsAsExit = true,
        });
        AddCusDec(h.Db, 1, office: "COL");
        AddCusDec(h.Db, 2, office: "KTM");
        AddStatus(h.Db, 1, "EX", StatusBase);
        AddStatus(h.Db, 2, "EX", StatusBase);
        await h.Db.SaveChangesAsync();

        var items = (await h.Service.GetCusDecsAsync(SubId, TrackingQuery())).Value!.Items
            .ToDictionary(i => i.CusDecId);
        Assert.True(items[1].CanComplete);
        Assert.False(items[2].CanComplete);
    }

    // ── Complete guard ───────────────────────────────────────────────────────

    [Fact]
    public async Task Complete_refused_when_no_rule_matches()
    {
        var h = NewHarness(nameof(Complete_refused_when_no_rule_matches));
        await using var _ = h.Db;
        AddCusDec(h.Db, 1);
        AddStatus(h.Db, 1, "Registered", StatusBase);
        await h.Db.SaveChangesAsync();

        var r = await h.Service.CompleteAsync(SubId, 1);
        Assert.Equal(CusDecActionStatus.NotReadyToComplete, r.Status);
        Assert.Null((await h.Db.CusDecs.FindAsync(1L))!.DeclarantCompletedById);
    }

    [Fact]
    public async Task Complete_succeeds_for_cancelled_match()
    {
        var h = NewHarness(nameof(Complete_succeeds_for_cancelled_match));
        await using var _ = h.Db;
        AddCusDec(h.Db, 1);
        AddStatus(h.Db, 1, "Cancelled", StatusBase);
        await h.Db.SaveChangesAsync();

        var r = await h.Service.CompleteAsync(SubId, 1);
        Assert.Equal(CusDecActionStatus.Ok, r.Status);
        Assert.Equal("completed", r.Item!.Tab);
    }

    [Fact]
    public async Task Complete_refused_for_non_claimant()
    {
        var h = NewHarness(nameof(Complete_refused_for_non_claimant));
        await using var _ = h.Db;
        AddCusDec(h.Db, 1, claimedBy: OtherMember);
        AddStatus(h.Db, 1, "Totally exited", StatusBase);
        await h.Db.SaveChangesAsync();

        var r = await h.Service.CompleteAsync(SubId, 1);
        Assert.Equal(CusDecActionStatus.NotClaimant, r.Status);
        Assert.Null((await h.Db.CusDecs.FindAsync(1L))!.DeclarantCompletedById);
    }

    [Fact]
    public async Task Complete_is_idempotent_even_if_the_rule_no_longer_matches()
    {
        var h = NewHarness(nameof(Complete_is_idempotent_even_if_the_rule_no_longer_matches));
        await using var _ = h.Db;
        AddCusDec(h.Db, 1, completedBy: MemberOwner, completedAt: StatusBase);
        AddStatus(h.Db, 1, "Registered", StatusBase);
        await h.Db.SaveChangesAsync();

        var r = await h.Service.CompleteAsync(SubId, 1);
        Assert.Equal(CusDecActionStatus.Ok, r.Status);
    }

    // ── Reopen guard ─────────────────────────────────────────────────────────

    [Fact]
    public async Task Reopen_allowed_for_claimant()
    {
        var h = NewHarness(nameof(Reopen_allowed_for_claimant));
        await using var _ = h.Db;
        AddCusDec(h.Db, 1, completedBy: MemberOwner);
        await h.Db.SaveChangesAsync();

        var r = await h.Service.ReopenAsync(SubId, 1);
        Assert.Equal(CusDecActionStatus.Ok, r.Status);
        Assert.Null((await h.Db.CusDecs.FindAsync(1L))!.DeclarantCompletedById);
    }

    [Fact]
    public async Task Reopen_refused_for_non_claimant_and_row_unchanged()
    {
        var h = NewHarness(nameof(Reopen_refused_for_non_claimant_and_row_unchanged));
        await using var _ = h.Db;
        AddCusDec(h.Db, 1, claimedBy: OtherMember, completedBy: OtherMember);
        await h.Db.SaveChangesAsync();

        var r = await h.Service.ReopenAsync(SubId, 1);
        Assert.Equal(CusDecActionStatus.NotClaimant, r.Status);
        Assert.Equal(OtherMember, (await h.Db.CusDecs.FindAsync(1L))!.DeclarantCompletedById);
    }

    [Fact]
    public async Task Completed_list_row_shows_reopen_only_to_claimant()
    {
        var h = NewHarness(nameof(Completed_list_row_shows_reopen_only_to_claimant));
        await using var _ = h.Db;
        AddCusDec(h.Db, 1, completedBy: MemberOwner);
        AddCusDec(h.Db, 2, claimedBy: OtherMember, completedBy: OtherMember);
        await h.Db.SaveChangesAsync();

        var completed = new CusDecListQuery("completed", "all", null, null, null, null, null, 1, 10,
            null, null, null);
        var items = (await h.Service.GetCusDecsAsync(SubId, completed)).Value!.Items
            .ToDictionary(i => i.CusDecId);
        Assert.True(items[1].CanReopen);
        // A colleague's completed row is visible to a Member, but the Member cannot reopen it.
        Assert.False(items[2].CanReopen);
    }

    // ── Timeline flags ───────────────────────────────────────────────────────

    [Fact]
    public async Task Timeline_canComplete_true_for_claimant_with_match_only()
    {
        var h = NewHarness(nameof(Timeline_canComplete_true_for_claimant_with_match_only));
        await using var _ = h.Db;
        AddCusDec(h.Db, 1);
        AddStatus(h.Db, 1, "Totally exited", StatusBase);
        AddCusDec(h.Db, 2, claimedBy: OtherMember);
        AddStatus(h.Db, 2, "Totally exited", StatusBase);
        AddCusDec(h.Db, 3);
        AddStatus(h.Db, 3, "Registered", StatusBase);
        await h.Db.SaveChangesAsync();

        var mine = (await h.Service.GetCusDecTimelineAsync(SubId, 1)).Value!;
        Assert.True(mine.IsExited);
        Assert.True(mine.CanComplete);

        // A colleague's claim is visible to a Member: it is exited, but the Member cannot complete it.
        var others = (await h.Service.GetCusDecTimelineAsync(SubId, 2)).Value!;
        Assert.True(others.IsExited);
        Assert.False(others.CanComplete);

        var noMatch = (await h.Service.GetCusDecTimelineAsync(SubId, 3)).Value!;
        Assert.False(noMatch.IsExited);
        Assert.False(noMatch.CanComplete);
    }

    // ── Dashboard exit count (Member dashboard, same rule) ───────────────────

    [Fact]
    public async Task Dashboard_counts_exit_from_inspection_table_and_not_cancelled()
    {
        var h = NewHarness(nameof(Dashboard_counts_exit_from_inspection_table_and_not_cancelled));
        await using var _ = h.Db;
        AddCusDec(h.Db, 1);
        AddStatus(h.Db, 1, "Totally exited", new DateTime(2026, 6, 10, 0, 0, 0, DateTimeKind.Utc), inspect: true);
        AddCusDec(h.Db, 2);
        AddStatus(h.Db, 2, "Cancelled", new DateTime(2026, 6, 11, 0, 0, 0, DateTimeKind.Utc), mappedCdns: "Cancelled");
        await h.Db.SaveChangesAsync();

        var dashboard = new MemberDashboardService(h.Db, new FakeCurrentUser(MemberOwner), h.Clock,
            TestHelpers.AccessService(h.Db, h.Clock, h.Keys));
        var summary = await dashboard.GetSummaryAsync();

        // The fixture sets no RegistrationDate, so the clearance card skips this declaration.
        Assert.Equal(0, summary.Clearances.Declarations);
        Assert.Equal(1, summary.CusDecs.Exited);
        Assert.Equal(1, summary.CusDecs.Cancelled);
        // An exit alone no longer counts; the member must complete it.
        Assert.Equal(0, summary.MonthlyCompleted.Single(m => m.Month == 6).Count);
    }
}
