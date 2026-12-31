using Cdns.Application.Feature.Dashboard;
using Cdns.Domain.Entities.Company;
using Cdns.Domain.Entities.CompanySubscriptionManagement;
using Cdns.Domain.Entities.CusdecTables;
using Cdns.Domain.Enums;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Services.Dashboard;

namespace Cdns.Infrastructure.Tests;

/// <summary>
/// The Payment summary card on the Master dashboard, on PostgreSQL: rows match on the first nine
/// characters of either TIN, for the Master's active companies, and each row counts once.
/// </summary>
[Collection(ClaimPostgresCollection.Name)]
public class CompanyPaymentSummaryPostgresTests
{
    private const long Master = 10, OtherMaster = 20;
    private const string Own = "111111111", Stranger = "999999999";
    private static readonly PaymentSummary Zero = new(0, 0, 0);

    private static CdnsDbContext NewDb()
    {
        var db = ClaimPgDatabase.OpenFresh(ClaimPgDatabase.ConnectionString());
        ClaimSeed.Member(db, Master, "Marty", "Master", "marty@t", MemberType.CompanyMasterMember);
        ClaimSeed.Member(db, OtherMaster, "Olga", "Master", "olga@t", MemberType.CompanyMasterMember);
        return db;
    }

    private static void AddCompany(
        CdnsDbContext db, int id, string tin, CompanyStatusEnum status = CompanyStatusEnum.Active,
        bool deleted = false, bool mappingDeleted = false, long master = Master)
    {
        db.Companies.Add(new Company
        {
            CompanyId = id, CompanyName = $"Company {id}", TinNumber = tin,
            CompanyStatusEnum = (int)status, IsDeleted = deleted,
        });
        db.CompanyMemberMappings.Add(new CompanyMemberMapping
        {
            CompanyId = id, MemberId = master, IsDeleted = mappingDeleted,
        });
    }

    private static void AddPayment(
        CdnsDbContext db, string? declarant, string? consignee, decimal? cif, decimal? tax, decimal? inspection) =>
        db.CusDecPaymentSummaries.Add(new CusDecPaymentSummary
        {
            DeclarantTinNumber = declarant, ConsigneeTinNumber = consignee,
            TotalCif = cif, TotalTaxPaid = tax, InspectionRecoveries = inspection,
            LastSyncDateTime = ClaimSeed.StatusBase,
        });

    private static async Task<PaymentSummary> SummaryAsync(CdnsDbContext db)
    {
        await db.SaveChangesAsync();
        var clock = new FakeBusinessClock(new DateTimeOffset(2026, 12, 28, 6, 0, 0, TimeSpan.Zero));
        var service = new CompanyDashboardService(
            db, new FakeMasterUser(Master), clock, TestHelpers.AccessService(db, clock, TestHelpers.TestKeys()));
        return (await service.GetSummaryAsync()).PaymentSummary;
    }

    [ClaimPostgresTheory]
    [InlineData(Own, Stranger)]                 // declarant
    [InlineData(Stranger, Own)]                 // consignee
    [InlineData(Own, Own)]                      // both, counted once
    [InlineData(Own + "-7000", null)]           // only the first nine characters count
    [InlineData(null, Own + "-7000")]
    public async Task A_row_matches_on_either_TIN_and_counts_once(string? declarant, string? consignee)
    {
        await using var db = NewDb();
        AddCompany(db, 1, Own + "-0001");
        AddPayment(db, declarant, consignee, 100.25m, 20.50m, 3m);

        Assert.Equal(new PaymentSummary(100.25m, 20.50m, 3m), await SummaryAsync(db));
    }

    [ClaimPostgresFact]
    public async Task Two_own_companies_with_the_same_prefix_count_a_row_once()
    {
        await using var db = NewDb();
        AddCompany(db, 1, Own + "-0001");
        AddCompany(db, 2, Own + "-0002");
        AddPayment(db, Own + "-0001", Own + "-0002", 100, 20, 3);

        Assert.Equal(new PaymentSummary(100, 20, 3), await SummaryAsync(db));
    }

    [ClaimPostgresTheory]
    [InlineData(CompanyStatusEnum.Suspended, false, false)]
    [InlineData(CompanyStatusEnum.Inprogress, false, false)]
    [InlineData(CompanyStatusEnum.Active, true, false)]  // deleted company
    [InlineData(CompanyStatusEnum.Active, false, true)]  // deleted mapping
    public async Task Inactive_and_deleted_companies_and_deleted_mappings_are_excluded(
        CompanyStatusEnum status, bool deleted, bool mappingDeleted)
    {
        await using var db = NewDb();
        AddCompany(db, 1, Own);
        AddCompany(db, 2, "222222222", status, deleted, mappingDeleted);
        AddPayment(db, Own, Stranger, 100, 20, 3);
        AddPayment(db, "222222222", Stranger, 1000, 200, 30);
        AddPayment(db, Stranger, "222222222", 1000, 200, 30);

        Assert.Equal(new PaymentSummary(100, 20, 3), await SummaryAsync(db));
    }

    [ClaimPostgresFact]
    public async Task Rows_of_another_Masters_company_are_excluded()
    {
        await using var db = NewDb();
        AddCompany(db, 1, Own);
        AddCompany(db, 2, Stranger, master: OtherMaster);
        AddPayment(db, Own, "700000000", 100, 20, 3);
        AddPayment(db, Stranger, "700000000", 1000, 200, 30);
        AddPayment(db, null, null, 1000, 200, 30);

        Assert.Equal(new PaymentSummary(100, 20, 3), await SummaryAsync(db));
    }

    [ClaimPostgresFact]
    public async Task Rows_are_added_up_and_empty_amounts_count_as_0()
    {
        await using var db = NewDb();
        AddCompany(db, 1, Own);
        AddPayment(db, Own, "700000000", 100, null, 3);
        AddPayment(db, "700000000", Own, null, 20, null);
        AddPayment(db, Own, "700000001", 50, 5, null);

        Assert.Equal(new PaymentSummary(150, 25, 3), await SummaryAsync(db));
    }

    [ClaimPostgresFact]
    public async Task No_companies_or_no_rows_gives_zeros()
    {
        await using var db = NewDb();
        AddPayment(db, Own, Stranger, 100, 20, 3);
        Assert.Equal(Zero, await SummaryAsync(db));

        AddCompany(db, 1, "222222222");
        Assert.Equal(Zero, await SummaryAsync(db));
    }
}
