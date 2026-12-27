using Cdns.Application.Feature.Dashboard;
using Cdns.Domain.Entities.CusdecTables;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Services.Dashboard;

namespace Cdns.Infrastructure.Tests;

/// <summary>
/// The member "Total clearances" card through <see cref="MemberDashboardService"/>, on the
/// in-memory provider. No subscriptions are created: this card is not subscription-scoped.
/// </summary>
public class MemberClearanceCardTests
{
    private const long Me = 1;
    private const long Other = 77;
    private static readonly DateTimeOffset Now = new(2026, 11, 23, 6, 0, 0, TimeSpan.Zero);
    private static readonly DateTime Reg = new(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);
    private static long _nextId = 9000;

    private static (CdnsDbContext Db, MemberDashboardService Service) NewHarness(string name)
    {
        var db = TestHelpers.CreateDb(name);
        var clock = new FakeBusinessClock(Now);
        var keys = FakeKeyServiceFactory.Create();
        var service = new MemberDashboardService(db, new FakeCurrentUser(Me), clock,
            TestHelpers.AccessService(db, clock, keys));
        return (db, service);
    }

    private static void AddCusDec(CdnsDbContext db, long id,
        DateTime? registered = null,
        long? declClaimed = null, long? declCompleted = null, long? declDisclaimed = null,
        long? consClaimed = null, long? consCompleted = null, long? consDisclaimed = null)
    {
        db.CusDecs.Add(new CusDec
        {
            CusDecId = id,
            CusDecNumber = $"CD-{id}",
            CusDecExternalSystemNumber = id,
            GlobalIdentity = Guid.NewGuid(),
            CusDecDate = registered,
            RegistrationDate = registered,
            OfficeCode = "COL",
            DeclarantClaimedById = declClaimed,
            DeclarantCompletedById = declCompleted,
            DeclarantDisclaimedById = declDisclaimed,
            ConsigneeClaimedById = consClaimed,
            ConsigneeCompletedById = consCompleted,
            ConsigneeDisclaimedById = consDisclaimed,
        });
    }

    private static void AddStatus(CdnsDbContext db, long cusDecId, string status, DateTime at,
        bool inspect = false)
    {
        var id = _nextId++;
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

    private static async Task<ClearanceCard> CardAsync(CdnsDbContext db, MemberDashboardService service)
    {
        await db.SaveChangesAsync();
        var c = (await service.GetSummaryAsync()).Clearances;
        return new ClearanceCard(c.Declarations, c.TotalHours, c.AvgClearanceHours);
    }

    private sealed record ClearanceCard(int Declarations, double TotalHours, double? Avg);

    [Fact]
    public async Task Claimed_by_me_is_counted()
    {
        var (db, service) = NewHarness(nameof(Claimed_by_me_is_counted));
        await using var _ = db;
        AddCusDec(db, 1, Reg, declClaimed: Me);
        AddStatus(db, 1, "Totally exited", Reg.AddHours(10));

        var card = await CardAsync(db, service);

        Assert.Equal(1, card.Declarations);
        Assert.Equal(10.0, card.TotalHours);
    }

    [Fact]
    public async Task Completed_by_me_is_counted()
    {
        var (db, service) = NewHarness(nameof(Completed_by_me_is_counted));
        await using var _ = db;
        AddCusDec(db, 1, Reg, consCompleted: Me);
        AddStatus(db, 1, "Totally exited", Reg.AddHours(8));

        var card = await CardAsync(db, service);

        Assert.Equal(1, card.Declarations);
        Assert.Equal(8.0, card.TotalHours);
    }

    [Fact]
    public async Task Another_members_declaration_is_excluded()
    {
        var (db, service) = NewHarness(nameof(Another_members_declaration_is_excluded));
        await using var _ = db;
        AddCusDec(db, 1, Reg, declClaimed: Other, declCompleted: Other);
        AddStatus(db, 1, "Totally exited", Reg.AddHours(10));

        var card = await CardAsync(db, service);

        Assert.Equal(0, card.Declarations);
        Assert.Null(card.Avg);
    }

    [Fact]
    public async Task Declaration_disclaimed_on_its_only_side_is_excluded()
    {
        var (db, service) = NewHarness(nameof(Declaration_disclaimed_on_its_only_side_is_excluded));
        await using var _ = db;
        AddCusDec(db, 1, Reg, declClaimed: Me, declDisclaimed: Me);
        AddStatus(db, 1, "Totally exited", Reg.AddHours(10));

        var card = await CardAsync(db, service);

        Assert.Equal(0, card.Declarations);
    }

    [Fact]
    public async Task Disclaimed_side_is_ignored_and_the_other_side_still_counts()
    {
        var (db, service) = NewHarness(nameof(Disclaimed_side_is_ignored_and_the_other_side_still_counts));
        await using var _ = db;
        // Declarant side disclaimed by someone; consignee side claimed by me.
        AddCusDec(db, 1, Reg, declClaimed: Me, declDisclaimed: Other, consClaimed: Me);
        AddStatus(db, 1, "Totally exited", Reg.AddHours(10));

        var card = await CardAsync(db, service);

        Assert.Equal(1, card.Declarations);
        Assert.Equal(10.0, card.TotalHours);
    }

    [Fact]
    public async Task Both_sides_mine_count_once()
    {
        var (db, service) = NewHarness(nameof(Both_sides_mine_count_once));
        await using var _ = db;
        AddCusDec(db, 1, Reg, declClaimed: Me, consClaimed: Me, consCompleted: Me);
        AddStatus(db, 1, "Totally exited", Reg.AddHours(10));

        var card = await CardAsync(db, service);

        Assert.Equal(1, card.Declarations);
        Assert.Equal(10.0, card.TotalHours);
    }

    [Fact]
    public async Task Not_exited_is_excluded()
    {
        var (db, service) = NewHarness(nameof(Not_exited_is_excluded));
        await using var _ = db;
        AddCusDec(db, 1, Reg, declClaimed: Me);
        AddStatus(db, 1, "Cancelled", Reg.AddHours(5)); // a match, but not an exit

        var card = await CardAsync(db, service);

        Assert.Equal(0, card.Declarations);
        Assert.Null(card.Avg);
    }

    [Fact]
    public async Task First_exit_row_is_used_when_several_match()
    {
        var (db, service) = NewHarness(nameof(First_exit_row_is_used_when_several_match));
        await using var _ = db;
        AddCusDec(db, 1, Reg, declClaimed: Me);
        AddStatus(db, 1, "Totally exited", Reg.AddHours(30));
        AddStatus(db, 1, "Totally exited", Reg.AddHours(12));

        var card = await CardAsync(db, service);

        Assert.Equal(1, card.Declarations);
        Assert.Equal(12.0, card.TotalHours);
    }

    [Fact]
    public async Task Exit_from_the_inspection_table_is_used()
    {
        var (db, service) = NewHarness(nameof(Exit_from_the_inspection_table_is_used));
        await using var _ = db;
        AddCusDec(db, 1, Reg, declClaimed: Me);
        AddStatus(db, 1, "Totally exited", Reg.AddHours(8), inspect: true);

        var card = await CardAsync(db, service);

        Assert.Equal(8.0, card.TotalHours);
    }

    [Fact]
    public async Task Missing_registration_date_is_skipped()
    {
        var (db, service) = NewHarness(nameof(Missing_registration_date_is_skipped));
        await using var _ = db;
        db.CusDecs.Add(new CusDec
        {
            CusDecId = 1, CusDecNumber = "CD-1", CusDecExternalSystemNumber = 1,
            GlobalIdentity = Guid.NewGuid(), OfficeCode = "COL",
            DeclarantClaimedById = Me, RegistrationDate = null,
        });
        AddStatus(db, 1, "Totally exited", Reg.AddHours(10));

        var card = await CardAsync(db, service);

        Assert.Equal(0, card.Declarations);
        Assert.Equal(0.0, card.TotalHours);
    }

    [Fact]
    public async Task Exit_earlier_than_registration_is_skipped()
    {
        var (db, service) = NewHarness(nameof(Exit_earlier_than_registration_is_skipped));
        await using var _ = db;
        AddCusDec(db, 1, Reg, declClaimed: Me);
        AddStatus(db, 1, "Totally exited", Reg.AddHours(-5));

        var card = await CardAsync(db, service);

        Assert.Equal(0, card.Declarations);
    }

    [Fact]
    public async Task Total_and_average_are_correct()
    {
        var (db, service) = NewHarness(nameof(Total_and_average_are_correct));
        await using var _ = db;
        AddCusDec(db, 1, Reg, declClaimed: Me);
        AddStatus(db, 1, "Totally exited", Reg.AddHours(10));
        AddCusDec(db, 2, Reg, consCompleted: Me);
        AddStatus(db, 2, "Totally exited", Reg.AddHours(20));
        AddCusDec(db, 3, Reg, declClaimed: Me, declCompleted: Me);
        AddStatus(db, 3, "Totally exited", Reg.AddHours(6));

        var card = await CardAsync(db, service);

        Assert.Equal(3, card.Declarations);
        Assert.Equal(36.0, card.TotalHours);
        Assert.Equal(12.0, card.Avg);
    }

    [Fact]
    public async Task Zero_declarations_gives_zero_totals_and_no_average()
    {
        var (db, service) = NewHarness(nameof(Zero_declarations_gives_zero_totals_and_no_average));
        await using var _ = db;

        var card = await CardAsync(db, service);

        Assert.Equal(0, card.Declarations);
        Assert.Equal(0.0, card.TotalHours);
        Assert.Null(card.Avg);
    }
}
