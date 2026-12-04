using Cdns.Application.DTOs.Sync;
using Cdns.Application.Interfaces;
using Cdns.Domain.Enums;
using Cdns.Infrastructure.ExternalServices;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Sync;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Cdns.Infrastructure.Tests.Sync;

/// <summary>
/// Integration tests for the eReg sync against a REAL Postgres
/// (the SQL function sync_ereg_master_members cannot run in EF's in-memory database).
///
/// Every test starts from a freshly migrated, empty database.
/// Connection: CDNS_EREG_TEST_CONNECTION. The database name MUST end with "_test",
/// because these tests DELETE and recreate it.
/// Spec: docs/ereg-sync-spec.md
/// </summary>
public class EregSyncRunnerTests : IAsyncLifetime
{
    private static readonly string ConnectionString =
        Environment.GetEnvironmentVariable("CDNS_EREG_TEST_CONNECTION")
        ?? "Host=localhost;Port=5432;Database=cdns_ereg_test;Username=postgres;Password=postgres";

    // ---------- setup ----------

    public async Task InitializeAsync()
    {
        // Safety: never wipe a real database by mistake.
        var dbName = new NpgsqlConnectionStringBuilder(ConnectionString).Database;
        if (dbName is null || !dbName.EndsWith("_test", StringComparison.Ordinal))
            throw new InvalidOperationException(
                $"Refusing to run: these tests DELETE the database, and '{dbName}' does not end with '_test'.");

        await using var db = NewDb();
        await db.Database.EnsureDeletedAsync();
        await db.Database.MigrateAsync(); // all migrations, incl. EregSyncSchema + the SQL function
    }

    public Task DisposeAsync() => Task.CompletedTask;

    // ---------- helpers ----------

    private static CdnsDbContext NewDb() => TestHelpers.CreateNpgsqlContext(ConnectionString);

    private static Task<EregSyncRunResult> RunAsync(params EregTradeUserRow[] rows) =>
        RunAsync(new FakeEregTradeUserSource(rows));

    private static async Task<EregSyncRunResult> RunAsync(IEregTradeUserSource source)
    {
        await using var db = NewDb();
        var runner = new EregSyncRunner(
            db, source, new EregMasterMemberWriter(db), NullLogger<EregSyncRunner>.Instance);
        return await runner.RunAsync(CancellationToken.None);
    }

    private static EregTradeUserRow Row(long id, string email, string company, string tin) =>
        new() { EregId = id, Username = email, Company = company, Tin = tin };

    // ---------- tests ----------

    // 1. The same check you did by hand with --ereg-sync-once (spec B4: counts are reported).
    [Fact]
    public async Task FirstRun_WithFakeRows_ReportsExpectedCounts()
    {
        var result = await RunAsync(new FakeEregTradeUserSource());

        Assert.Equal(EregSyncRunStatus.Succeeded, result.Status);
        Assert.Equal(9, result.RowsRead);
        Assert.Equal(7, result.RowsValid);
        Assert.Equal(1, result.SkippedEmptyUsername);   // 90009
        Assert.Equal(1, result.RejectedInvalidTin);     // 90008
        Assert.Equal(1, result.FlaggedRiskyTin);        // 90005

        var write = Assert.IsType<EregMasterMemberWriteResult>(result.Write);
        Assert.Equal(7, write.CompaniesInserted);
        Assert.Equal(0, write.CompaniesUpdated);
        Assert.Equal(6, write.MembersInserted);         // 90006 + 90007 share one email
        Assert.Equal(6, write.MemberUsersInserted);
        Assert.Equal(7, write.MappingsInserted);
        Assert.Equal(0, write.ExistingMembersSkipped);
        Assert.Equal(0, write.CompaniesNotInEreg);
    }

    // 2. Safe to run every 10 minutes: the same data a second time changes nothing.
    [Fact]
    public async Task SecondRun_WithSameData_ChangesNothing()
    {
        await RunAsync(new FakeEregTradeUserSource());

        var second = await RunAsync(new FakeEregTradeUserSource());

        Assert.Equal(EregSyncRunStatus.Succeeded, second.Status);
        Assert.Equal(new EregMasterMemberWriteResult(0, 0, 0, 0, 0, 0, 0), second.Write);
    }

    // 3. Spec A8 (lowercase) + A11 (one master can own many companies).
    [Fact]
    public async Task SameEmailDifferentCase_BecomesOneMaster_WithTwoCompanies()
    {
        await RunAsync(new FakeEregTradeUserSource());

        await using var db = NewDb();

        // "twoco@mail.lk" and "TwoCo@mail.lk " -> one member.
        var member = Assert.Single(await db.Members.Where(m => m.Email == "twoco@mail.lk").ToListAsync());
        Assert.Equal(MemberType.CompanyMasterMember, member.MemberType);
        Assert.Equal(2, await db.CompanyMemberMappings.CountAsync(x => x.MemberId == member.MemberId));

        // Stored lowercase, never in the original case.
        Assert.True(await db.Members.AnyAsync(m => m.Email == "boss@xyz.lk"));
        Assert.False(await db.Members.AnyAsync(m => m.Email == "Boss@XYZ.LK"));
    }

    // 4. Spec B1 (the "1234" fix): a new master has NO password and cannot log in
    //    until eReg activation.
    [Fact]
    public async Task NewMaster_HasNoPassword_AndIsNotActive()
    {
        await RunAsync(Row(1, "owner@abc.lk", "ABC Traders", "123456789"));

        await using var db = NewDb();
        var member = await db.Members.SingleAsync(m => m.Email == "owner@abc.lk");
        var login = await db.MemberUsers.SingleAsync(u => u.MemberId == member.MemberId);

        Assert.Null(login.Password);
        Assert.Null(login.PasswordSalt);
        Assert.Equal(0, login.ActivationCode);
        Assert.Equal(UserStatusType.NotActive, login.UserStatusType);
        Assert.True(login.RequiredEregVerification);
        Assert.Equal(MemberType.CompanyMasterMember, login.MemberType);
        Assert.Equal("owner@abc.lk", login.UserName);
    }
}