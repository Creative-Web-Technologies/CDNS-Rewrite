using Cdns.Application.DTOs.Sync;
using Cdns.Application.Interfaces;
using Cdns.Domain.Enums;
using Cdns.Infrastructure.ExternalServices;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Sync;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Cdns.Domain.Entities.MemberSignupTables;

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
        // 5. Spec A3 + D2: eReg changes are copied, but an admin's status decision is never overwritten.
    [Fact]
    public async Task CompanyChangedInEreg_IsUpdated_ButStatusIsNotTouched()
    {
        await RunAsync(Row(1, "a@x.lk", "Old Name", "123456789"));

        // An admin suspends the company in CDNS (2 = Suspended).
        await using (var db = NewDb())
        {
            var c = await db.Companies.SingleAsync(x => x.ERegSystemReferenceNumber == "1");
            c.CompanyStatusEnum = 2;
            await db.SaveChangesAsync();
        }

        // eReg now has a new name and a new TIN for the same eReg user.
        var result = await RunAsync(Row(1, "a@x.lk", "New Name", "987654321-1"));

        Assert.Equal(1, result.Write!.CompaniesUpdated);

        await using var check = NewDb();
        var company = await check.Companies.SingleAsync(x => x.ERegSystemReferenceNumber == "1");
        Assert.Equal("New Name", company.CompanyName);
        Assert.Equal("987654321", company.TinNumber);    // first 9 (A10)
        Assert.Equal("987654321-1", company.TinRaw);     // full TIN kept (B17)
        Assert.Equal(2, company.CompanyStatusEnum);      // still Suspended
    }

    // 6. Spec D3: a normal member with the same email is NOT turned into a master
    //    (legacy left these accounts "half-promoted").
    [Fact]
    public async Task ExistingNormalMember_IsSkipped_NotPromoted()
    {
        await using (var db = NewDb())
        {
            db.Members.Add(new Member { FirstName = "Normal", Email = "normal@x.lk", MemberType = MemberType.Member });
            await db.SaveChangesAsync();
        }

        var result = await RunAsync(Row(2, "normal@x.lk", "Normal Co", "223456789"));

        var write = result.Write!;
        Assert.Equal(1, write.ExistingMembersSkipped);
        Assert.Equal(1, write.CompaniesInserted);  // the company itself is still created
        Assert.Equal(0, write.MembersInserted);
        Assert.Equal(0, write.MemberUsersInserted);
        Assert.Equal(0, write.MappingsInserted);   // ...but not linked to the normal member

        await using var check = NewDb();
        var member = await check.Members.SingleAsync(m => m.Email == "normal@x.lk");
        Assert.Equal(MemberType.Member, member.MemberType);
        Assert.False(await check.MemberUsers.AnyAsync(u => u.MemberId == member.MemberId));
    }

    // 7. Spec D1: a company that disappears from eReg is reported, never deleted.
    [Fact]
    public async Task CompanyGoneFromEreg_IsReported_NotDeleted()
    {
        await RunAsync(
            Row(1, "a@x.lk", "A Co", "123456789"),
            Row(2, "b@x.lk", "B Co", "223456789"));

        // Next run: eReg user 2 is no longer active.
        var result = await RunAsync(Row(1, "a@x.lk", "A Co", "123456789"));

        Assert.Equal(1, result.Write!.CompaniesNotInEreg);

        await using var check = NewDb();
        var gone = await check.Companies.SingleAsync(x => x.ERegSystemReferenceNumber == "2");
        Assert.False(gone.IsDeleted);
        Assert.Equal(1, gone.CompanyStatusEnum);   // still Active: status is the admin's job
    }

    // 8. Spec D6: a link an admin removed (soft-deleted) stays removed.
    [Fact]
    public async Task SoftDeletedLink_IsNotRestored()
    {
        await RunAsync(Row(1, "a@x.lk", "A Co", "123456789"));

        await using (var db = NewDb())
        {
            var link = await db.CompanyMemberMappings.SingleAsync();
            link.IsDeleted = true;
            await db.SaveChangesAsync();
        }

        var result = await RunAsync(Row(1, "a@x.lk", "A Co", "123456789"));

        Assert.Equal(0, result.Write!.MappingsInserted);

        await using var check = NewDb();
        var after = await check.CompanyMemberMappings.SingleAsync();  // still only one row
        Assert.True(after.IsDeleted);
    }

    // 9. 0 rows from eReg = failed run, nothing written, error recorded (spec B3: legacy hid errors).
    [Fact]
    public async Task ZeroRowsFromEreg_FailsAndWritesNothing()
    {
        var result = await RunAsync(new FakeEregTradeUserSource(Array.Empty<EregTradeUserRow>()));

        Assert.Equal(EregSyncRunStatus.Failed, result.Status);
        Assert.Null(result.Write);
        Assert.Contains("0 active users", result.Error);

        await using var check = NewDb();
        Assert.False(await check.Companies.AnyAsync(c => c.ERegSystemReferenceNumber != null));

        var run = await check.TaskScheduleAppDetails.SingleAsync(a => a.AppId == EregSyncRunner.AppId);
        Assert.False(run.IsSuccess);
        Assert.Contains("0 active users", run.Errors);
    }

    // 10. A successful run is recorded (AppName "EReg", same as legacy).
    [Fact]
    public async Task SuccessfulRun_IsRecorded()
    {
        await RunAsync(Row(1, "a@x.lk", "A Co", "123456789"));

        await using var check = NewDb();
        var run = await check.TaskScheduleAppDetails.SingleAsync(a => a.AppId == EregSyncRunner.AppId);
        Assert.Equal("EReg", run.AppName);
        Assert.True(run.IsSuccess);
        Assert.Null(run.Errors);
        Assert.NotNull(run.LastRunDateTime);
    }

    // 11. The lock (Step 6): while another run holds it, this run skips and writes nothing.
    [Fact]
    public async Task WhileAnotherRunHoldsTheLock_RunIsSkipped()
    {
        // Pretend another sync is running: hold the same lock in a separate connection.
        await using var other = new NpgsqlConnection(ConnectionString);
        await other.OpenAsync();
        await using var otherTx = await other.BeginTransactionAsync();
        await using (var take = new NpgsqlCommand("SELECT pg_advisory_xact_lock(@key)", other, otherTx))
        {
            take.Parameters.AddWithValue("key", EregSyncRunner.RunLockKey);
            await take.ExecuteScalarAsync();
        }

        var result = await RunAsync(Row(1, "a@x.lk", "A Co", "123456789"));

        Assert.Equal(EregSyncRunStatus.SkippedAlreadyRunning, result.Status);
        Assert.Null(result.Write);

        await using var check = NewDb();
        Assert.False(await check.Companies.AnyAsync(c => c.ERegSystemReferenceNumber == "1"));
        Assert.False(await check.TaskScheduleAppDetails.AnyAsync(a => a.AppId == EregSyncRunner.AppId));

        await otherTx.RollbackAsync(); // "other run" finishes; lock released
    }
}