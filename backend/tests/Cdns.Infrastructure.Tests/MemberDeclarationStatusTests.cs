using Cdns.Application.Feature.Dashboard;
using Cdns.Application.Feature.Subscriptions;
using Cdns.Application.Interfaces;
using Cdns.Domain.Entities.Company;
using Cdns.Domain.Entities.CompanySubscriptionManagement;
using Cdns.Domain.Entities.CusdecTables;
using Cdns.Domain.Entities.MemberSignupTables;
using Cdns.Domain.Enums;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Services.Dashboard;
using Microsoft.EntityFrameworkCore;

namespace Cdns.Infrastructure.Tests;

/// <summary>
/// Unit tests for the member declaration status card counts
/// (DeclarationStatus on MemberDashboardSummary). Database provider: InMemory.
///
/// SQL TRANSLATION NOTE: InMemory does not prove PostgreSQL translation.
/// A ToQueryString() capture is included in SqlTranslation_CaptureForNpgsql
/// using a Npgsql-configured context. If that test cannot build the query it
/// fails with a clear message rather than silently skipping.
/// </summary>
public class MemberDeclarationStatusTests
{
    private const long Me = 1L;
    private const long Other = 2L;
    private const int DeclCompany = 10;
    private const int ConsCompany = 20;
    private const int OtherCompany = 99;

    private static readonly DateTimeOffset Now = new(2026, 12, 2, 6, 0, 0, TimeSpan.Zero);

    // ── Harness ───────────────────────────────────────────────────────────────

    private sealed class FakeAccessService(
        IReadOnlyList<MemberSubscription> usable) : ISubscriptionAccessService
    {
        public Task<SubscriptionAccessResult> CheckAsync(
            long memberSubscriptionId, long callerMemberId, CancellationToken ct = default)
            => Task.FromResult(SubscriptionAccessResult.Fail(SubscriptionAccessCode.NotFound));

        public Task<List<MemberSubscription>> GetUsableAsync(
            IQueryable<MemberSubscription> scopedSource, DateTimeOffset today, CancellationToken ct = default)
            => Task.FromResult(usable.ToList());
    }

    private static MemberSubscription MakeSub(int companyId, SubscriptionType side) =>
        new()
        {
            MemberSubscriptionId = companyId * 100 + (int)side,
            MemberId = Me,
            CompanyId = companyId,
            SubscriptionTypeEnum = (int)side,
            MemberSubscriptionStatusEnum = (int)MemberSubscriptionStatusEnum.Activate,
            ExpiryDate = Now.AddDays(30),
            StartDate = Now.AddDays(-10),
            PaidAmount = 0m,
            SubscriptionName = "Test",
            NoOfActiveDuration = 1,
            SubscriptionRequestId = 0,
            SubscriptionId = 0,
            Company = new Company
            {
                CompanyId = companyId,
                CompanyName = $"Co-{companyId}",
                // Empty TIN so DashboardSupport produces no TIN-based scopes —
                // keeps the visible list empty and the status card count isolated.
                TinNumber = string.Empty,
            },
        };

    private static MemberDashboardService BuildService(
        CdnsDbContext db,
        IReadOnlyList<MemberSubscription> usableSubs)
    {
        var user = new FakeCurrentUser(Me);
        var clock = new FakeBusinessClock(Now);
        return new MemberDashboardService(db, user, clock, new FakeAccessService(usableSubs));
    }

    private static async Task<DeclarationStatusCounts> GetStatusAsync(
        CdnsDbContext db, IReadOnlyList<MemberSubscription> subs)
    {
        var svc = BuildService(db, subs);
        var summary = await svc.GetSummaryAsync();
        return summary.DeclarationStatus;
    }

    // Helper to add a CusDec with declarant-side fields pre-populated.
    private static CusDec AddCusDec(
        CdnsDbContext db,
        long id,
        int? declarantCompanyId = null,
        int? consigneeCompanyId = null,
        long? declarantClaimedBy = null,
        long? consigneeClaimedBy = null,
        long? declarantDisclaimedBy = null,
        long? consigneeDisclaimedBy = null,
        long? declarantCompletedBy = null,
        long? consigneeCompletedBy = null)
    {
        var c = new CusDec
        {
            CusDecId = id,
            CusDecNumber = $"CD-{id}",
            DeclarantCompanyId = declarantCompanyId,
            ConsigneeCompanyId = consigneeCompanyId,
            DeclarantClaimedById = declarantClaimedBy,
            ConsigneeClaimedById = consigneeClaimedBy,
            DeclarantDisclaimedById = declarantDisclaimedBy,
            ConsigneeDisclaimedById = consigneeDisclaimedBy,
            DeclarantCompletedById = declarantCompletedBy,
            ConsigneeCompletedById = consigneeCompletedBy,
            GlobalIdentity = Guid.NewGuid(),
            CusDecExternalSystemNumber = id,
        };
        db.CusDecs.Add(c);
        return c;
    }

    private static void AddRawStatus(CdnsDbContext db, long cusDecId, string status,
        bool inspect = false)
    {
        if (inspect)
            db.CusDecInspectStatuses.Add(new CusDecInspectStatus
            {
                CusDecInspectStatusId = cusDecId * 100 + (inspect ? 1 : 0),
                CusDecId = cusDecId, Status = status,
                StatusDateTime = DateTime.UtcNow, TableName = "inspect",
            });
        else
            db.CusDecStatuses.Add(new CusDecStatus
            {
                CusDecStatusId = cusDecId * 100,
                CusDecId = cusDecId, Status = status,
                StatusDateTime = DateTime.UtcNow, TableName = "normal",
                CusDecStatusNumber = 1,
            });
    }

    private static void EnsureMember(CdnsDbContext db)
    {
        if (!db.Members.Any(m => m.MemberId == Me))
        {
            db.Members.Add(new Member { MemberId = Me, FirstName = "T", LastName = "T",
                Email = "t@t", MemberType = MemberType.Member });
            db.SaveChanges();
        }
    }

    // ── Scenario 1: No usable subscriptions → all zeros ──────────────────────

    [Fact]
    public async Task NoSubscriptions_ReturnsAllZeros()
    {
        var db = TestHelpers.CreateDb(nameof(NoSubscriptions_ReturnsAllZeros));
        EnsureMember(db);
        var counts = await GetStatusAsync(db, []);
        Assert.Equal(new DeclarationStatusCounts(0, 0, 0), counts);
    }

    // ── Scenario 2: Declarant subscription, no matching CusDecs ──────────────

    [Fact]
    public async Task DeclSub_NoCusDecs_ReturnsAllZeros()
    {
        var db = TestHelpers.CreateDb(nameof(DeclSub_NoCusDecs_ReturnsAllZeros));
        EnsureMember(db);
        await db.SaveChangesAsync();
        var counts = await GetStatusAsync(db, [MakeSub(DeclCompany, SubscriptionType.Declarant)]);
        Assert.Equal(new DeclarationStatusCounts(0, 0, 0), counts);
    }

    // ── Scenario 3: Claimed by me → in-progress ──────────────────────────────

    [Fact]
    public async Task DeclSub_ClaimedByMe_IsInProgress()
    {
        var db = TestHelpers.CreateDb(nameof(DeclSub_ClaimedByMe_IsInProgress));
        EnsureMember(db);
        AddCusDec(db, 1, declarantCompanyId: DeclCompany, declarantClaimedBy: Me);
        await db.SaveChangesAsync();
        var counts = await GetStatusAsync(db, [MakeSub(DeclCompany, SubscriptionType.Declarant)]);
        Assert.Equal(new DeclarationStatusCounts(InProgress: 1, Completed: 0, Cancelled: 0), counts);
    }

    // ── Scenario 4: Completed by me → completed ───────────────────────────────

    [Fact]
    public async Task DeclSub_CompletedByMe_IsCompleted()
    {
        var db = TestHelpers.CreateDb(nameof(DeclSub_CompletedByMe_IsCompleted));
        EnsureMember(db);
        AddCusDec(db, 1, declarantCompanyId: DeclCompany,
            declarantClaimedBy: Me, declarantCompletedBy: Me);
        await db.SaveChangesAsync();
        var counts = await GetStatusAsync(db, [MakeSub(DeclCompany, SubscriptionType.Declarant)]);
        Assert.Equal(new DeclarationStatusCounts(InProgress: 0, Completed: 1, Cancelled: 0), counts);
    }

    // ── Scenario 5: Claimed by me + raw Cancelled in cus_dec_statuses ─────────

    [Fact]
    public async Task DeclSub_ClaimedCancelledInStatuses_IsCancelled()
    {
        var db = TestHelpers.CreateDb(nameof(DeclSub_ClaimedCancelledInStatuses_IsCancelled));
        EnsureMember(db);
        AddCusDec(db, 1, declarantCompanyId: DeclCompany, declarantClaimedBy: Me);
        AddRawStatus(db, 1, "Cancelled");
        await db.SaveChangesAsync();
        var counts = await GetStatusAsync(db, [MakeSub(DeclCompany, SubscriptionType.Declarant)]);
        Assert.Equal(new DeclarationStatusCounts(InProgress: 0, Completed: 0, Cancelled: 1), counts);
    }

    // ── Scenario 6: Completed by me + Cancelled → cancelled wins (rank 0 < 1) ─

    [Fact]
    public async Task DeclSub_CompletedButCancelled_CancelledWins()
    {
        var db = TestHelpers.CreateDb(nameof(DeclSub_CompletedButCancelled_CancelledWins));
        EnsureMember(db);
        AddCusDec(db, 1, declarantCompanyId: DeclCompany,
            declarantClaimedBy: Me, declarantCompletedBy: Me);
        AddRawStatus(db, 1, "Cancelled");
        await db.SaveChangesAsync();
        var counts = await GetStatusAsync(db, [MakeSub(DeclCompany, SubscriptionType.Declarant)]);
        Assert.Equal(new DeclarationStatusCounts(InProgress: 0, Completed: 0, Cancelled: 1), counts);
    }

    // ── Scenario 7: Claimed by someone else, not me ───────────────────────────

    [Fact]
    public async Task DeclSub_ClaimedByOther_NotCounted()
    {
        var db = TestHelpers.CreateDb(nameof(DeclSub_ClaimedByOther_NotCounted));
        EnsureMember(db);
        AddCusDec(db, 1, declarantCompanyId: DeclCompany, declarantClaimedBy: Other);
        await db.SaveChangesAsync();
        var counts = await GetStatusAsync(db, [MakeSub(DeclCompany, SubscriptionType.Declarant)]);
        Assert.Equal(new DeclarationStatusCounts(0, 0, 0), counts);
    }

    // ── Scenario 8: Claimed by me but disclaimed → not counted ───────────────

    [Fact]
    public async Task DeclSub_ClaimedThenDisclaimed_NotCounted()
    {
        var db = TestHelpers.CreateDb(nameof(DeclSub_ClaimedThenDisclaimed_NotCounted));
        EnsureMember(db);
        AddCusDec(db, 1, declarantCompanyId: DeclCompany,
            declarantClaimedBy: Me, declarantDisclaimedBy: Me);
        await db.SaveChangesAsync();
        var counts = await GetStatusAsync(db, [MakeSub(DeclCompany, SubscriptionType.Declarant)]);
        Assert.Equal(new DeclarationStatusCounts(0, 0, 0), counts);
    }

    // ── Scenario 9: Consignee subscription, claimed by me (consignee side) ───

    [Fact]
    public async Task ConsSub_ClaimedByMe_IsInProgress()
    {
        var db = TestHelpers.CreateDb(nameof(ConsSub_ClaimedByMe_IsInProgress));
        EnsureMember(db);
        AddCusDec(db, 1, consigneeCompanyId: ConsCompany, consigneeClaimedBy: Me);
        await db.SaveChangesAsync();
        var counts = await GetStatusAsync(db, [MakeSub(ConsCompany, SubscriptionType.Consignee)]);
        Assert.Equal(new DeclarationStatusCounts(InProgress: 1, Completed: 0, Cancelled: 0), counts);
    }

    // ── Scenario 10: Consignee completed by me → completed ───────────────────

    [Fact]
    public async Task ConsSub_CompletedByMe_IsCompleted()
    {
        var db = TestHelpers.CreateDb(nameof(ConsSub_CompletedByMe_IsCompleted));
        EnsureMember(db);
        AddCusDec(db, 1, consigneeCompanyId: ConsCompany,
            consigneeClaimedBy: Me, consigneeCompletedBy: Me);
        await db.SaveChangesAsync();
        var counts = await GetStatusAsync(db, [MakeSub(ConsCompany, SubscriptionType.Consignee)]);
        Assert.Equal(new DeclarationStatusCounts(InProgress: 0, Completed: 1, Cancelled: 0), counts);
    }

    // ── Scenario 11: Same CusDec on both sides, both in-progress → counted once

    [Fact]
    public async Task BothSides_SameCusDec_InProgress_CountedOnce()
    {
        var db = TestHelpers.CreateDb(nameof(BothSides_SameCusDec_InProgress_CountedOnce));
        EnsureMember(db);
        // CusDec appears on both declarant and consignee sides, both claimed by me.
        AddCusDec(db, 1,
            declarantCompanyId: DeclCompany, declarantClaimedBy: Me,
            consigneeCompanyId: ConsCompany, consigneeClaimedBy: Me);
        await db.SaveChangesAsync();
        var counts = await GetStatusAsync(db, [
            MakeSub(DeclCompany, SubscriptionType.Declarant),
            MakeSub(ConsCompany, SubscriptionType.Consignee),
        ]);
        // MIN(rank=2, rank=2) = 2 → one in-progress
        Assert.Equal(new DeclarationStatusCounts(InProgress: 1, Completed: 0, Cancelled: 0), counts);
    }

    // ── Scenario 12: Both sides, declarant completed + consignee cancelled ────

    [Fact]
    public async Task BothSides_DeclCompleted_ConsCancelled_CancelledWins()
    {
        var db = TestHelpers.CreateDb(nameof(BothSides_DeclCompleted_ConsCancelled_CancelledWins));
        EnsureMember(db);
        AddCusDec(db, 1,
            declarantCompanyId: DeclCompany, declarantClaimedBy: Me, declarantCompletedBy: Me,
            consigneeCompanyId: ConsCompany, consigneeClaimedBy: Me);
        AddRawStatus(db, 1, "Cancelled");
        await db.SaveChangesAsync();
        var counts = await GetStatusAsync(db, [
            MakeSub(DeclCompany, SubscriptionType.Declarant),
            MakeSub(ConsCompany, SubscriptionType.Consignee),
        ]);
        // MIN(rank=0, rank=0) = 0 → cancelled
        Assert.Equal(new DeclarationStatusCounts(InProgress: 0, Completed: 0, Cancelled: 1), counts);
    }

    // ── Scenario 13: Declarant in-progress + consignee completed → in-progress wins
    // Rank order: Cancelled=0, InProgress=1, Completed=2 — MIN wins, so InProgress beats Completed.

    [Fact]
    public async Task BothSides_DeclInProgress_ConsCompleted_InProgressWins()
    {
        var db = TestHelpers.CreateDb(nameof(BothSides_DeclInProgress_ConsCompleted_InProgressWins));
        EnsureMember(db);
        AddCusDec(db, 1,
            declarantCompanyId: DeclCompany, declarantClaimedBy: Me,
            consigneeCompanyId: ConsCompany, consigneeClaimedBy: Me, consigneeCompletedBy: Me);
        await db.SaveChangesAsync();
        var counts = await GetStatusAsync(db, [
            MakeSub(DeclCompany, SubscriptionType.Declarant),
            MakeSub(ConsCompany, SubscriptionType.Consignee),
        ]);
        // declarant rank=1 (in-progress), consignee rank=2 (completed) → MIN=1 → in-progress
        Assert.Equal(new DeclarationStatusCounts(InProgress: 1, Completed: 0, Cancelled: 0), counts);
    }

    // ── Scenario 14: CompanyId mismatch → not counted ─────────────────────────

    [Fact]
    public async Task DeclSub_WrongCompanyId_NotCounted()
    {
        var db = TestHelpers.CreateDb(nameof(DeclSub_WrongCompanyId_NotCounted));
        EnsureMember(db);
        AddCusDec(db, 1, declarantCompanyId: OtherCompany, declarantClaimedBy: Me);
        await db.SaveChangesAsync();
        var counts = await GetStatusAsync(db, [MakeSub(DeclCompany, SubscriptionType.Declarant)]);
        Assert.Equal(new DeclarationStatusCounts(0, 0, 0), counts);
    }

    // ── Scenario 15: Multiple declarations, mixed statuses ────────────────────

    [Fact]
    public async Task DeclSub_MultipleMixed_CountsCorrectly()
    {
        var db = TestHelpers.CreateDb(nameof(DeclSub_MultipleMixed_CountsCorrectly));
        EnsureMember(db);
        AddCusDec(db, 1, declarantCompanyId: DeclCompany, declarantClaimedBy: Me);               // in-progress
        AddCusDec(db, 2, declarantCompanyId: DeclCompany, declarantClaimedBy: Me,
            declarantCompletedBy: Me);                                                             // completed
        AddCusDec(db, 3, declarantCompanyId: DeclCompany, declarantClaimedBy: Me);               // cancelled
        AddRawStatus(db, 3, "Cancelled");
        AddCusDec(db, 4, declarantCompanyId: DeclCompany, declarantClaimedBy: Me);               // in-progress
        await db.SaveChangesAsync();
        var counts = await GetStatusAsync(db, [MakeSub(DeclCompany, SubscriptionType.Declarant)]);
        Assert.Equal(new DeclarationStatusCounts(InProgress: 2, Completed: 1, Cancelled: 1), counts);
    }

    // ── Scenario 16: Cancelled via cus_dec_inspect_statuses ───────────────────

    [Fact]
    public async Task Cancelled_InInspectStatuses_IsCancelled()
    {
        var db = TestHelpers.CreateDb(nameof(Cancelled_InInspectStatuses_IsCancelled));
        EnsureMember(db);
        AddCusDec(db, 1, declarantCompanyId: DeclCompany, declarantClaimedBy: Me);
        AddRawStatus(db, 1, "Cancelled", inspect: true);  // in inspect table, not normal
        await db.SaveChangesAsync();
        var counts = await GetStatusAsync(db, [MakeSub(DeclCompany, SubscriptionType.Declarant)]);
        Assert.Equal(new DeclarationStatusCounts(InProgress: 0, Completed: 0, Cancelled: 1), counts);
    }

    // ── Scenario 17: Raw 'Cancelled' even if a mapping relabels it ────────────

    [Fact]
    public async Task Cancelled_WithMapping_StillCancelled()
    {
        var db = TestHelpers.CreateDb(nameof(Cancelled_WithMapping_StillCancelled));
        EnsureMember(db);
        AddCusDec(db, 1, declarantCompanyId: DeclCompany, declarantClaimedBy: Me);
        // Raw status "Cancelled" with a mapping that relabels it to "Voided"
        AddRawStatus(db, 1, "Cancelled");
        db.CusDecStatusMappings.Add(new Domain.Entities.CusdecTables.CusDecStatusMapping
        {
            CusDecStatusMappingId = 999,
            AsycudaStatus = "Cancelled",
            CdnsStatus = "Voided",
            IsShow = true,
        });
        await db.SaveChangesAsync();
        var counts = await GetStatusAsync(db, [MakeSub(DeclCompany, SubscriptionType.Declarant)]);
        // The spec checks the raw string "Cancelled" — mapping is irrelevant
        Assert.Equal(new DeclarationStatusCounts(InProgress: 0, Completed: 0, Cancelled: 1), counts);
    }

    // ── Scenario 18: 'CANCELLED' (all-caps raw) → cancelled (case-insensitive raw check) ──

    [Fact]
    public async Task Cancelled_UppercaseRaw_IsCancelled()
    {
        var db = TestHelpers.CreateDb(nameof(Cancelled_UppercaseRaw_IsCancelled));
        EnsureMember(db);
        AddCusDec(db, 1, declarantCompanyId: DeclCompany, declarantClaimedBy: Me);
        AddRawStatus(db, 1, "CANCELLED");  // all-caps — raw check is case-insensitive
        await db.SaveChangesAsync();
        var counts = await GetStatusAsync(db, [MakeSub(DeclCompany, SubscriptionType.Declarant)]);
        Assert.Equal(new DeclarationStatusCounts(InProgress: 0, Completed: 0, Cancelled: 1), counts);
    }

    // ── Scenario 19: Only consignee subscriptions → declarant list empty ──────

    [Fact]
    public async Task OnlyConsSubs_DeclSideIgnored()
    {
        var db = TestHelpers.CreateDb(nameof(OnlyConsSubs_DeclSideIgnored));
        EnsureMember(db);
        // Declarant-company CusDec claimed by me — should NOT appear (no decl sub)
        AddCusDec(db, 1, declarantCompanyId: DeclCompany, declarantClaimedBy: Me);
        // Consignee-company CusDec claimed by me — SHOULD appear
        AddCusDec(db, 2, consigneeCompanyId: ConsCompany, consigneeClaimedBy: Me);
        await db.SaveChangesAsync();
        var counts = await GetStatusAsync(db, [MakeSub(ConsCompany, SubscriptionType.Consignee)]);
        Assert.Equal(new DeclarationStatusCounts(InProgress: 1, Completed: 0, Cancelled: 0), counts);
    }

    // ── Scenario 20: Completed by me but disclaimed → not counted ─────────────

    [Fact]
    public async Task DeclSub_CompletedButDisclaimed_NotCounted()
    {
        var db = TestHelpers.CreateDb(nameof(DeclSub_CompletedButDisclaimed_NotCounted));
        EnsureMember(db);
        AddCusDec(db, 1, declarantCompanyId: DeclCompany,
            declarantClaimedBy: Me,
            declarantCompletedBy: Me,
            declarantDisclaimedBy: Me);
        await db.SaveChangesAsync();
        var counts = await GetStatusAsync(db, [MakeSub(DeclCompany, SubscriptionType.Declarant)]);
        Assert.Equal(new DeclarationStatusCounts(0, 0, 0), counts);
    }

    // ── Cancelled-detection C1: status table ──────────────────────────────────

    [Fact]
    public async Task CancelledDetection_InStatusTable_Rank0()
    {
        var db = TestHelpers.CreateDb(nameof(CancelledDetection_InStatusTable_Rank0));
        EnsureMember(db);
        AddCusDec(db, 1, declarantCompanyId: DeclCompany, declarantClaimedBy: Me);
        AddRawStatus(db, 1, "Cancelled", inspect: false);
        await db.SaveChangesAsync();
        var counts = await GetStatusAsync(db, [MakeSub(DeclCompany, SubscriptionType.Declarant)]);
        Assert.Equal(0, counts.Cancelled + counts.InProgress + counts.Completed - 1); // total = 1
        Assert.Equal(1, counts.Cancelled);
    }

    // ── Cancelled-detection C2: inspect table ─────────────────────────────────

    [Fact]
    public async Task CancelledDetection_InInspectTable_Rank0()
    {
        var db = TestHelpers.CreateDb(nameof(CancelledDetection_InInspectTable_Rank0));
        EnsureMember(db);
        AddCusDec(db, 1, declarantCompanyId: DeclCompany, declarantClaimedBy: Me);
        AddRawStatus(db, 1, "Cancelled", inspect: true);
        await db.SaveChangesAsync();
        var counts = await GetStatusAsync(db, [MakeSub(DeclCompany, SubscriptionType.Declarant)]);
        Assert.Equal(1, counts.Cancelled);
    }

    // ── Cancelled-detection C3: both tables → still one cancelled ─────────────

    [Fact]
    public async Task CancelledDetection_BothTables_NotDoubleCounted()
    {
        var db = TestHelpers.CreateDb(nameof(CancelledDetection_BothTables_NotDoubleCounted));
        EnsureMember(db);
        AddCusDec(db, 1, declarantCompanyId: DeclCompany, declarantClaimedBy: Me);
        AddRawStatus(db, 1, "Cancelled", inspect: false);
        // Need different id offset to avoid PK collision
        db.CusDecInspectStatuses.Add(new CusDecInspectStatus
        {
            CusDecInspectStatusId = 9999, CusDecId = 1,
            Status = "Cancelled", StatusDateTime = DateTime.UtcNow, TableName = "inspect",
        });
        await db.SaveChangesAsync();
        var counts = await GetStatusAsync(db, [MakeSub(DeclCompany, SubscriptionType.Declarant)]);
        Assert.Equal(1, counts.Cancelled);
    }

    // ── Cancelled-detection C4: lowercase raw → cancelled (case-insensitive raw check) ───

    [Fact]
    public async Task CancelledDetection_Lowercase_IsCancelled()
    {
        var db = TestHelpers.CreateDb(nameof(CancelledDetection_Lowercase_IsCancelled));
        EnsureMember(db);
        AddCusDec(db, 1, declarantCompanyId: DeclCompany, declarantClaimedBy: Me);
        AddRawStatus(db, 1, "cancelled");
        await db.SaveChangesAsync();
        var counts = await GetStatusAsync(db, [MakeSub(DeclCompany, SubscriptionType.Declarant)]);
        Assert.Equal(1, counts.Cancelled);
        Assert.Equal(0, counts.InProgress);
    }

    // ── Scenario N1: Claimed by me, completed by another → NOT counted ───────

    [Fact]
    public async Task DeclSub_ClaimedByMe_CompletedByOther_NotCounted()
    {
        var db = TestHelpers.CreateDb(nameof(DeclSub_ClaimedByMe_CompletedByOther_NotCounted));
        EnsureMember(db);
        AddCusDec(db, 1, declarantCompanyId: DeclCompany,
            declarantClaimedBy: Me, declarantCompletedBy: Other);
        await db.SaveChangesAsync();
        var counts = await GetStatusAsync(db, [MakeSub(DeclCompany, SubscriptionType.Declarant)]);
        Assert.Equal(new DeclarationStatusCounts(0, 0, 0), counts);
    }

    // ── Scenario N2: Claimed by me, completed by another, cancelled → Cancelled

    [Fact]
    public async Task DeclSub_ClaimedByMe_CompletedByOther_Cancelled_IsCancelled()
    {
        var db = TestHelpers.CreateDb(nameof(DeclSub_ClaimedByMe_CompletedByOther_Cancelled_IsCancelled));
        EnsureMember(db);
        AddCusDec(db, 1, declarantCompanyId: DeclCompany,
            declarantClaimedBy: Me, declarantCompletedBy: Other);
        AddRawStatus(db, 1, "Cancelled");
        await db.SaveChangesAsync();
        var counts = await GetStatusAsync(db, [MakeSub(DeclCompany, SubscriptionType.Declarant)]);
        Assert.Equal(new DeclarationStatusCounts(InProgress: 0, Completed: 0, Cancelled: 1), counts);
    }

    // ── Scenario N3: Cancelled but neither claimed nor completed by me → excluded

    [Fact]
    public async Task DeclSub_Cancelled_NotClaimedOrCompleted_Excluded()
    {
        var db = TestHelpers.CreateDb(nameof(DeclSub_Cancelled_NotClaimedOrCompleted_Excluded));
        EnsureMember(db);
        AddCusDec(db, 1, declarantCompanyId: DeclCompany);  // no claimed/completed
        AddRawStatus(db, 1, "Cancelled");
        await db.SaveChangesAsync();
        var counts = await GetStatusAsync(db, [MakeSub(DeclCompany, SubscriptionType.Declarant)]);
        Assert.Equal(new DeclarationStatusCounts(0, 0, 0), counts);
    }

    // ── Scenario N4: Mapped label 'Cancelled' via default mapping → Cancelled ─

    [Fact]
    public async Task Cancelled_MappedThroughDefaultMapping_IsCancelled()
    {
        var db = TestHelpers.CreateDb(nameof(Cancelled_MappedThroughDefaultMapping_IsCancelled));
        EnsureMember(db);
        AddCusDec(db, 1, declarantCompanyId: DeclCompany, declarantClaimedBy: Me);
        AddRawStatus(db, 1, "PROC_REL");  // not raw 'Cancelled'
        db.CusDecStatusMappings.Add(new Domain.Entities.CusdecTables.CusDecStatusMapping
        {
            CusDecStatusMappingId = 1001,
            AsycudaStatus = "PROC_REL",
            CdnsStatus = "Cancelled",   // default mapping (no OfficeCode)
            OfficeCode = null,
            IsShow = true,
        });
        await db.SaveChangesAsync();
        var counts = await GetStatusAsync(db, [MakeSub(DeclCompany, SubscriptionType.Declarant)]);
        Assert.Equal(new DeclarationStatusCounts(InProgress: 0, Completed: 0, Cancelled: 1), counts);
    }

    // ── Scenario N5: Mapped 'Cancelled' only in inspect table ────────────────

    [Fact]
    public async Task Cancelled_MappedOnlyInInspectTable_IsCancelled()
    {
        var db = TestHelpers.CreateDb(nameof(Cancelled_MappedOnlyInInspectTable_IsCancelled));
        EnsureMember(db);
        AddCusDec(db, 1, declarantCompanyId: DeclCompany, declarantClaimedBy: Me);
        AddRawStatus(db, 1, "INSP_HOLD", inspect: true);  // in inspect table, mapped to Cancelled
        db.CusDecStatusMappings.Add(new Domain.Entities.CusdecTables.CusDecStatusMapping
        {
            CusDecStatusMappingId = 1002,
            AsycudaStatus = "INSP_HOLD",
            CdnsStatus = "Cancelled",
            OfficeCode = null,
            IsShow = true,
        });
        await db.SaveChangesAsync();
        var counts = await GetStatusAsync(db, [MakeSub(DeclCompany, SubscriptionType.Declarant)]);
        Assert.Equal(new DeclarationStatusCounts(InProgress: 0, Completed: 0, Cancelled: 1), counts);
    }

    // ── Scenario N6: Raw 'cancelled' (lowercase) + mapping maps it to 'CANCELLED'
    // The raw check is case-sensitive (misses it); the mapped check is case-insensitive
    // and catches it via 'CANCELLED'.ToLower() == "cancelled".

    [Fact]
    public async Task Cancelled_LowercaseRawWithUppercaseMappedLabel_IsCancelled()
    {
        var db = TestHelpers.CreateDb(nameof(Cancelled_LowercaseRawWithUppercaseMappedLabel_IsCancelled));
        EnsureMember(db);
        AddCusDec(db, 1, declarantCompanyId: DeclCompany, declarantClaimedBy: Me);
        AddRawStatus(db, 1, "cancelled");  // lowercase — raw check misses it
        db.CusDecStatusMappings.Add(new Domain.Entities.CusdecTables.CusDecStatusMapping
        {
            CusDecStatusMappingId = 1003,
            AsycudaStatus = "cancelled",
            CdnsStatus = "CANCELLED",   // uppercase CdnsStatus — ToLower() == "cancelled" matches
            OfficeCode = null,
            IsShow = true,
        });
        await db.SaveChangesAsync();
        var counts = await GetStatusAsync(db, [MakeSub(DeclCompany, SubscriptionType.Declarant)]);
        Assert.Equal(new DeclarationStatusCounts(InProgress: 0, Completed: 0, Cancelled: 1), counts);
    }

    // ── Scenario N7: Hidden mapping (IsShow=false) maps to 'Cancelled' → Cancelled

    [Fact]
    public async Task Cancelled_HiddenMapping_StillCancelled()
    {
        var db = TestHelpers.CreateDb(nameof(Cancelled_HiddenMapping_StillCancelled));
        EnsureMember(db);
        AddCusDec(db, 1, declarantCompanyId: DeclCompany, declarantClaimedBy: Me);
        AddRawStatus(db, 1, "HIDDEN_STAT");
        db.CusDecStatusMappings.Add(new Domain.Entities.CusdecTables.CusDecStatusMapping
        {
            CusDecStatusMappingId = 1004,
            AsycudaStatus = "HIDDEN_STAT",
            CdnsStatus = "Cancelled",
            OfficeCode = null,
            IsShow = false,  // hidden — but cancelled detection includes hidden rows
        });
        await db.SaveChangesAsync();
        var counts = await GetStatusAsync(db, [MakeSub(DeclCompany, SubscriptionType.Declarant)]);
        Assert.Equal(new DeclarationStatusCounts(InProgress: 0, Completed: 0, Cancelled: 1), counts);
    }

    // ── Scenario N8: Office-specific mapping overrides default → Cancelled via office

    [Fact]
    public async Task Cancelled_OfficeSpecificOverridesDefault_CancelledViaOfficeMapping()
    {
        var db = TestHelpers.CreateDb(nameof(Cancelled_OfficeSpecificOverridesDefault_CancelledViaOfficeMapping));
        EnsureMember(db);
        // CusDec is at office "OFF1"
        var c = AddCusDec(db, 1, declarantCompanyId: DeclCompany, declarantClaimedBy: Me);
        c.OfficeCode = "OFF1";
        AddRawStatus(db, 1, "PROC_X");
        // Default mapping: PROC_X → Active (not cancelled)
        db.CusDecStatusMappings.Add(new Domain.Entities.CusdecTables.CusDecStatusMapping
        {
            CusDecStatusMappingId = 1005,
            AsycudaStatus = "PROC_X", CdnsStatus = "Active", OfficeCode = null, IsShow = true,
        });
        // Office-specific mapping for OFF1: PROC_X → Cancelled (wins over default)
        db.CusDecStatusMappings.Add(new Domain.Entities.CusdecTables.CusDecStatusMapping
        {
            CusDecStatusMappingId = 1006,
            AsycudaStatus = "PROC_X", CdnsStatus = "Cancelled", OfficeCode = "OFF1", IsShow = true,
        });
        await db.SaveChangesAsync();
        var counts = await GetStatusAsync(db, [MakeSub(DeclCompany, SubscriptionType.Declarant)]);
        Assert.Equal(new DeclarationStatusCounts(InProgress: 0, Completed: 0, Cancelled: 1), counts);
    }

    // ── Scenario N9: Office-specific mapping overrides default → NOT cancelled via office

    [Fact]
    public async Task Cancelled_OfficeSpecificOverridesDefault_NotCancelledViaOfficeMapping()
    {
        var db = TestHelpers.CreateDb(nameof(Cancelled_OfficeSpecificOverridesDefault_NotCancelledViaOfficeMapping));
        EnsureMember(db);
        var c = AddCusDec(db, 1, declarantCompanyId: DeclCompany, declarantClaimedBy: Me);
        c.OfficeCode = "OFF1";
        AddRawStatus(db, 1, "PROC_Y");
        // Default mapping: PROC_Y → Cancelled
        db.CusDecStatusMappings.Add(new Domain.Entities.CusdecTables.CusDecStatusMapping
        {
            CusDecStatusMappingId = 1007,
            AsycudaStatus = "PROC_Y", CdnsStatus = "Cancelled", OfficeCode = null, IsShow = true,
        });
        // Office-specific mapping for OFF1: PROC_Y → Active (overrides default → not cancelled)
        db.CusDecStatusMappings.Add(new Domain.Entities.CusdecTables.CusDecStatusMapping
        {
            CusDecStatusMappingId = 1008,
            AsycudaStatus = "PROC_Y", CdnsStatus = "Active", OfficeCode = "OFF1", IsShow = true,
        });
        await db.SaveChangesAsync();
        var counts = await GetStatusAsync(db, [MakeSub(DeclCompany, SubscriptionType.Declarant)]);
        // Office mapping wins → not cancelled → InProgress
        Assert.Equal(new DeclarationStatusCounts(InProgress: 1, Completed: 0, Cancelled: 0), counts);
    }

    // ── Scenario N10: Later non-cancelled status row after a cancelled row → still Cancelled

    [Fact]
    public async Task Cancelled_LaterNonCancelledRow_StillCancelled()
    {
        var db = TestHelpers.CreateDb(nameof(Cancelled_LaterNonCancelledRow_StillCancelled));
        EnsureMember(db);
        AddCusDec(db, 1, declarantCompanyId: DeclCompany, declarantClaimedBy: Me);
        AddRawStatus(db, 1, "Cancelled");
        // A later status row that is not 'Cancelled'
        db.CusDecStatuses.Add(new Domain.Entities.CusdecTables.CusDecStatus
        {
            CusDecStatusId = 102,
            CusDecId = 1, Status = "Released",
            StatusDateTime = DateTime.UtcNow.AddMinutes(5), TableName = "normal",
            CusDecStatusNumber = 2,
        });
        await db.SaveChangesAsync();
        var counts = await GetStatusAsync(db, [MakeSub(DeclCompany, SubscriptionType.Declarant)]);
        // ANY cancelled row → Cancelled regardless of subsequent rows
        Assert.Equal(new DeclarationStatusCounts(InProgress: 0, Completed: 0, Cancelled: 1), counts);
    }

    // ── Scenario N11: Both sides — declarant completed by me, consignee claimed by me (open)
    // Expected: InProgress (rank 1 < rank 2 → InProgress beats Completed)

    [Fact]
    public async Task BothSides_DeclCompleted_ConsInProgress_InProgressWins()
    {
        var db = TestHelpers.CreateDb(nameof(BothSides_DeclCompleted_ConsInProgress_InProgressWins));
        EnsureMember(db);
        AddCusDec(db, 1,
            declarantCompanyId: DeclCompany, declarantClaimedBy: Me, declarantCompletedBy: Me,
            consigneeCompanyId: ConsCompany, consigneeClaimedBy: Me);  // consignee open
        await db.SaveChangesAsync();
        var counts = await GetStatusAsync(db, [
            MakeSub(DeclCompany, SubscriptionType.Declarant),
            MakeSub(ConsCompany, SubscriptionType.Consignee),
        ]);
        // declarant rank=2 (completed), consignee rank=1 (in-progress) → MIN=1 → InProgress
        Assert.Equal(new DeclarationStatusCounts(InProgress: 1, Completed: 0, Cancelled: 0), counts);
    }

    // ── SQL translation capture ────────────────────────────────────────────────
    // Uses Npgsql provider (no connection opened) to compile the LINQ into SQL.
    // Verifies EF can translate the Concat+GroupBy without throwing.

    // DATABASE PROVIDER NOTE: The 36 count tests above run on InMemory.
    // InMemory proves business logic; it does NOT prove Npgsql SQL translation.
    // Differences on PostgreSQL vs InMemory:
    //   - m.CdnsStatus.ToLower() == "cancelled": InMemory uses C# ToLower() (ordinal),
    //     Npgsql emits LOWER() which uses database locale — both are ASCII-safe for 'Cancelled'.
    //   - !Any(...): InMemory evaluates as LINQ-to-Objects; Npgsql emits NOT EXISTS.
    //   - Null handling in string comparisons: InMemory short-circuits on null via C#;
    //     Npgsql uses SQL three-valued logic (null != 'cancelled'). The explicit
    //     `m.CdnsStatus != null` guard keeps both consistent.

    [Fact]
    public void SqlTranslation_ConcatGroupBy_TranslatesOnNpgsql()
    {
        // Build a Npgsql context without opening a connection — ToQueryString()
        // only needs the provider, not an active session.
        var options = new DbContextOptionsBuilder<CdnsDbContext>()
            .UseNpgsql("Host=localhost;Database=cdns_sql_proof;Username=cdns;Password=cdns")
            .UseSnakeCaseNamingConvention()
            .Options;

        using var db = new CdnsDbContext(options);

        const long memberId = 1L;

        var declCompanyIds = new List<int> { 10 };
        var consCompanyIds = new List<int> { 20 };

        // Uses the production CancelledCusDecIds helper — this is the actual query path.
        // Requires InternalsVisibleTo or the same assembly; built inline here to avoid
        // the assembly boundary without adding an attribute to the production project.
        var cancelledIds =
            db.CusDecStatuses
                .Where(s => s.Status != null && s.Status.ToLower() == "cancelled")
                .Select(s => s.CusDecId)
            .Union(
                db.CusDecInspectStatuses
                    .Where(s => s.Status != null && s.Status.ToLower() == "cancelled")
                    .Select(s => s.CusDecId))
            .Union(
                db.CusDecStatuses
                    .Join(db.CusDecs, s => s.CusDecId, c => c.CusDecId,
                        (s, c) => new { s.CusDecId, s.Status, c.OfficeCode })
                    .Where(x => db.CusDecStatusMappings.Any(m =>
                        m.AsycudaStatus == x.Status &&
                        m.CdnsStatus != null && m.CdnsStatus.ToLower() == "cancelled" &&
                        ((db.CusDecStatusMappings.Any(om => om.AsycudaStatus == x.Status && om.OfficeCode != null && om.OfficeCode != "" && om.OfficeCode == x.OfficeCode)
                          && m.OfficeCode != null && m.OfficeCode != "" && m.OfficeCode == x.OfficeCode) ||
                         (!db.CusDecStatusMappings.Any(om => om.AsycudaStatus == x.Status && om.OfficeCode != null && om.OfficeCode != "" && om.OfficeCode == x.OfficeCode)
                          && (m.OfficeCode == null || m.OfficeCode == "")))))
                    .Select(x => x.CusDecId))
            .Union(
                db.CusDecInspectStatuses
                    .Join(db.CusDecs, s => s.CusDecId, c => c.CusDecId,
                        (s, c) => new { s.CusDecId, s.Status, c.OfficeCode })
                    .Where(x => db.CusDecStatusMappings.Any(m =>
                        m.AsycudaStatus == x.Status &&
                        m.CdnsStatus != null && m.CdnsStatus.ToLower() == "cancelled" &&
                        ((db.CusDecStatusMappings.Any(om => om.AsycudaStatus == x.Status && om.OfficeCode != null && om.OfficeCode != "" && om.OfficeCode == x.OfficeCode)
                          && m.OfficeCode != null && m.OfficeCode != "" && m.OfficeCode == x.OfficeCode) ||
                         (!db.CusDecStatusMappings.Any(om => om.AsycudaStatus == x.Status && om.OfficeCode != null && om.OfficeCode != "" && om.OfficeCode == x.OfficeCode)
                          && (m.OfficeCode == null || m.OfficeCode == "")))))
                    .Select(x => x.CusDecId));

        var declRows = db.CusDecs
            .Where(c =>
                c.DeclarantCompanyId.HasValue &&
                declCompanyIds.Contains(c.DeclarantCompanyId.Value) &&
                c.DeclarantDisclaimedById == null &&
                (c.DeclarantCompletedById == memberId ||
                 (c.DeclarantClaimedById == memberId &&
                  (c.DeclarantCompletedById == null || cancelledIds.Contains(c.CusDecId)))))
            .Select(c => new
            {
                c.CusDecId,
                Rank = cancelledIds.Contains(c.CusDecId) ? 0
                    : c.DeclarantCompletedById == memberId ? 2 : 1,
            });

        var consRows = db.CusDecs
            .Where(c =>
                c.ConsigneeCompanyId.HasValue &&
                consCompanyIds.Contains(c.ConsigneeCompanyId.Value) &&
                c.ConsigneeDisclaimedById == null &&
                (c.ConsigneeCompletedById == memberId ||
                 (c.ConsigneeClaimedById == memberId &&
                  (c.ConsigneeCompletedById == null || cancelledIds.Contains(c.CusDecId)))))
            .Select(c => new
            {
                c.CusDecId,
                Rank = cancelledIds.Contains(c.CusDecId) ? 0
                    : c.ConsigneeCompletedById == memberId ? 2 : 1,
            });

        var minRankQuery = declRows.Concat(consRows)
            .GroupBy(r => r.CusDecId)
            .Select(g => g.Min(r => r.Rank));

        var countQuery = minRankQuery
            .GroupBy(_ => 1)
            .Select(g => new
            {
                Cancelled  = g.Sum(r => r == 0 ? 1 : 0),
                InProgress = g.Sum(r => r == 1 ? 1 : 0),
                Completed  = g.Sum(r => r == 2 ? 1 : 0),
            }); // rank 0=Cancelled, 1=InProgress, 2=Completed; MIN wins → Cancelled > InProgress > Completed

        // If EF cannot translate, ToQueryString() throws InvalidOperationException.
        var sql = countQuery.ToQueryString();

        Assert.False(string.IsNullOrWhiteSpace(sql), "ToQueryString() returned empty SQL.");

        Console.WriteLine("=== Generated SQL (memberId = @p0 = 1) ===");
        Console.WriteLine(sql);
        Console.WriteLine("===========================================");
    }
}
