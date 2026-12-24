using Cdns.Application.Auth;
using Cdns.Application.Interfaces;
using Cdns.Domain.Entities.MemberLoginTables;
using Cdns.Domain.Enums;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Services.Auth;
using Cdns.Infrastructure.Tests.AuthLimits;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Cdns.Infrastructure.Tests.Auth;

// PostgreSQL tests for LoginLockoutStore. TryLockAsync is one conditional UPDATE (ExecuteUpdate),
// which the InMemory provider does not support. Same pattern as CusDecClaimPostgresTests: these run
// only when CDNS_TEST_CLAIM_CONNECTION names a throwaway, empty database whose name contains
// "test" (cdns_dev is refused); otherwise they are reported as skipped.
[Collection(ClaimPostgresCollection.Name)]
public class LoginLockoutStorePostgresTests
{
    private const long MemberId = 1;

    private static (CdnsDbContext Db, LoginLockoutStore Store) NewHarness()
    {
        var cs = ClaimPgDatabase.ConnectionString();
        var db = ClaimPgDatabase.OpenFresh(cs);
        var clock = new ManualClock();

        ClaimSeed.Member(db, MemberId, "Lee", "Lock", "lock@test", MemberType.Member);
        db.MemberUsers.Add(new MemberUser
        {
            MemberId = MemberId, UserName = "lock@test", Password = "x", PasswordSalt = "x",
            CreatedDateTime = clock.GetUtcNow(), LastOtpGeneratedDateTime = clock.GetUtcNow(),
            UserStatusType = UserStatusType.Active, MemberType = MemberType.Member,
        });
        db.SaveChanges();

        // Every scope opens its own connection, as separate requests would.
        var scopes = new ServiceCollection()
            .AddScoped(_ => ClaimPgDatabase.OpenAdditional(cs))
            .BuildServiceProvider()
            .GetRequiredService<IServiceScopeFactory>();

        return (db, new LoginLockoutStore(scopes, new HttpContextAccessor(), clock));
    }

    [ClaimPostgresFact]
    public async Task TryLock_RacingCallers_ExactlyOneFlipsTheLock()
    {
        var (db, store) = NewHarness();
        await using var _ = db;

        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(() => store.TryLockAsync(MemberId))));

        Assert.Equal(1, results.Count(r => r));
        var user = await db.MemberUsers.AsNoTracking().SingleAsync(u => u.MemberId == MemberId);
        Assert.True(user.IsWrongAttempt);
        Assert.NotNull(user.LastLoginAttemptDateTime);

        // Already locked: a later caller does not flip it again.
        Assert.False(await store.TryLockAsync(MemberId));
    }

    [ClaimPostgresFact]
    public async Task RecordFailure_ParallelInserts_TheLastToCountSeesAll()
    {
        var (db, store) = NewHarness();
        await using var _ = db;

        var counts = await Task.WhenAll(Enumerable.Range(0, LoginLockoutPolicy.MaxFailedAttempts).Select(_ =>
            Task.Run(() => store.RecordFailureAndCountAsync(
                MemberId, MemberActivityEvent.LoginFailed, "test", "WrongPassword"))));

        Assert.Equal(LoginLockoutPolicy.MaxFailedAttempts, counts.Max());
        Assert.Equal(LoginLockoutPolicy.MaxFailedAttempts,
            await db.MemberActivityLogs.CountAsync(r => r.Activity == "LoginFailed"));
    }
}
