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
using EFCore.NamingConventions;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace Cdns.Infrastructure.Tests;

// PostgreSQL tests for Acknowledge and Disclaim. The claim is one conditional UPDATE
// (ExecuteUpdate), which EF Core's InMemory provider does not support, so these tests
// live here instead of in the InMemory classes they were moved from.
//
// They run only when CDNS_TEST_CLAIM_CONNECTION names a throwaway, empty PostgreSQL
// database. Without it they are reported as skipped. The database must have no tables
// before the first run: EnsureCreated does nothing if any table already exists.
// Every test empties the tables first, so run them one at a time (the collection below
// is not parallel).

[CollectionDefinition(ClaimPostgresCollection.Name, DisableParallelization = true)]
public sealed class ClaimPostgresCollectionDefinition;

public static class ClaimPostgresCollection
{
    public const string Name = "ClaimPostgres";
}

/// <summary>
/// A [Fact] that is skipped when CDNS_TEST_CLAIM_CONNECTION is not set. When the variable is
/// set, the test runs, and the database guard in ClaimPgDatabase can still make it fail.
/// </summary>
public sealed class ClaimPostgresFactAttribute : FactAttribute
{
    public ClaimPostgresFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ClaimPgDatabase.EnvVar)))
            Skip = $"Set {ClaimPgDatabase.EnvVar} to a throwaway, empty PostgreSQL database to run these tests.";
    }
}

/// <summary><see cref="ClaimPostgresFactAttribute"/> for tests with data rows.</summary>
public sealed class ClaimPostgresTheoryAttribute : TheoryAttribute
{
    public ClaimPostgresTheoryAttribute() => Skip = new ClaimPostgresFactAttribute().Skip;
}

/// <summary>Connection, schema and cleanup for the claim tests on the throwaway database.</summary>
internal static class ClaimPgDatabase
{
    public const string EnvVar = "CDNS_TEST_CLAIM_CONNECTION";
    private const string ProtectedDatabase = "cdns_dev";

    private static readonly object SchemaGate = new();
    private static bool _schemaReady;

    /// <summary>
    /// The connection string. Refuses cdns_dev, and any database whose name does not contain
    /// "test", because the tests empty every table in it.
    /// </summary>
    public static string ConnectionString()
    {
        var cs = Environment.GetEnvironmentVariable(EnvVar);
        if (string.IsNullOrWhiteSpace(cs))
            throw new InvalidOperationException($"{EnvVar} is not set. ClaimPostgresFact should have skipped this test.");

        var database = new NpgsqlConnectionStringBuilder(cs).Database ?? string.Empty;
        if (string.Equals(database, ProtectedDatabase, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The claim tests refuse to run against cdns_dev.");
        if (!database.Contains("test", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                $"The claim tests need a throwaway database whose name contains 'test' (got '{database}').");

        return cs;
    }

    /// <summary>
    /// A context on the database with every table created by EnsureCreated (once per run,
    /// never migrations), every table emptied, and the four completion rules seeded.
    /// </summary>
    public static CdnsDbContext OpenFresh(string connectionString)
    {
        var db = OpenAdditional(connectionString);
        lock (SchemaGate)
        {
            if (!_schemaReady)
            {
                db.Database.EnsureCreated();
                _schemaReady = true;
            }
        }

        Empty(db);
        TestHelpers.SeedCompletionRules(db);
        return db;
    }

    /// <summary>A second context on the same database, for racing two requests. Does not reset.</summary>
    public static CdnsDbContext OpenAdditional(string connectionString) =>
        new(new DbContextOptionsBuilder<CdnsDbContext>()
            .UseNpgsql(connectionString)
            .UseSnakeCaseNamingConvention()
            .AddInterceptors(new UtcDateTimeOffsetInterceptor(), new UtcDateTimeOffsetCommandInterceptor())
            .Options);

    private static void Empty(CdnsDbContext db)
    {
        var tables = db.Model.GetEntityTypes()
            .Select(e => e.GetTableName())
            .Where(t => t is not null)
            .Distinct()
            .Select(t => $"\"{t}\"")
            .ToList();
        if (tables.Count == 0) return;

        // Test-only cleanup on the throwaway database named by CDNS_TEST_CLAIM_CONNECTION.
        // The table names come from the EF model, not from input, so there is nothing to inject.
#pragma warning disable EF1002
        db.Database.ExecuteSqlRaw($"TRUNCATE {string.Join(", ", tables)} CASCADE");
#pragma warning restore EF1002
    }
}

/// <summary>Rows the foreign keys need, so the subscription graph is valid on PostgreSQL.</summary>
internal static class ClaimSeed
{
    public const int PlanId = 1;
    public static readonly DateTime StatusBase = new(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTimeOffset RequestedAt = new(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);

    public static void Company(CdnsDbContext db, int id, string name, string tin, int status = (int)CompanyStatusEnum.Active)
    {
        db.Companies.Add(new Company
        {
            CompanyId = id, CompanyName = name, TinNumber = tin,
            IsDeleted = false, CompanyStatusEnum = status,
        });
        db.SaveChanges();
    }

    public static void Member(CdnsDbContext db, long id, string first, string last, string email, MemberType type)
    {
        db.Members.Add(new Member { MemberId = id, FirstName = first, LastName = last, Email = email, MemberType = type });
        db.SaveChanges();
    }

    /// <summary>
    /// A member's subscription to a company, with its plan and request rows and a valid key.
    /// The request id equals the subscription id.
    /// </summary>
    public static void Membership(
        CdnsDbContext db, IMemberSubscriptionKeyService keys, IBusinessClock clock,
        long subId, long memberId, int companyId, int subType, long masterId,
        int actionType = (int)SubscriptionActionTypeEnum.General,
        DateTimeOffset? expiry = null)
    {
        if (!db.Subscriptions.Any(s => s.SubscriptionId == PlanId))
        {
            db.Subscriptions.Add(new Subscription
            {
                SubscriptionId = PlanId, SubscriptionName = "Gold", Description = "Gold plan",
                Amount = 0m, NoOfActiveDuration = 1,
                SubscriptionDurationTypeEnum = (int)SubscriptionDurationTypeEnum.Months,
                SubscriptionTypeEnum = subType, IsDeleted = false, IsDefault = false,
                SubscriptionActionTypeEnum = actionType, SubscriptionStatusEnum = 0,
            });
        }

        db.SubscriptionRequests.Add(new SubscriptionRequest
        {
            SubscriptionRequestId = subId, MemberId = memberId, CompanyId = null,
            RequestedDateTime = RequestedAt, GlobalIdentity = Guid.NewGuid(), IsDeleted = false,
        });
        db.SaveChanges();

        var sub = new MemberSubscription
        {
            MemberSubscriptionId = subId, MemberId = memberId, CompanyId = companyId,
            CompanyMasterMemberId = masterId,
            MemberSubscriptionStatusEnum = (int)MemberSubscriptionStatusEnum.Activate,
            ExpiryDate = expiry ?? clock.StartOfToday().AddDays(30), PaidAmount = 0m,
            SubscriptionTypeEnum = subType, SubscriptionActionTypeEnum = actionType,
            SubscriptionName = "Gold", NoOfActiveDuration = 1,
            SubscriptionDurationTypeEnum = (int)SubscriptionDurationTypeEnum.Months,
            SubscriptionRequestId = subId, SubscriptionId = PlanId,
        };
        db.MemberSubscriptions.Add(sub);
        db.SaveChanges();
        sub.Key = keys.Generate(sub);
        db.SaveChanges();
    }

    public static CusDecService Service(CdnsDbContext db, ICurrentUser user, IBusinessClock clock, IMemberSubscriptionKeyService keys) =>
        new(db, user, clock, TestHelpers.SubscriptionScope(db, user, keys, clock));

    public static CusDec AddCusDec(
        CdnsDbContext db, long id,
        int? declarantCompanyId = 1, int? consigneeCompanyId = null,
        long? declarantClaimedBy = null, long? consigneeClaimedBy = null,
        long? declarantDisclaimedBy = null, long? consigneeDisclaimedBy = null,
        long? declarantCompletedBy = null, long? consigneeCompletedBy = null,
        DateTime? completedAt = null, DateTime? disclaimedAt = null,
        string? office = "COL")
    {
        var c = new CusDec
        {
            CusDecId = id,
            CusDecNumber = $"CD-{id}",
            DeclarantCompanyId = declarantCompanyId,
            ConsigneeCompanyId = consigneeCompanyId,
            DeclarantCompanyName = "Decl Co",
            ConsigneeCompanyName = "Cons Co",
            DeclarantClaimedById = declarantClaimedBy,
            DeclarantClaimedDateTime = declarantClaimedBy is null ? null : StatusBase,
            ConsigneeClaimedById = consigneeClaimedBy,
            ConsigneeClaimedDateTime = consigneeClaimedBy is null ? null : StatusBase,
            DeclarantDisclaimedById = declarantDisclaimedBy,
            DeclarantDisclaimedDateTime = declarantDisclaimedBy is null ? null : (disclaimedAt ?? StatusBase),
            ConsigneeDisclaimedById = consigneeDisclaimedBy,
            ConsigneeDisclaimedDateTime = consigneeDisclaimedBy is null ? null : (disclaimedAt ?? StatusBase),
            DeclarantCompletedById = declarantCompletedBy,
            DeclarantCompletedDateTime = declarantCompletedBy is null ? null : (completedAt ?? StatusBase),
            ConsigneeCompletedById = consigneeCompletedBy,
            ConsigneeCompletedDateTime = consigneeCompletedBy is null ? null : (completedAt ?? StatusBase),
            CusDecDate = StatusBase,
            LastSyncDateTime = StatusBase,
            OfficeCode = office,
            GlobalIdentity = Guid.NewGuid(),
            CusDecExternalSystemNumber = id,
        };
        db.CusDecs.Add(c);
        return c;
    }

    public static CusDecListQuery Query(
        string tab = "tracking", string state = "all", int page = 1, int pageSize = 4)
        => new(tab, state, null, null, null, null, null, page, pageSize, null, null, null);

    /// <summary>The claim and disclaim columns of one row, read fresh (not from the tracker).</summary>
    public static async Task<ClaimState> ReadStateAsync(CdnsDbContext db, long cusDecId)
    {
        var c = await db.CusDecs.AsNoTracking().SingleAsync(x => x.CusDecId == cusDecId);
        return new ClaimState(
            c.DeclarantClaimedById, c.DeclarantClaimedDateTime, c.DeclarantDisclaimedById, c.DeclarantDisclaimedDateTime,
            c.ConsigneeClaimedById, c.ConsigneeClaimedDateTime, c.ConsigneeDisclaimedById, c.ConsigneeDisclaimedDateTime,
            c.DeclarantCompletedById, c.DeclarantCompletedDateTime, c.ConsigneeCompletedById, c.ConsigneeCompletedDateTime);
    }
}

internal sealed record ClaimState(
    long? DeclarantClaimedById, DateTime? DeclarantClaimedDateTime,
    long? DeclarantDisclaimedById, DateTime? DeclarantDisclaimedDateTime,
    long? ConsigneeClaimedById, DateTime? ConsigneeClaimedDateTime,
    long? ConsigneeDisclaimedById, DateTime? ConsigneeDisclaimedDateTime,
    long? DeclarantCompletedById, DateTime? DeclarantCompletedDateTime,
    long? ConsigneeCompletedById, DateTime? ConsigneeCompletedDateTime);

/// <summary>
/// The moved Acknowledge and Disclaim tests from CusDecServiceTests, on PostgreSQL. Test
/// bodies are unchanged except where noted: the row is read back with AsNoTracking, because
/// the conditional update does not refresh entities that are already tracked.
/// </summary>
[Collection(ClaimPostgresCollection.Name)]
public class CusDecClaimServicePostgresTests
{
    private const int CompanyId = 1;
    private const long MemberOwner = 1;
    private const long MasterId = 10;
    private const long SubId = 100;

    private static readonly DateTimeOffset Now = new(2026, 11, 23, 6, 0, 0, TimeSpan.Zero);

    private sealed class Harness
    {
        public required CdnsDbContext Db { get; init; }
        public required FakeBusinessClock Clock { get; init; }
        public required IMemberSubscriptionKeyService Keys { get; init; }
        public required CusDecService Service { get; init; }
    }

    private static Harness NewHarness(
        ICurrentUser user,
        int subType    = (int)SubscriptionTypeEnum.Declarant,
        int actionType = (int)SubscriptionActionTypeEnum.General,
        int companyStatus = (int)CompanyStatusEnum.Active,
        long memberId  = MemberOwner,
        long masterId  = MasterId,
        DateTimeOffset? expiry = null)
    {
        var db    = ClaimPgDatabase.OpenFresh(ClaimPgDatabase.ConnectionString());
        var clock = new FakeBusinessClock(Now);
        var keys  = FakeKeyServiceFactory.Create();

        ClaimSeed.Company(db, CompanyId, "Acme", "123456789", companyStatus);
        ClaimSeed.Member(db, memberId, "Mandy", "Member", "m@t", MemberType.Member);
        if (masterId != memberId)
            ClaimSeed.Member(db, masterId, "Marty", "Master", "x@t", MemberType.CompanyMasterMember);
        ClaimSeed.Membership(db, keys, clock, SubId, memberId, CompanyId, subType, masterId, actionType,
            expiry ?? clock.StartOfToday().AddDays(30));

        return new Harness
        {
            Db = db, Clock = clock, Keys = keys,
            Service = ClaimSeed.Service(db, user, clock, keys),
        };
    }

    private static CusDecListQuery Query(
        string tab = "tracking", string state = "all", int page = 1, int pageSize = 4)
        => ClaimSeed.Query(tab, state, page, pageSize);

    [ClaimPostgresFact]
    public async Task ConsigneeSubscription_MatchesConsigneeColumns_AndClaims()
    {
        var h = NewHarness(new FakeCurrentUser(MemberOwner), subType: (int)SubscriptionTypeEnum.Consignee);
        await using var _ = h.Db;

        ClaimSeed.Company(h.Db, 999, "Declarant Co", "999999999");
        ClaimSeed.AddCusDec(h.Db, 1, declarantCompanyId: 999, consigneeCompanyId: CompanyId);
        await h.Db.SaveChangesAsync();

        var ack = await h.Service.AcknowledgeAsync(SubId, 1);
        Assert.Equal(CusDecActionStatus.Ok, ack.Status);

        var c = await h.Db.CusDecs.AsNoTracking().SingleAsync(x => x.CusDecId == 1);
        Assert.Equal(MemberOwner, c.ConsigneeClaimedById);
        Assert.Null(c.DeclarantClaimedById);
    }

    [ClaimPostgresFact]
    public async Task OtherMember_GetsNotFound()
    {
        var h = NewHarness(new FakeCurrentUser(memberId: 2));
        await using var _ = h.Db;
        ClaimSeed.AddCusDec(h.Db, 1);
        await h.Db.SaveChangesAsync();

        Assert.Equal(SubscriptionAccessCode.NotFound, (await h.Service.GetSubscriptionStripAsync(SubId)).Code);
        Assert.Equal(SubscriptionAccessCode.NotFound, (await h.Service.GetCusDecsAsync(SubId, Query())).Code);
        Assert.Equal(SubscriptionAccessCode.NotFound, (await h.Service.AcknowledgeAsync(SubId, 1)).Access);
    }

    [ClaimPostgresFact]
    public async Task CusDecFromAnotherCompany_IsNotFoundOnAcknowledge()
    {
        var h = NewHarness(new FakeCurrentUser(MemberOwner));
        await using var _ = h.Db;
        ClaimSeed.Company(h.Db, 777, "Other Co", "777777777");
        ClaimSeed.AddCusDec(h.Db, 1, declarantCompanyId: 777); // different company
        await h.Db.SaveChangesAsync();

        var ack = await h.Service.AcknowledgeAsync(SubId, 1);
        Assert.Equal(SubscriptionAccessCode.Ok, ack.Access);
        Assert.Equal(CusDecActionStatus.CusDecNotFound, ack.Status);
    }

    [ClaimPostgresFact]
    public async Task OnlyForAcknowledgement_Works_AndFlagsContainersBlocked()
    {
        var h = NewHarness(new FakeCurrentUser(MemberOwner),
            actionType: (int)SubscriptionActionTypeEnum.OnlyForAcknowledgement);
        await using var _ = h.Db;
        ClaimSeed.AddCusDec(h.Db, 1);
        await h.Db.SaveChangesAsync();

        var strip = (await h.Service.GetSubscriptionStripAsync(SubId)).Value!;
        Assert.True(strip.ContainersBlocked);
        Assert.True(strip.OnlyForAcknowledgement);

        var list = (await h.Service.GetCusDecsAsync(SubId, Query())).Value!;
        Assert.True(list.ContainersBlocked);

        var ack = await h.Service.AcknowledgeAsync(SubId, 1);
        Assert.Equal(CusDecActionStatus.Ok, ack.Status);
    }

    [ClaimPostgresFact]
    public async Task Acknowledge_IsIdempotent_AndRecordsClaimer()
    {
        var h = NewHarness(new FakeCurrentUser(MemberOwner));
        await using var _ = h.Db;
        ClaimSeed.AddCusDec(h.Db, 1);
        await h.Db.SaveChangesAsync();

        var first = await h.Service.AcknowledgeAsync(SubId, 1);
        Assert.Equal(CusDecActionStatus.Ok, first.Status);
        Assert.Equal("inprogress", first.Item!.State);
        Assert.Equal("Mandy Member", first.Item.ClaimedByName);

        var firstClaimAt = (await ClaimSeed.ReadStateAsync(h.Db, 1)).DeclarantClaimedDateTime;

        var second = await h.Service.AcknowledgeAsync(SubId, 1);
        Assert.Equal(CusDecActionStatus.Ok, second.Status);
        Assert.Equal(firstClaimAt, (await ClaimSeed.ReadStateAsync(h.Db, 1)).DeclarantClaimedDateTime);
    }

    [ClaimPostgresFact]
    public async Task Acknowledge_RejectedWhenAlreadyDisclaimed()
    {
        var h = NewHarness(new FakeCurrentUser(MemberOwner));
        await using var _ = h.Db;
        ClaimSeed.AddCusDec(h.Db, 1, declarantDisclaimedBy: MemberOwner);
        await h.Db.SaveChangesAsync();

        var ack = await h.Service.AcknowledgeAsync(SubId, 1);
        Assert.Equal(CusDecActionStatus.AlreadyDisclaimed, ack.Status);
        Assert.Null((await ClaimSeed.ReadStateAsync(h.Db, 1)).DeclarantClaimedById);
    }

    [ClaimPostgresFact]
    public async Task Disclaim_AllowedWhenUnclaimed_AndIdempotent()
    {
        // Disclaim an unclaimed (New) row → OK; re-disclaim by the same member is a no-op.
        var h = NewHarness(new FakeCurrentUser(MemberOwner));
        await using var _ = h.Db;
        ClaimSeed.AddCusDec(h.Db, 1);
        await h.Db.SaveChangesAsync();

        var first = await h.Service.DisclaimAsync(SubId, 1);
        Assert.Equal(CusDecActionStatus.Ok, first.Status);
        Assert.Equal("disclaimed", first.Item!.Tab);
        var disclaimAt = (await ClaimSeed.ReadStateAsync(h.Db, 1)).DeclarantDisclaimedDateTime;

        var second = await h.Service.DisclaimAsync(SubId, 1);
        Assert.Equal(CusDecActionStatus.Ok, second.Status);
        var stored = await ClaimSeed.ReadStateAsync(h.Db, 1);
        Assert.Equal(disclaimAt, stored.DeclarantDisclaimedDateTime);
        Assert.Equal(MemberOwner, stored.DeclarantDisclaimedById);
    }

    [ClaimPostgresFact]
    public async Task Disclaim_AfterClaim_Returns409AlreadyClaimed()
    {
        // Acknowledge first, then try to disclaim → AlreadyClaimed (409).
        var h = NewHarness(new FakeCurrentUser(MemberOwner));
        await using var _ = h.Db;
        ClaimSeed.AddCusDec(h.Db, 1, declarantClaimedBy: MemberOwner);
        await h.Db.SaveChangesAsync();

        var r = await h.Service.DisclaimAsync(SubId, 1);
        Assert.Equal(CusDecActionStatus.AlreadyClaimed, r.Status);
        // Disclaimer column must NOT have been written.
        Assert.Null((await ClaimSeed.ReadStateAsync(h.Db, 1)).DeclarantDisclaimedById);
    }

    [ClaimPostgresFact]
    public async Task Disclaim_ByTheClaimant_ReturnsAlreadyClaimed_AndChangesNothing()
    {
        // The member who claimed the row tries to disclaim it, e.g. from another tab.
        var h = NewHarness(new FakeCurrentUser(MemberOwner));
        await using var _ = h.Db;
        ClaimSeed.AddCusDec(h.Db, 1);
        await h.Db.SaveChangesAsync();
        Assert.Equal(CusDecActionStatus.Ok, (await h.Service.AcknowledgeAsync(SubId, 1)).Status);
        var before = await ClaimSeed.ReadStateAsync(h.Db, 1);

        var r = await h.Service.DisclaimAsync(SubId, 1);

        Assert.Equal(CusDecActionStatus.AlreadyClaimed, r.Status);
        Assert.Equal("inprogress", r.Item!.State);
        Assert.Equal(before, await ClaimSeed.ReadStateAsync(h.Db, 1));
    }

    [ClaimPostgresFact]
    public async Task Master_UsingMembersSubscriptionId_GetsNotFound()
    {
        var (db, asMaster, _) = SeedMasterWithMemberUnder();
        await using var _db = db;

        Assert.Equal(SubscriptionAccessCode.NotFound,
            (await asMaster.GetSubscriptionStripAsync(MemberUnderSubId)).Code);
        Assert.Equal(SubscriptionAccessCode.NotFound,
            (await asMaster.GetCusDecsAsync(MemberUnderSubId, Query())).Code);
        Assert.Equal(SubscriptionAccessCode.NotFound,
            (await asMaster.AcknowledgeAsync(MemberUnderSubId, 1)).Access);
        Assert.Equal(SubscriptionAccessCode.NotFound,
            (await asMaster.DisclaimAsync(MemberUnderSubId, 1)).Access);
        Assert.Equal(SubscriptionAccessCode.NotFound,
            (await asMaster.CompleteAsync(MemberUnderSubId, 1)).Access);
        Assert.Equal(SubscriptionAccessCode.NotFound,
            (await asMaster.ReopenAsync(MemberUnderSubId, 1)).Access);

        Assert.True((await asMaster.GetSubscriptionStripAsync(MasterOwnSubId)).IsOk);
    }

    private const long MasterOwnSubId   = 200;
    private const long MemberUnderSubId = 201;
    private const long MemberUnderId    = 2;

    private static (CdnsDbContext Db, CusDecService AsMaster, CusDecService AsMember) SeedMasterWithMemberUnder()
    {
        var db    = ClaimPgDatabase.OpenFresh(ClaimPgDatabase.ConnectionString());
        var clock = new FakeBusinessClock(Now);
        var keys  = FakeKeyServiceFactory.Create();

        ClaimSeed.Company(db, CompanyId, "Acme", "123456789");
        ClaimSeed.Member(db, MasterId, "Marty", "Master", "x@t", MemberType.CompanyMasterMember);
        ClaimSeed.Member(db, MemberUnderId, "Mandy", "Member", "m@t", MemberType.Member);
        ClaimSeed.Membership(db, keys, clock, MasterOwnSubId, MasterId, CompanyId,
            (int)SubscriptionTypeEnum.Declarant, MasterId);
        ClaimSeed.Membership(db, keys, clock, MemberUnderSubId, MemberUnderId, CompanyId,
            (int)SubscriptionTypeEnum.Declarant, MasterId);

        return (
            db,
            ClaimSeed.Service(db, new FakeMasterUser(MasterId), clock, keys),
            ClaimSeed.Service(db, new FakeCurrentUser(MemberUnderId), clock, keys));
    }
}

/// <summary>
/// The moved Acknowledge and Disclaim tests from CusDecMemberVisibilityTests, on PostgreSQL.
/// Two expectations change with the approved rule: a colleague's existing claim or disclaim
/// now returns a conflict, not Ok. Each such test is renamed to say so.
/// </summary>
[Collection(ClaimPostgresCollection.Name)]
public class CusDecClaimVisibilityPostgresTests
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
    private static Harness Build(ICurrentUser user, long ownerId)
    {
        var db    = ClaimPgDatabase.OpenFresh(ClaimPgDatabase.ConnectionString());
        var clock = new FakeBusinessClock(Now);
        var keys  = FakeKeyServiceFactory.Create();

        ClaimSeed.Company(db, CompanyId, "Acme", "111");
        ClaimSeed.Member(db, MeId, "Mandy", "Member", "me@t", MemberType.Member);
        ClaimSeed.Member(db, OtherId, "Olive", "Other", "other@t", MemberType.Member);
        ClaimSeed.Member(db, MasterId, "Marty", "Master", "master@t", MemberType.CompanyMasterMember);
        ClaimSeed.Membership(db, keys, clock, SubId, ownerId, CompanyId,
            (int)SubscriptionTypeEnum.Declarant, MasterId);

        AddDataset(db);
        db.SaveChanges();

        return new Harness
        {
            Db      = db,
            Service = ClaimSeed.Service(db, user, clock, keys),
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
            CusDecDate = StatusBase, LastSyncDateTime = StatusBase, OfficeCode = office,
            GlobalIdentity = Guid.NewGuid(), CusDecExternalSystemNumber = id,
        };
        db.CusDecs.Add(c);
        return c;
    }

    private static CusDecListQuery Query(string tab = "tracking", string state = "all",
        string? search = null, int page = 1, int pageSize = 10, bool onlyMine = false)
        => new(tab, state, search, null, null, null, null, page, pageSize, null, null, null, onlyMine);

    [ClaimPostgresFact]
    public async Task Member_CompleteAndReopen_ColleagueRows_ReturnNotClaimant()
    {
        var h = Build(new FakeCurrentUser(MeId), MeId);
        await using var _ = h.Db;

        Assert.Equal(CusDecActionStatus.NotClaimant, (await h.Service.CompleteAsync(SubId, OtherInProgress)).Status);
        Assert.Equal(CusDecActionStatus.NotClaimant, (await h.Service.CompleteAsync(SubId, OtherCompleted)).Status);
        Assert.Equal(CusDecActionStatus.NotClaimant, (await h.Service.ReopenAsync(SubId, OtherCompleted)).Status);

        // Nothing was written to the colleague's rows.
        var stored = await h.Db.CusDecs.AsNoTracking().SingleAsync(c => c.CusDecId == OtherCompleted);
        Assert.Equal(OtherId, stored.DeclarantClaimedById);
        Assert.NotNull(stored.DeclarantCompletedDateTime);
    }

    // ── Member: acknowledge, disclaim on colleague rows ───────────────────────

    [ClaimPostgresFact]
    public async Task Member_Acknowledge_ColleagueClaimed_ReturnsAlreadyClaimed_ShowsColleagueName_KeepsClaimer()
    {
        var h = Build(new FakeCurrentUser(MeId), MeId);
        await using var _ = h.Db;

        var response = await h.Service.AcknowledgeAsync(SubId, OtherInProgress);

        Assert.Equal(CusDecActionStatus.AlreadyClaimed, response.Status);
        Assert.Contains("Olive", response.Item!.ClaimedByName);
        var stored = await h.Db.CusDecs.AsNoTracking().SingleAsync(c => c.CusDecId == OtherInProgress);
        Assert.Equal(OtherId, stored.DeclarantClaimedById);   // no override
    }

    [ClaimPostgresFact]
    public async Task Member_Acknowledge_ColleagueCompleted_ReturnsAlreadyClaimed_NoWrite()
    {
        var h = Build(new FakeCurrentUser(MeId), MeId);
        await using var _ = h.Db;

        var response = await h.Service.AcknowledgeAsync(SubId, OtherCompleted);

        Assert.Equal(CusDecActionStatus.AlreadyClaimed, response.Status);
        var stored = await h.Db.CusDecs.AsNoTracking().SingleAsync(c => c.CusDecId == OtherCompleted);
        Assert.Equal(OtherId, stored.DeclarantClaimedById);
        Assert.Equal(OtherId, stored.DeclarantCompletedById);
    }

    [ClaimPostgresFact]
    public async Task Member_Acknowledge_ColleagueDisclaimed_ReturnsAlreadyDisclaimed_NoWrite()
    {
        var h = Build(new FakeCurrentUser(MeId), MeId);
        await using var _ = h.Db;

        var response = await h.Service.AcknowledgeAsync(SubId, OtherDisclaimed);

        Assert.Equal(CusDecActionStatus.AlreadyDisclaimed, response.Status);
        var stored = await h.Db.CusDecs.AsNoTracking().SingleAsync(c => c.CusDecId == OtherDisclaimed);
        Assert.Equal(OtherId, stored.DeclarantDisclaimedById);
        Assert.Null(stored.DeclarantClaimedById);
    }

    [ClaimPostgresFact]
    public async Task Member_Disclaim_ColleagueClaimed_ReturnsAlreadyClaimed_NoWrite()
    {
        var h = Build(new FakeCurrentUser(MeId), MeId);
        await using var _ = h.Db;

        var response = await h.Service.DisclaimAsync(SubId, OtherInProgress);

        Assert.Equal(CusDecActionStatus.AlreadyClaimed, response.Status);
        var stored = await h.Db.CusDecs.AsNoTracking().SingleAsync(c => c.CusDecId == OtherInProgress);
        Assert.Equal(OtherId, stored.DeclarantClaimedById);
        Assert.Null(stored.DeclarantDisclaimedById);      // no override
    }

    [ClaimPostgresFact]
    public async Task Member_Disclaim_ColleagueDisclaimed_ReturnsAlreadyDisclaimed_KeepsColleagueDisclaim()
    {
        var h = Build(new FakeCurrentUser(MeId), MeId);
        await using var _ = h.Db;

        var response = await h.Service.DisclaimAsync(SubId, OtherDisclaimed);

        Assert.Equal(CusDecActionStatus.AlreadyDisclaimed, response.Status);
        Assert.Contains("Olive", response.Item!.DisclaimedByName);
        var stored = await h.Db.CusDecs.AsNoTracking().SingleAsync(c => c.CusDecId == OtherDisclaimed);
        Assert.Equal(OtherId, stored.DeclarantDisclaimedById);   // permanent, not overwritten
    }

    [ClaimPostgresFact]
    public async Task Member_Acknowledge_Unclaimed_ClaimsForMe()
    {
        var h = Build(new FakeCurrentUser(MeId), MeId);
        await using var _ = h.Db;

        var response = await h.Service.AcknowledgeAsync(SubId, UnclaimedA);

        Assert.Equal(CusDecActionStatus.Ok, response.Status);
        Assert.NotNull(response.Item!.ClaimedByName);
        var stored = await h.Db.CusDecs.AsNoTracking().SingleAsync(c => c.CusDecId == UnclaimedA);
        Assert.Equal(MeId, stored.DeclarantClaimedById);
    }

    [ClaimPostgresFact]
    public async Task Member_Disclaim_Unclaimed_DisclaimsForMe()
    {
        var h = Build(new FakeCurrentUser(MeId), MeId);
        await using var _ = h.Db;

        var response = await h.Service.DisclaimAsync(SubId, UnclaimedB);

        Assert.Equal(CusDecActionStatus.Ok, response.Status);
        var stored = await h.Db.CusDecs.AsNoTracking().SingleAsync(c => c.CusDecId == UnclaimedB);
        Assert.Equal(MeId, stored.DeclarantDisclaimedById);
    }

    [ClaimPostgresFact]
    public async Task Member_Acknowledge_OwnDisclaimed_StillConflicts()
    {
        var h = Build(new FakeCurrentUser(MeId), MeId);
        await using var _ = h.Db;

        var response = await h.Service.AcknowledgeAsync(SubId, MineDisclaimed);

        Assert.Equal(CusDecActionStatus.AlreadyDisclaimed, response.Status);
    }

    // ── Master: the same company side ────────────────────────────────────────

    [ClaimPostgresFact]
    public async Task Master_Acknowledge_ColleagueClaim_ReturnsAlreadyClaimed_ShowsColleagueName()
    {
        var h = Build(new FakeMasterUser(MasterId), MasterId);
        await using var _ = h.Db;

        var response = await h.Service.AcknowledgeAsync(SubId, OtherInProgress);

        Assert.Equal(CusDecActionStatus.AlreadyClaimed, response.Status);
        Assert.NotNull(response.Item!.ClaimedByName);
    }

    [ClaimPostgresFact]
    public async Task Master_CompleteAndDisclaim_ColleagueClaim_ReturnUnchangedStatuses()
    {
        var h = Build(new FakeMasterUser(MasterId), MasterId);
        await using var _ = h.Db;

        Assert.Equal(CusDecActionStatus.NotClaimant, (await h.Service.CompleteAsync(SubId, OtherInProgress)).Status);
        Assert.Equal(CusDecActionStatus.AlreadyClaimed, (await h.Service.DisclaimAsync(SubId, OtherInProgress)).Status);
    }
}

/// <summary>
/// Concurrency tests: two DbContexts on the same database, with the two requests started
/// together. Each round is one pair of racing requests on a fresh row.
/// </summary>
[Collection(ClaimPostgresCollection.Name)]
public class CusDecClaimRacePostgresTests
{
    private const int CompanyId = 1;       // declarant company
    private const int OtherCompanyId = 2;  // consignee company
    private const long Member1 = 1;
    private const long Member2 = 2;
    private const long SubMember1Declarant = 100;  // member 1, company 1, declarant
    private const long SubMember2Declarant = 101;  // member 2, company 1, declarant
    private const long SubMember2Consignee = 102;  // member 2, company 2, consignee
    private const int Rounds = 10;

    private static readonly DateTimeOffset Now = new(2026, 11, 23, 6, 0, 0, TimeSpan.Zero);

    private sealed class Race : IDisposable
    {
        public required string ConnectionString { get; init; }
        public required FakeBusinessClock Clock { get; init; }
        public required IMemberSubscriptionKeyService Keys { get; init; }
        public required CdnsDbContext Db1 { get; init; }
        public required CdnsDbContext Db2 { get; init; }
        public required CusDecService Member1Service { get; init; }
        public required CusDecService Member2Service { get; init; }

        public void Dispose()
        {
            Db1.Dispose();
            Db2.Dispose();
        }
    }

    // Seeds two companies, two members and three subscriptions, on a fresh database.
    private static Race Seed()
    {
        var cs = ClaimPgDatabase.ConnectionString();
        var db1 = ClaimPgDatabase.OpenFresh(cs);
        var db2 = ClaimPgDatabase.OpenAdditional(cs);
        var clock = new FakeBusinessClock(Now);
        var keys = FakeKeyServiceFactory.Create();

        ClaimSeed.Company(db1, CompanyId, "Acme", "111111111");
        ClaimSeed.Company(db1, OtherCompanyId, "Beta", "222222222");
        ClaimSeed.Member(db1, Member1, "Mandy", "Member", "m1@t", MemberType.Member);
        ClaimSeed.Member(db1, Member2, "Olive", "Other", "m2@t", MemberType.Member);
        ClaimSeed.Membership(db1, keys, clock, SubMember1Declarant, Member1, CompanyId,
            (int)SubscriptionTypeEnum.Declarant, masterId: Member1);
        ClaimSeed.Membership(db1, keys, clock, SubMember2Declarant, Member2, CompanyId,
            (int)SubscriptionTypeEnum.Declarant, masterId: Member1);
        ClaimSeed.Membership(db1, keys, clock, SubMember2Consignee, Member2, OtherCompanyId,
            (int)SubscriptionTypeEnum.Consignee, masterId: Member1);

        return new Race
        {
            ConnectionString = cs,
            Clock = clock,
            Keys = keys,
            Db1 = db1,
            Db2 = db2,
            Member1Service = ClaimSeed.Service(db1, new FakeCurrentUser(Member1), clock, keys),
            Member2Service = ClaimSeed.Service(db2, new FakeCurrentUser(Member2), clock, keys),
        };
    }

    // One request's worth of work: its own DbContext and service, as the scoped DI
    // registrations (AddDbContext and AddScoped<ICusDecService>) give each HTTP request.
    private static async Task<CusDecActionResponse> AcknowledgeInOwnRequestAsync(
        Race race, long memberId, long memberSubscriptionId, long cusDecId)
    {
        using var db = ClaimPgDatabase.OpenAdditional(race.ConnectionString);
        var service = ClaimSeed.Service(db, new FakeCurrentUser(memberId), race.Clock, race.Keys);
        return await service.AcknowledgeAsync(memberSubscriptionId, cusDecId);
    }

    // Two requests that start together. The gate releases both before either one runs.
    private static async Task<(T First, U Second)> Race2<T, U>(Func<Task<T>> first, Func<Task<U>> second)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var a = Start(gate.Task, first);
        var b = Start(gate.Task, second);
        gate.SetResult();
        return (await a, await b);
    }

    private static async Task<T> Start<T>(Task gate, Func<Task<T>> call)
    {
        await gate;
        return await call();
    }

    private static void AddRaceCusDec(CdnsDbContext db, long id, int? consigneeCompanyId = null) =>
        ClaimSeed.AddCusDec(db, id, declarantCompanyId: CompanyId, consigneeCompanyId: consigneeCompanyId);

    [ClaimPostgresFact]
    public async Task TwoMembers_AcknowledgeSameSide_ExactlyOneWins()
    {
        using var race = Seed();

        for (long id = 1; id <= Rounds; id++)
        {
            AddRaceCusDec(race.Db1, id);
            await race.Db1.SaveChangesAsync();

            var (a, b) = await Race2(
                () => race.Member1Service.AcknowledgeAsync(SubMember1Declarant, id),
                () => race.Member2Service.AcknowledgeAsync(SubMember2Declarant, id));

            Assert.Equal(1, new[] { a, b }.Count(r => r.Status == CusDecActionStatus.Ok));
            var loser = a.Status == CusDecActionStatus.Ok ? b : a;
            var winnerId = a.Status == CusDecActionStatus.Ok ? Member1 : Member2;

            Assert.Equal(CusDecActionStatus.AlreadyClaimed, loser.Status);
            var stored = await ClaimSeed.ReadStateAsync(race.Db1, id);
            Assert.Equal(winnerId, stored.DeclarantClaimedById);
            Assert.Null(stored.DeclarantDisclaimedById);
        }
    }

    [ClaimPostgresFact]
    public async Task AcknowledgeAgainstDisclaim_ExactlyOneWins()
    {
        using var race = Seed();

        for (long id = 1; id <= Rounds; id++)
        {
            AddRaceCusDec(race.Db1, id);
            await race.Db1.SaveChangesAsync();

            var (ack, disclaim) = await Race2(
                () => race.Member1Service.AcknowledgeAsync(SubMember1Declarant, id),
                () => race.Member2Service.DisclaimAsync(SubMember2Declarant, id));

            Assert.Equal(1, new[] { ack, disclaim }.Count(r => r.Status == CusDecActionStatus.Ok));
            var stored = await ClaimSeed.ReadStateAsync(race.Db1, id);

            if (ack.Status == CusDecActionStatus.Ok)
            {
                Assert.Equal(CusDecActionStatus.AlreadyClaimed, disclaim.Status);
                Assert.Equal(Member1, stored.DeclarantClaimedById);
                Assert.Null(stored.DeclarantDisclaimedById);
            }
            else
            {
                Assert.Equal(CusDecActionStatus.AlreadyDisclaimed, ack.Status);
                Assert.Equal(Member2, stored.DeclarantDisclaimedById);
                Assert.Null(stored.DeclarantClaimedById);
            }
        }
    }

    [ClaimPostgresFact]
    public async Task DeclarantAndConsigneeSides_BothSucceed()
    {
        using var race = Seed();

        for (long id = 1; id <= Rounds; id++)
        {
            AddRaceCusDec(race.Db1, id, consigneeCompanyId: OtherCompanyId);
            await race.Db1.SaveChangesAsync();

            var (declarant, consignee) = await Race2(
                () => race.Member1Service.AcknowledgeAsync(SubMember1Declarant, id),
                () => race.Member2Service.AcknowledgeAsync(SubMember2Consignee, id));

            Assert.Equal(CusDecActionStatus.Ok, declarant.Status);
            Assert.Equal(CusDecActionStatus.Ok, consignee.Status);

            var stored = await ClaimSeed.ReadStateAsync(race.Db1, id);
            Assert.Equal(Member1, stored.DeclarantClaimedById);
            Assert.Equal(Member2, stored.ConsigneeClaimedById);
            Assert.Null(stored.DeclarantDisclaimedById);
            Assert.Null(stored.ConsigneeDisclaimedById);
        }
    }

    [ClaimPostgresFact]
    public async Task SameMember_TwiceAtOnce_BothOk_OneClaimRecorded()
    {
        using var race = Seed();

        for (long id = 1; id <= Rounds; id++)
        {
            AddRaceCusDec(race.Db1, id);
            await race.Db1.SaveChangesAsync();

            // Each call gets its own context and service, as two requests would.
            var (first, second) = await Race2(
                () => AcknowledgeInOwnRequestAsync(race, Member1, SubMember1Declarant, id),
                () => AcknowledgeInOwnRequestAsync(race, Member1, SubMember1Declarant, id));

            Assert.Equal(CusDecActionStatus.Ok, first.Status);
            Assert.Equal(CusDecActionStatus.Ok, second.Status);
            Assert.Equal(Member1, (await ClaimSeed.ReadStateAsync(race.Db1, id)).DeclarantClaimedById);
        }
    }

    [ClaimPostgresFact]
    public async Task SecondMember_GetsAlreadyClaimed_WithCurrentRow_AndNothingChanges()
    {
        using var race = Seed();
        AddRaceCusDec(race.Db1, 1);
        await race.Db1.SaveChangesAsync();

        Assert.Equal(CusDecActionStatus.Ok,
            (await race.Member1Service.AcknowledgeAsync(SubMember1Declarant, 1)).Status);
        var before = await ClaimSeed.ReadStateAsync(race.Db1, 1);

        var loser = await race.Member2Service.AcknowledgeAsync(SubMember2Declarant, 1);

        Assert.Equal(CusDecActionStatus.AlreadyClaimed, loser.Status);
        Assert.Equal("Mandy Member", loser.Item!.ClaimedByName);
        Assert.Equal(before, await ClaimSeed.ReadStateAsync(race.Db1, 1));
    }

    [ClaimPostgresFact]
    public async Task SecondMember_DisclaimsAfterColleague_GetsAlreadyDisclaimed_AndNothingChanges()
    {
        using var race = Seed();
        AddRaceCusDec(race.Db1, 1);
        await race.Db1.SaveChangesAsync();

        Assert.Equal(CusDecActionStatus.Ok,
            (await race.Member1Service.DisclaimAsync(SubMember1Declarant, 1)).Status);
        var before = await ClaimSeed.ReadStateAsync(race.Db1, 1);

        var loser = await race.Member2Service.DisclaimAsync(SubMember2Declarant, 1);

        Assert.Equal(CusDecActionStatus.AlreadyDisclaimed, loser.Status);
        Assert.Equal("Mandy Member", loser.Item!.DisclaimedByName);
        Assert.Equal(before, await ClaimSeed.ReadStateAsync(race.Db1, 1));
    }
}
