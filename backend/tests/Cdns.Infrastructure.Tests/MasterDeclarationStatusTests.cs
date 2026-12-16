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
/// Tests for the master declaration status card (MasterDeclarationStatusCounts).
/// Database provider: InMemory. The SQL translation test uses Npgsql without
/// opening a connection.
///
/// Rank order: Cancelled=0, InProgress=1, NotYetClaimed=2, Completed=3.
/// MIN rank wins when a CusDec appears on both sides.
/// </summary>
public class MasterDeclarationStatusTests
{
    private const long Master = 1L;
    private const int DeclCompany = 10;
    private const int ConsCompany = 20;
    private const int OtherCompany = 99;

    private static readonly DateTimeOffset Now = new(2026, 12, 5, 6, 0, 0, TimeSpan.Zero);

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

        public Task<List<MemberSubscription>> GetExpiredUsableAsync(
            IQueryable<MemberSubscription> scopedSource, DateTimeOffset today, CancellationToken ct = default)
            => Task.FromResult(new List<MemberSubscription>());
    }

    private static MemberSubscription MakeSub(int companyId, SubscriptionType side) =>
        new()
        {
            MemberSubscriptionId = companyId * 100 + (int)side,
            MemberId = Master,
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
                // Empty TIN: DashboardSupport produces no TIN-based scopes, so
                // the TIN-based visible list stays empty and doesn't interfere.
                TinNumber = string.Empty,
            },
        };

    /// <summary>
    /// Adds a CompanyMemberMapping + Company for the master so the service's
    /// company discovery query returns the given companyId.
    /// </summary>
    private static void MapCompany(CdnsDbContext db, int companyId, long masterId,
        string tinNumber = "")
    {
        if (!db.Companies.Any(c => c.CompanyId == companyId))
            db.Companies.Add(new Company
            {
                CompanyId = companyId,
                CompanyName = $"Co-{companyId}",
                TinNumber = tinNumber,
            });

        db.CompanyMemberMappings.Add(new CompanyMemberMapping
        {
            CompanyMemberMappingId = companyId * 1000 + (int)masterId,
            CompanyId = companyId,
            MemberId = masterId,
            IsDeleted = false,
        });
    }

    /// <summary>Adds a MemberSubscription row for the given company (needed so the
    /// service's MemberSubscriptions query returns it to the FakeAccessService).</summary>
    private static void AddSubRow(CdnsDbContext db, int companyId, SubscriptionType side)
    {
        db.MemberSubscriptions.Add(new MemberSubscription
        {
            MemberSubscriptionId = companyId * 1000 + (int)side + 500,
            MemberId = Master,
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
        });
    }

    private static CompanyDashboardService BuildService(
        CdnsDbContext db,
        IReadOnlyList<MemberSubscription> usableSubs)
    {
        var user  = new FakeMasterUser(Master);
        var clock = new FakeBusinessClock(Now);
        return new CompanyDashboardService(db, user, clock, new FakeAccessService(usableSubs));
    }

    private static async Task<MasterDeclarationStatusCounts> GetStatusAsync(
        CdnsDbContext db,
        IReadOnlyList<MemberSubscription> usableSubs)
    {
        var svc = BuildService(db, usableSubs);
        var summary = await svc.GetSummaryAsync();
        return summary.DeclarationStatus;
    }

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
                CusDecInspectStatusId = cusDecId * 100 + 1,
                CusDecId = cusDecId, Status = status,
                StatusDateTime = DateTime.UtcNow, TableName = "inspect",
            });
        else
            db.CusDecStatuses.Add(new CusDecStatus
            {
                CusDecStatusId = (int)(cusDecId * 100),
                CusDecId = cusDecId, Status = status,
                StatusDateTime = DateTime.UtcNow, TableName = "normal",
                CusDecStatusNumber = 1,
            });
    }

    private static void EnsureMaster(CdnsDbContext db)
    {
        if (!db.Members.Any(m => m.MemberId == Master))
        {
            db.Members.Add(new Member
            {
                MemberId = Master, FirstName = "M", LastName = "M",
                Email = "m@m", MemberType = MemberType.CompanyMasterMember,
            });
            db.SaveChanges();
        }
    }

    // ── Scenario 1: No data → all zeros ──────────────────────────────────────

    [Fact]
    public async Task NoData_ReturnsAllZeros()
    {
        var db = TestHelpers.CreateDb(nameof(NoData_ReturnsAllZeros));
        EnsureMaster(db);
        var counts = await GetStatusAsync(db, []);
        Assert.Equal(new MasterDeclarationStatusCounts(0, 0, 0, 0), counts);
    }

    // ── Scenario 2: Not yet claimed bucket ───────────────────────────────────

    [Fact]
    public async Task DeclSub_NotClaimedNotCompleted_IsNotYetClaimed()
    {
        var db = TestHelpers.CreateDb(nameof(DeclSub_NotClaimedNotCompleted_IsNotYetClaimed));
        EnsureMaster(db);
        MapCompany(db, DeclCompany, Master);
        AddSubRow(db, DeclCompany, SubscriptionType.Declarant);
        AddCusDec(db, 1, declarantCompanyId: DeclCompany);  // no claim, no completion
        await db.SaveChangesAsync();
        var counts = await GetStatusAsync(db, [MakeSub(DeclCompany, SubscriptionType.Declarant)]);
        Assert.Equal(new MasterDeclarationStatusCounts(Cancelled: 0, InProgress: 0, NotYetClaimed: 1, Completed: 0), counts);
    }

    // ── Scenario 3: In progress bucket ───────────────────────────────────────

    [Fact]
    public async Task DeclSub_ClaimedNotCompleted_IsInProgress()
    {
        var db = TestHelpers.CreateDb(nameof(DeclSub_ClaimedNotCompleted_IsInProgress));
        EnsureMaster(db);
        MapCompany(db, DeclCompany, Master);
        AddSubRow(db, DeclCompany, SubscriptionType.Declarant);
        AddCusDec(db, 1, declarantCompanyId: DeclCompany, declarantClaimedBy: 42L);
        await db.SaveChangesAsync();
        var counts = await GetStatusAsync(db, [MakeSub(DeclCompany, SubscriptionType.Declarant)]);
        Assert.Equal(new MasterDeclarationStatusCounts(Cancelled: 0, InProgress: 1, NotYetClaimed: 0, Completed: 0), counts);
    }

    // ── Scenario 4: Completed bucket ─────────────────────────────────────────

    [Fact]
    public async Task DeclSub_ClaimedAndCompleted_IsCompleted()
    {
        var db = TestHelpers.CreateDb(nameof(DeclSub_ClaimedAndCompleted_IsCompleted));
        EnsureMaster(db);
        MapCompany(db, DeclCompany, Master);
        AddSubRow(db, DeclCompany, SubscriptionType.Declarant);
        AddCusDec(db, 1, declarantCompanyId: DeclCompany,
            declarantClaimedBy: 42L, declarantCompletedBy: 42L);
        await db.SaveChangesAsync();
        var counts = await GetStatusAsync(db, [MakeSub(DeclCompany, SubscriptionType.Declarant)]);
        Assert.Equal(new MasterDeclarationStatusCounts(Cancelled: 0, InProgress: 0, NotYetClaimed: 0, Completed: 1), counts);
    }

    // ── Scenario 5: Cancelled bucket ─────────────────────────────────────────

    [Fact]
    public async Task DeclSub_HasCancelledStatus_IsCancelled()
    {
        var db = TestHelpers.CreateDb(nameof(DeclSub_HasCancelledStatus_IsCancelled));
        EnsureMaster(db);
        MapCompany(db, DeclCompany, Master);
        AddSubRow(db, DeclCompany, SubscriptionType.Declarant);
        AddCusDec(db, 1, declarantCompanyId: DeclCompany, declarantClaimedBy: 42L);
        AddRawStatus(db, 1, "Cancelled");
        await db.SaveChangesAsync();
        var counts = await GetStatusAsync(db, [MakeSub(DeclCompany, SubscriptionType.Declarant)]);
        Assert.Equal(new MasterDeclarationStatusCounts(Cancelled: 1, InProgress: 0, NotYetClaimed: 0, Completed: 0), counts);
    }

    // ── Scenario 6: Completed without a claim ────────────────────────────────
    // completedById set, claimedById null → rank 3 (Completed)

    [Fact]
    public async Task DeclSub_CompletedWithoutClaim_IsCompleted()
    {
        var db = TestHelpers.CreateDb(nameof(DeclSub_CompletedWithoutClaim_IsCompleted));
        EnsureMaster(db);
        MapCompany(db, DeclCompany, Master);
        AddSubRow(db, DeclCompany, SubscriptionType.Declarant);
        AddCusDec(db, 1, declarantCompanyId: DeclCompany,
            declarantClaimedBy: null, declarantCompletedBy: 42L);
        await db.SaveChangesAsync();
        var counts = await GetStatusAsync(db, [MakeSub(DeclCompany, SubscriptionType.Declarant)]);
        Assert.Equal(new MasterDeclarationStatusCounts(Cancelled: 0, InProgress: 0, NotYetClaimed: 0, Completed: 1), counts);
    }

    // ── Scenario 7: Cancelled but unclaimed → still Cancelled ────────────────

    [Fact]
    public async Task DeclSub_CancelledUnclaimed_IsCancelled()
    {
        var db = TestHelpers.CreateDb(nameof(DeclSub_CancelledUnclaimed_IsCancelled));
        EnsureMaster(db);
        MapCompany(db, DeclCompany, Master);
        AddSubRow(db, DeclCompany, SubscriptionType.Declarant);
        AddCusDec(db, 1, declarantCompanyId: DeclCompany);  // no claim
        AddRawStatus(db, 1, "Cancelled");
        await db.SaveChangesAsync();
        var counts = await GetStatusAsync(db, [MakeSub(DeclCompany, SubscriptionType.Declarant)]);
        Assert.Equal(new MasterDeclarationStatusCounts(Cancelled: 1, InProgress: 0, NotYetClaimed: 0, Completed: 0), counts);
    }

    // ── Scenario 8: Disclaimed excluded ──────────────────────────────────────

    [Fact]
    public async Task DeclSub_Disclaimed_Excluded()
    {
        var db = TestHelpers.CreateDb(nameof(DeclSub_Disclaimed_Excluded));
        EnsureMaster(db);
        MapCompany(db, DeclCompany, Master);
        AddSubRow(db, DeclCompany, SubscriptionType.Declarant);
        AddCusDec(db, 1, declarantCompanyId: DeclCompany,
            declarantClaimedBy: 42L, declarantDisclaimedBy: 42L);
        await db.SaveChangesAsync();
        var counts = await GetStatusAsync(db, [MakeSub(DeclCompany, SubscriptionType.Declarant)]);
        Assert.Equal(new MasterDeclarationStatusCounts(0, 0, 0, 0), counts);
    }

    // ── Scenario 9: Disclaimed cancelled CusDec also excluded ────────────────

    [Fact]
    public async Task DeclSub_DisclaimedCancelled_Excluded()
    {
        var db = TestHelpers.CreateDb(nameof(DeclSub_DisclaimedCancelled_Excluded));
        EnsureMaster(db);
        MapCompany(db, DeclCompany, Master);
        AddSubRow(db, DeclCompany, SubscriptionType.Declarant);
        AddCusDec(db, 1, declarantCompanyId: DeclCompany, declarantDisclaimedBy: 42L);
        AddRawStatus(db, 1, "Cancelled");
        await db.SaveChangesAsync();
        var counts = await GetStatusAsync(db, [MakeSub(DeclCompany, SubscriptionType.Declarant)]);
        Assert.Equal(new MasterDeclarationStatusCounts(0, 0, 0, 0), counts);
    }

    // ── Scenario 10: Company without a usable subscription excluded ───────────

    [Fact]
    public async Task CompanyWithNoUsableSub_CusDecExcluded()
    {
        var db = TestHelpers.CreateDb(nameof(CompanyWithNoUsableSub_CusDecExcluded));
        EnsureMaster(db);
        MapCompany(db, DeclCompany, Master);
        AddSubRow(db, DeclCompany, SubscriptionType.Declarant);
        AddCusDec(db, 1, declarantCompanyId: DeclCompany, declarantClaimedBy: 42L);
        await db.SaveChangesAsync();
        // FakeAccessService returns empty → company excluded from declCompanyIds
        var counts = await GetStatusAsync(db, usableSubs: []);
        Assert.Equal(new MasterDeclarationStatusCounts(0, 0, 0, 0), counts);
    }

    // ── Scenario 11: Uncovered side excluded ─────────────────────────────────
    // Master has only a Declarant sub; a CusDec that only matches the consignee
    // company must NOT be counted.

    [Fact]
    public async Task UncoveredSide_ConsigneeCusDec_WithDeclSub_Excluded()
    {
        var db = TestHelpers.CreateDb(nameof(UncoveredSide_ConsigneeCusDec_WithDeclSub_Excluded));
        EnsureMaster(db);
        MapCompany(db, DeclCompany, Master);
        AddSubRow(db, DeclCompany, SubscriptionType.Declarant);
        // CusDec has ConsigneeCompanyId == DeclCompany, but master has no consignee sub.
        AddCusDec(db, 1, consigneeCompanyId: DeclCompany, consigneeClaimedBy: 42L);
        await db.SaveChangesAsync();
        var counts = await GetStatusAsync(db, [MakeSub(DeclCompany, SubscriptionType.Declarant)]);
        // consCompanyIds is empty → consignee side not queried
        Assert.Equal(new MasterDeclarationStatusCounts(0, 0, 0, 0), counts);
    }

    // ── Scenario 12: Unmapped status (not 'Cancelled') → not Cancelled ────────
    // An office-specific mapping overrides the default 'Cancelled' label to
    // something else → HasCancelledStatus returns false → InProgress.

    [Fact]
    public async Task DeclSub_OfficeMappingOverridesDefaultCancelled_NotCancelled()
    {
        var db = TestHelpers.CreateDb(nameof(DeclSub_OfficeMappingOverridesDefaultCancelled_NotCancelled));
        EnsureMaster(db);
        MapCompany(db, DeclCompany, Master);
        AddSubRow(db, DeclCompany, SubscriptionType.Declarant);
        var c = AddCusDec(db, 1, declarantCompanyId: DeclCompany, declarantClaimedBy: 42L);
        c.OfficeCode = "OFF1";
        AddRawStatus(db, 1, "PROC_X");
        // Default mapping: PROC_X → Cancelled
        db.CusDecStatusMappings.Add(new CusDecStatusMapping
        {
            CusDecStatusMappingId = 2001,
            AsycudaStatus = "PROC_X", CdnsStatus = "Cancelled",
            OfficeCode = null, IsShow = true,
        });
        // Office-specific mapping for OFF1: PROC_X → Active (overrides default)
        db.CusDecStatusMappings.Add(new CusDecStatusMapping
        {
            CusDecStatusMappingId = 2002,
            AsycudaStatus = "PROC_X", CdnsStatus = "Active",
            OfficeCode = "OFF1", IsShow = true,
        });
        await db.SaveChangesAsync();
        var counts = await GetStatusAsync(db, [MakeSub(DeclCompany, SubscriptionType.Declarant)]);
        // Office mapping wins → not cancelled → InProgress (claimed, not completed)
        Assert.Equal(new MasterDeclarationStatusCounts(Cancelled: 0, InProgress: 1, NotYetClaimed: 0, Completed: 0), counts);
    }

    // ── Scenario 13: Same TIN, different company → only mapped company counted ─

    [Fact]
    public async Task SameTin_DifferentCompanyId_OnlyMappedCounted()
    {
        var db = TestHelpers.CreateDb(nameof(SameTin_DifferentCompanyId_OnlyMappedCounted));
        EnsureMaster(db);
        // Master is mapped to DeclCompany only.
        MapCompany(db, DeclCompany, Master, tinNumber: "TIN000001");
        AddSubRow(db, DeclCompany, SubscriptionType.Declarant);
        // OtherCompany has the same TIN but is NOT mapped to this master.
        db.Companies.Add(new Company
        {
            CompanyId = OtherCompany,
            CompanyName = "Co-Other",
            TinNumber = "TIN000001",
        });
        // CusDec belongs to OtherCompany on the declarant side.
        AddCusDec(db, 1, declarantCompanyId: OtherCompany, declarantClaimedBy: 42L);
        // CusDec belonging to mapped company.
        AddCusDec(db, 2, declarantCompanyId: DeclCompany, declarantClaimedBy: 42L);
        await db.SaveChangesAsync();
        var counts = await GetStatusAsync(db, [MakeSub(DeclCompany, SubscriptionType.Declarant)]);
        // Only CusDec id=2 counted (by CompanyId, not TIN).
        Assert.Equal(new MasterDeclarationStatusCounts(Cancelled: 0, InProgress: 1, NotYetClaimed: 0, Completed: 0), counts);
    }

    // ── Scenario 14: Both sides on one CusDec — priority order verified ───────
    // Declarant side: Completed (rank 3); Consignee side: InProgress (rank 1)
    // → MIN = 1 → InProgress wins.

    [Fact]
    public async Task BothSides_InProgressWinsOverCompleted()
    {
        var db = TestHelpers.CreateDb(nameof(BothSides_InProgressWinsOverCompleted));
        EnsureMaster(db);
        MapCompany(db, DeclCompany, Master);
        MapCompany(db, ConsCompany, Master);
        AddSubRow(db, DeclCompany, SubscriptionType.Declarant);
        AddSubRow(db, ConsCompany, SubscriptionType.Consignee);
        AddCusDec(db, 1,
            declarantCompanyId: DeclCompany, declarantClaimedBy: 42L, declarantCompletedBy: 42L,
            consigneeCompanyId: ConsCompany, consigneeClaimedBy: 43L);  // consignee in-progress
        await db.SaveChangesAsync();
        var counts = await GetStatusAsync(db, [
            MakeSub(DeclCompany, SubscriptionType.Declarant),
            MakeSub(ConsCompany, SubscriptionType.Consignee),
        ]);
        // declarant rank=3, consignee rank=1 → MIN=1 → InProgress
        Assert.Equal(new MasterDeclarationStatusCounts(Cancelled: 0, InProgress: 1, NotYetClaimed: 0, Completed: 0), counts);
    }

    [Fact]
    public async Task BothSides_CancelledWinsOverInProgress()
    {
        var db = TestHelpers.CreateDb(nameof(BothSides_CancelledWinsOverInProgress));
        EnsureMaster(db);
        MapCompany(db, DeclCompany, Master);
        MapCompany(db, ConsCompany, Master);
        AddSubRow(db, DeclCompany, SubscriptionType.Declarant);
        AddSubRow(db, ConsCompany, SubscriptionType.Consignee);
        AddCusDec(db, 1,
            declarantCompanyId: DeclCompany, declarantClaimedBy: 42L,
            consigneeCompanyId: ConsCompany, consigneeClaimedBy: 43L);
        AddRawStatus(db, 1, "Cancelled");
        await db.SaveChangesAsync();
        var counts = await GetStatusAsync(db, [
            MakeSub(DeclCompany, SubscriptionType.Declarant),
            MakeSub(ConsCompany, SubscriptionType.Consignee),
        ]);
        // Both sides rank=0 (cancelled) → MIN=0 → counted once as Cancelled
        Assert.Equal(new MasterDeclarationStatusCounts(Cancelled: 1, InProgress: 0, NotYetClaimed: 0, Completed: 0), counts);
    }

    [Fact]
    public async Task BothSides_NotYetClaimedWinsOverCompleted()
    {
        var db = TestHelpers.CreateDb(nameof(BothSides_NotYetClaimedWinsOverCompleted));
        EnsureMaster(db);
        MapCompany(db, DeclCompany, Master);
        MapCompany(db, ConsCompany, Master);
        AddSubRow(db, DeclCompany, SubscriptionType.Declarant);
        AddSubRow(db, ConsCompany, SubscriptionType.Consignee);
        // Declarant side: completed (rank 3); Consignee side: not yet claimed (rank 2)
        AddCusDec(db, 1,
            declarantCompanyId: DeclCompany, declarantClaimedBy: 42L, declarantCompletedBy: 42L,
            consigneeCompanyId: ConsCompany);  // consignee: no claim, no completion
        await db.SaveChangesAsync();
        var counts = await GetStatusAsync(db, [
            MakeSub(DeclCompany, SubscriptionType.Declarant),
            MakeSub(ConsCompany, SubscriptionType.Consignee),
        ]);
        // MIN(3, 2) = 2 → NotYetClaimed
        Assert.Equal(new MasterDeclarationStatusCounts(Cancelled: 0, InProgress: 0, NotYetClaimed: 1, Completed: 0), counts);
    }

    // ── Scenario 15: Two subscriptions on same company and side → counted once ─

    [Fact]
    public async Task TwoSubsSameCompanySameSide_CusDecCountedOnce()
    {
        var db = TestHelpers.CreateDb(nameof(TwoSubsSameCompanySameSide_CusDecCountedOnce));
        EnsureMaster(db);
        MapCompany(db, DeclCompany, Master);
        AddSubRow(db, DeclCompany, SubscriptionType.Declarant);
        AddCusDec(db, 1, declarantCompanyId: DeclCompany, declarantClaimedBy: 42L);
        await db.SaveChangesAsync();

        var sub1 = MakeSub(DeclCompany, SubscriptionType.Declarant);
        var sub2 = new MemberSubscription
        {
            MemberSubscriptionId = sub1.MemberSubscriptionId + 1,
            MemberId = Master,
            CompanyId = DeclCompany,
            SubscriptionTypeEnum = (int)SubscriptionType.Declarant,
            MemberSubscriptionStatusEnum = (int)MemberSubscriptionStatusEnum.Activate,
            ExpiryDate = Now.AddDays(30),
            StartDate = Now.AddDays(-10),
            PaidAmount = 0m,
            SubscriptionName = "Test-2",
            NoOfActiveDuration = 1,
            SubscriptionRequestId = 0,
            SubscriptionId = 0,
            Company = new Company
            {
                CompanyId = DeclCompany,
                CompanyName = $"Co-{DeclCompany}",
                TinNumber = string.Empty,
            },
        };

        var counts = await GetStatusAsync(db, [sub1, sub2]);
        // .Distinct() on company ids → queried once → one InProgress, not two
        Assert.Equal(new MasterDeclarationStatusCounts(Cancelled: 0, InProgress: 1, NotYetClaimed: 0, Completed: 0), counts);
    }

    // ── SQL translation ───────────────────────────────────────────────────────

    [Fact]
    public void SqlTranslation_MasterDeclarationStatus_TranslatesOnNpgsql()
    {
        var options = new DbContextOptionsBuilder<CdnsDbContext>()
            .UseNpgsql("Host=localhost;Database=cdns_sql_proof_master;Username=cdns;Password=cdns")
            .UseSnakeCaseNamingConvention()
            .Options;

        using var db = new CdnsDbContext(options);

        var declCompanyIds = new List<int> { DeclCompany };
        var consCompanyIds = new List<int> { ConsCompany };

        var query = MasterDeclarationStatusQuery.Build(db, declCompanyIds, consCompanyIds);

        var sql = query.ToQueryString();

        Assert.False(string.IsNullOrWhiteSpace(sql), "ToQueryString() returned empty SQL.");

        Console.WriteLine("=== Master declaration status SQL ===");
        Console.WriteLine(sql);
        Console.WriteLine("=====================================");
    }
}
