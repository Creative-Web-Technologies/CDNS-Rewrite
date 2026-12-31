using Cdns.Application.Feature.Cusdec;
using Cdns.Application.Feature.Subscriptions;
using Cdns.Application.Interfaces;
using Cdns.Domain.Entities.Company;
using Cdns.Domain.Entities.CusdecTables;
using Cdns.Domain.Enums;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Services.Cusdec;
using Microsoft.EntityFrameworkCore;

namespace Cdns.Infrastructure.Tests;

/// <summary>
/// The Complete and Reopen tests moved from CusDecServiceTests and CusDecCompletionRuleTests, on
/// PostgreSQL: both are now conditional updates, which the InMemory provider does not support.
/// The row is read back with AsNoTracking, because those updates do not refresh tracked entities.
/// </summary>
[Collection(ClaimPostgresCollection.Name)]
public class CusDecCompletePostgresTests
{
    private const int CompanyId = 1;
    private const long MemberOwner = 1;
    private const long OtherMember = 77;
    private const long MasterId = 10;
    private const long SubId = 100;

    private static readonly DateTimeOffset Now = new(2026, 11, 23, 6, 0, 0, TimeSpan.Zero);

    private sealed record Harness(CdnsDbContext Db, CusDecService Service);

    private static Harness NewHarness(ICurrentUser user, int subType = (int)SubscriptionTypeEnum.Declarant)
    {
        var db = ClaimPgDatabase.OpenFresh(ClaimPgDatabase.ConnectionString());
        var clock = new FakeBusinessClock(Now);
        var keys = FakeKeyServiceFactory.Create();

        ClaimSeed.Company(db, CompanyId, "Acme", "123456789");
        ClaimSeed.Company(db, 777, "Another Co", "777777777");
        ClaimSeed.Company(db, 999, "Declarant Co", "999999999");
        ClaimSeed.Member(db, MemberOwner, "Mandy", "Member", "m@t", MemberType.Member);
        ClaimSeed.Member(db, OtherMember, "Olly", "Other", "o@t", MemberType.Member);
        ClaimSeed.Member(db, MasterId, "Marty", "Master", "x@t", MemberType.CompanyMasterMember);
        ClaimSeed.Membership(db, keys, clock, SubId, MemberOwner, CompanyId, subType, MasterId);

        return new Harness(db, ClaimSeed.Service(db, user, clock, keys));
    }

    private static void AddStatus(CdnsDbContext db, string status) =>
        CusDecCurrentStatusTests.Add(db, 1, 5000, status, ClaimSeed.StatusBase, false);

    private static Task<CusDec> ReadAsync(CdnsDbContext db) =>
        db.CusDecs.AsNoTracking().SingleAsync(c => c.CusDecId == 1);

    [ClaimPostgresFact]
    public async Task Complete_ConsigneeIndependentOfDeclarant()
    {
        // Completing the consignee side must not touch the declarant columns.
        var h = NewHarness(new FakeCurrentUser(MemberOwner), subType: (int)SubscriptionTypeEnum.Consignee);
        await using var _ = h.Db;

        ClaimSeed.AddCusDec(h.Db, 1, consigneeCompanyId: CompanyId, declarantCompanyId: 999,
            consigneeClaimedBy: MemberOwner);
        AddStatus(h.Db, "Totally exited"); // completion rule match (exit)
        await h.Db.SaveChangesAsync();

        var r = await h.Service.CompleteAsync(SubId, 1);
        Assert.Equal(CusDecActionStatus.Ok, r.Status);

        var c = await ReadAsync(h.Db);
        Assert.Equal(MemberOwner, c!.ConsigneeCompletedById);
        Assert.Null(c.DeclarantCompletedById); // declarant side untouched
    }

    [ClaimPostgresFact]
    public async Task Complete_SetsColumnAndReturnsCompletedTab()
    {
        var h = NewHarness(new FakeCurrentUser(MemberOwner));
        await using var _ = h.Db;
        ClaimSeed.AddCusDec(h.Db, 1, declarantClaimedBy: MemberOwner);
        AddStatus(h.Db, "Totally exited"); // completion rule match (exit)
        await h.Db.SaveChangesAsync();

        var r = await h.Service.CompleteAsync(SubId, 1);
        Assert.Equal(CusDecActionStatus.Ok, r.Status);
        Assert.Equal("completed", r.Item!.Tab);
        Assert.Equal("Mandy Member", r.Item.CompletedByName);
        Assert.NotNull(r.Item.CompletedAt);

        // Verify persisted
        var c = await ReadAsync(h.Db);
        Assert.Equal(MemberOwner, c!.DeclarantCompletedById);
        Assert.NotNull(c.DeclarantCompletedDateTime);
    }

    [ClaimPostgresFact]
    public async Task Complete_IsIdempotent()
    {
        var h = NewHarness(new FakeCurrentUser(MemberOwner));
        await using var _ = h.Db;
        ClaimSeed.AddCusDec(h.Db, 1, declarantClaimedBy: MemberOwner);
        AddStatus(h.Db, "Totally exited");
        await h.Db.SaveChangesAsync();

        await h.Service.CompleteAsync(SubId, 1);
        var firstCompletedAt = (await ReadAsync(h.Db))!.DeclarantCompletedDateTime;

        Assert.NotNull(firstCompletedAt);

        Assert.Equal(CusDecActionStatus.Ok, (await h.Service.CompleteAsync(SubId, 1)).Status);
        Assert.Equal(firstCompletedAt, (await ReadAsync(h.Db))!.DeclarantCompletedDateTime);
    }

    [ClaimPostgresFact]
    public async Task Complete_RejectedWhenNotClaimed()
    {
        var h = NewHarness(new FakeCurrentUser(MemberOwner));
        await using var _ = h.Db;
        ClaimSeed.AddCusDec(h.Db, 1); // unclaimed
        await h.Db.SaveChangesAsync();

        var r = await h.Service.CompleteAsync(SubId, 1);
        Assert.Equal(CusDecActionStatus.NotClaimed, r.Status);
        Assert.Null((await ReadAsync(h.Db))!.DeclarantCompletedById);
    }

    [ClaimPostgresFact]
    public async Task Complete_RejectedWhenDisclaimed()
    {
        var h = NewHarness(new FakeCurrentUser(MemberOwner));
        await using var _ = h.Db;
        ClaimSeed.AddCusDec(h.Db, 1, declarantDisclaimedBy: MemberOwner);
        await h.Db.SaveChangesAsync();

        var r = await h.Service.CompleteAsync(SubId, 1);
        Assert.Equal(CusDecActionStatus.AlreadyDisclaimed, r.Status);
    }

    [ClaimPostgresFact]
    public async Task Reopen_ClearsCompletedFieldsAndReturnsToInProgress()
    {
        var h = NewHarness(new FakeCurrentUser(MemberOwner));
        await using var _ = h.Db;
        ClaimSeed.AddCusDec(h.Db, 1, declarantClaimedBy: MemberOwner, declarantCompletedBy: MemberOwner);
        await h.Db.SaveChangesAsync();

        var r = await h.Service.ReopenAsync(SubId, 1);
        Assert.Equal(CusDecActionStatus.Ok, r.Status);
        Assert.Equal("tracking", r.Item!.Tab);
        Assert.Equal("inprogress", r.Item.State);
        Assert.Null(r.Item.CompletedAt);

        var c = await ReadAsync(h.Db);
        Assert.Null(c!.DeclarantCompletedById);
        Assert.Null(c.DeclarantCompletedDateTime);
    }

    [ClaimPostgresFact]
    public async Task Reopen_IsNoopWhenNotCompleted()
    {
        var h = NewHarness(new FakeCurrentUser(MemberOwner));
        await using var _ = h.Db;
        ClaimSeed.AddCusDec(h.Db, 1, declarantClaimedBy: MemberOwner); // in-progress, not completed
        await h.Db.SaveChangesAsync();

        var r = await h.Service.ReopenAsync(SubId, 1);
        Assert.Equal(CusDecActionStatus.Ok, r.Status);
        Assert.Equal("inprogress", r.Item!.State); // still in-progress, unchanged
    }

    [ClaimPostgresFact]
    public async Task Reopen_RefusedForNonClaimant_NewRow()
    {
        // Only the claimant may reopen. An unclaimed (New) row is refused and unchanged.
        var h = NewHarness(new FakeCurrentUser(MemberOwner));
        await using var _ = h.Db;
        ClaimSeed.AddCusDec(h.Db, 1); // unclaimed, New
        await h.Db.SaveChangesAsync();

        var r = await h.Service.ReopenAsync(SubId, 1);
        Assert.Equal(CusDecActionStatus.NotClaimant, r.Status);
        Assert.Null((await ReadAsync(h.Db))!.DeclarantCompletedById);
    }

    [ClaimPostgresFact]
    public async Task Reopen_ConsigneeIndependentOfDeclarant()
    {
        // Reopening the consignee side must not touch the declarant columns.
        var h = NewHarness(new FakeCurrentUser(MemberOwner), subType: (int)SubscriptionTypeEnum.Consignee);
        await using var _ = h.Db;

        ClaimSeed.AddCusDec(h.Db, 1,
            consigneeCompanyId: CompanyId, declarantCompanyId: 999,
            consigneeClaimedBy: MemberOwner, declarantClaimedBy: MemberOwner,
            consigneeCompletedBy: MemberOwner, declarantCompletedBy: MemberOwner);
        await h.Db.SaveChangesAsync();

        var r = await h.Service.ReopenAsync(SubId, 1);
        Assert.Equal(CusDecActionStatus.Ok, r.Status);

        var c = await ReadAsync(h.Db);
        Assert.Null(c!.ConsigneeCompletedById);        // consignee side cleared
        Assert.Null(c.ConsigneeCompletedDateTime);
        Assert.Equal(MemberOwner, c.DeclarantCompletedById);  // declarant side untouched
        Assert.NotNull(c.DeclarantCompletedDateTime);
    }

    [ClaimPostgresFact]
    public async Task Complete_AnotherCompany_ReturnsNotFound()
    {
        var h = NewHarness(new FakeCurrentUser(MemberOwner));
        await using var _ = h.Db;
        ClaimSeed.AddCusDec(h.Db, 1, declarantCompanyId: 777); // different company
        await h.Db.SaveChangesAsync();

        var r = await h.Service.CompleteAsync(SubId, 1);
        Assert.Equal(SubscriptionAccessCode.Ok, r.Access);
        Assert.Equal(CusDecActionStatus.CusDecNotFound, r.Status);
    }

    [ClaimPostgresFact]
    public async Task Reopen_AnotherCompany_ReturnsNotFound()
    {
        var h = NewHarness(new FakeCurrentUser(MemberOwner));
        await using var _ = h.Db;
        ClaimSeed.AddCusDec(h.Db, 1, declarantCompanyId: 777); // different company
        await h.Db.SaveChangesAsync();

        var r = await h.Service.ReopenAsync(SubId, 1);
        Assert.Equal(SubscriptionAccessCode.Ok, r.Access);
        Assert.Equal(CusDecActionStatus.CusDecNotFound, r.Status);
    }

    [ClaimPostgresFact]
    public async Task Complete_Unclaimed_ConsigneeSide_ReturnsNotClaimed()
    {
        // Complete on an unclaimed CusDec returns NotClaimed (consignee side).
        // The declarant side is covered by the existing Complete_RejectedWhenNotClaimed test.
        var h = NewHarness(new FakeCurrentUser(MemberOwner), subType: (int)SubscriptionTypeEnum.Consignee);
        await using var _ = h.Db;
        ClaimSeed.AddCusDec(h.Db, 1, declarantCompanyId: 999, consigneeCompanyId: CompanyId); // visible but unclaimed
        await h.Db.SaveChangesAsync();

        var r = await h.Service.CompleteAsync(SubId, 1);
        Assert.Equal(CusDecActionStatus.NotClaimed, r.Status);
    }

    [ClaimPostgresFact]
    public async Task Complete_refused_when_no_rule_matches()
    {
        var h = NewHarness(new FakeCurrentUser(MemberOwner));
        await using var _ = h.Db;
        ClaimSeed.AddCusDec(h.Db, 1, declarantClaimedBy: MemberOwner);
        AddStatus(h.Db, "Registered");
        await h.Db.SaveChangesAsync();

        var r = await h.Service.CompleteAsync(SubId, 1);
        Assert.Equal(CusDecActionStatus.NotReadyToComplete, r.Status);
        Assert.Null((await ReadAsync(h.Db))!.DeclarantCompletedById);
    }

    [ClaimPostgresFact]
    public async Task Complete_succeeds_for_cancelled_match()
    {
        var h = NewHarness(new FakeCurrentUser(MemberOwner));
        await using var _ = h.Db;
        ClaimSeed.AddCusDec(h.Db, 1, declarantClaimedBy: MemberOwner);
        AddStatus(h.Db, "Cancelled");
        await h.Db.SaveChangesAsync();

        var r = await h.Service.CompleteAsync(SubId, 1);
        Assert.Equal(CusDecActionStatus.Ok, r.Status);
        Assert.Equal("completed", r.Item!.Tab);
    }

    [ClaimPostgresFact]
    public async Task Complete_refused_for_non_claimant()
    {
        var h = NewHarness(new FakeCurrentUser(MemberOwner));
        await using var _ = h.Db;
        ClaimSeed.AddCusDec(h.Db, 1, declarantClaimedBy: OtherMember);
        AddStatus(h.Db, "Totally exited");
        await h.Db.SaveChangesAsync();

        var r = await h.Service.CompleteAsync(SubId, 1);
        Assert.Equal(CusDecActionStatus.NotClaimant, r.Status);
        Assert.Null((await ReadAsync(h.Db))!.DeclarantCompletedById);
    }

    [ClaimPostgresFact]
    public async Task Complete_is_idempotent_even_if_the_rule_no_longer_matches()
    {
        var h = NewHarness(new FakeCurrentUser(MemberOwner));
        await using var _ = h.Db;
        ClaimSeed.AddCusDec(h.Db, 1, declarantClaimedBy: MemberOwner, declarantCompletedBy: MemberOwner);
        AddStatus(h.Db, "Registered");
        await h.Db.SaveChangesAsync();

        var r = await h.Service.CompleteAsync(SubId, 1);
        Assert.Equal(CusDecActionStatus.Ok, r.Status);
    }

    [ClaimPostgresFact]
    public async Task Reopen_allowed_for_claimant()
    {
        var h = NewHarness(new FakeCurrentUser(MemberOwner));
        await using var _ = h.Db;
        ClaimSeed.AddCusDec(h.Db, 1, declarantClaimedBy: MemberOwner, declarantCompletedBy: MemberOwner);
        await h.Db.SaveChangesAsync();

        var r = await h.Service.ReopenAsync(SubId, 1);
        Assert.Equal(CusDecActionStatus.Ok, r.Status);
        Assert.Null((await ReadAsync(h.Db))!.DeclarantCompletedById);
    }

    [ClaimPostgresFact]
    public async Task Reopen_refused_for_non_claimant_and_row_unchanged()
    {
        var h = NewHarness(new FakeCurrentUser(MemberOwner));
        await using var _ = h.Db;
        ClaimSeed.AddCusDec(h.Db, 1, declarantClaimedBy: OtherMember, declarantCompletedBy: OtherMember);
        await h.Db.SaveChangesAsync();

        var r = await h.Service.ReopenAsync(SubId, 1);
        Assert.Equal(CusDecActionStatus.NotClaimant, r.Status);
        Assert.Equal(OtherMember, (await ReadAsync(h.Db))!.DeclarantCompletedById);
    }
}
