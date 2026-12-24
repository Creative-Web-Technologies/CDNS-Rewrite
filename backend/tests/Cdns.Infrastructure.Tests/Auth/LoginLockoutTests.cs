using Cdns.Application.Auth;
using Cdns.Application.Interfaces;
using Cdns.Domain.Entities.MemberLoginTables;
using Cdns.Domain.Entities.MemberSignupTables;
using Cdns.Domain.Enums;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Security;
using Cdns.Infrastructure.Services.Activity;
using Cdns.Infrastructure.Services.Auth;
using Cdns.Infrastructure.Tests.Activity;
using Cdns.Infrastructure.Tests.AuthLimits;
using Cdns.Infrastructure.Tests.Email;
using Microsoft.Extensions.Logging.Abstractions;

namespace Cdns.Infrastructure.Tests.Auth;

/// <summary>The counting rule on its own: failures newer than the latest reset marker.</summary>
public class LoginLockoutPolicyTests
{
    private static readonly DateTimeOffset T = new(2026, 12, 9, 8, 0, 0, TimeSpan.Zero);

    private static LockoutActivityRow Row(long id, MemberActivityEvent e, int seconds = 0) =>
        new(id, e.ToString(), T.AddSeconds(seconds));

    [Fact]
    public void NoMarker_CountsEveryFailure_OfBothKinds()
    {
        var rows = new[]
        {
            Row(1, MemberActivityEvent.LoginFailed),
            Row(2, MemberActivityEvent.PasswordChangeFailed, 1),
            Row(3, MemberActivityEvent.LoginFailed, 2),
        };
        Assert.Equal(3, LoginLockoutPolicy.CountFailures(rows));
    }

    [Fact]
    public void OnlyFailuresAfterTheLatestMarkerCount_EqualTimesBreakOnRowId()
    {
        var rows = new[]
        {
            Row(1, MemberActivityEvent.LoginFailed),
            Row(2, MemberActivityEvent.LoginSucceeded, 5),
            Row(3, MemberActivityEvent.LoginFailed, 5),   // same time, later row: counts
            Row(4, MemberActivityEvent.AccountUnlocked, 10),
            Row(5, MemberActivityEvent.LoginFailed, 10),  // same time, later row: counts
            Row(6, MemberActivityEvent.LoginFailed, 11),
        };
        Assert.Equal(2, LoginLockoutPolicy.CountFailures(rows));
    }

    [Fact]
    public void OtherEventsAreIgnored_IncludingAccountLocked()
    {
        var rows = new[]
        {
            Row(1, MemberActivityEvent.LoginFailed),
            Row(2, MemberActivityEvent.Logout, 1),
            Row(3, MemberActivityEvent.PasswordResetRequested, 2),
            Row(4, MemberActivityEvent.AccountLocked, 3),
            Row(5, MemberActivityEvent.LoginFailed, 3),
        };
        Assert.Equal(2, LoginLockoutPolicy.CountFailures(rows));
    }
}

/// <summary>The lockout end to end over an InMemory activity table and a hand-moved clock.</summary>
public class LoginLockoutTests
{
    private const string Email = "lock@x.lk";
    private const string Password = "Correct#Pass1";
    private const long MemberId = 1;

    private sealed class Kit
    {
        public required string DbName { get; init; }
        public required CdnsDbContext Db { get; init; }
        public required ManualClock Clock { get; init; }
        public required MemberActivityLogger Logger { get; init; }
        public required InMemoryLockoutStore Store { get; init; }
        public required LoginService Login { get; init; }

        public bool Locked => Db.MemberUsers.Single().IsWrongAttempt;
        public int Rows(string activity) => Db.MemberActivityLogs.Count(r => r.Activity == activity);
    }

    private static Kit NewKit(
        UserStatusType status = UserStatusType.Active, MemberType type = MemberType.Member,
        bool requiredEreg = false, bool eregOk = false)
    {
        var name = ActivityTestDoubles.NewDbName();
        var db = TestHelpers.CreateDb(name);
        var (hash, salt) = new Pbkdf2PasswordHasher().HashNewPassword(Password);
        db.MemberUsers.Add(new MemberUser
        {
            MemberId = MemberId, UserName = Email, Password = hash, PasswordSalt = salt,
            MemberType = type, UserStatusType = status, RequiredEregVerification = requiredEreg,
            Member = new Member { MemberId = MemberId, Email = Email, FirstName = "Lee", LastName = "Lock" },
        });
        db.SaveChanges();

        var clock = new ManualClock();
        var logger = ActivityTestDoubles.RealLogger(db, clock: clock);
        var store = LockoutTestKit.Store(db, clock);
        return new Kit
        {
            DbName = name, Db = db, Clock = clock, Logger = logger, Store = store,
            Login = LockoutTestKit.Login(db, logger, store, clock, eregOk),
        };
    }

    private static async Task Fail(Kit k, int times)
    {
        for (var i = 0; i < times; i++)
            Assert.IsType<LoginResult.InvalidCredentials>(await k.Login.LoginAsync(Email, "wrong"));
    }

    [Fact]
    public async Task FiveWrongPasswords_LockOnTheFifth_AndWriteOneLockRow()
    {
        var k = NewKit();
        await using var _ = k.Db;

        await Fail(k, 4);
        Assert.False(k.Locked);

        // The 5th keeps today's generic answer but sets the lock.
        await Fail(k, 1);
        Assert.True(k.Locked);
        Assert.Equal(k.Clock.GetUtcNow(), k.Db.MemberUsers.Single().LastLoginAttemptDateTime);
        Assert.Equal(5, k.Rows("LoginFailed"));
        Assert.Equal(1, k.Rows("AccountLocked"));

        // Even the right password is refused while locked, and blocked attempts write nothing.
        Assert.IsType<LoginResult.AccountLocked>(await k.Login.LoginAsync(Email, Password));
        Assert.Equal(6, k.Db.MemberActivityLogs.Count());
    }

    [Fact]
    public async Task FailureJustInsideTheWindow_StillCounts()
    {
        var k = NewKit();
        await using var _ = k.Db;

        await Fail(k, 4);
        k.Clock.Advance(TimeSpan.FromMinutes(20) - TimeSpan.FromSeconds(1));
        await Fail(k, 1);

        Assert.True(k.Locked);
    }

    [Fact]
    public async Task FailureExactlyTwentyMinutesOld_DropsOut()
    {
        var k = NewKit();
        await using var _ = k.Db;

        await Fail(k, 4);
        k.Clock.Advance(TimeSpan.FromMinutes(20));
        await Fail(k, 4); // the first four are out of the window: count is 4, not 8

        Assert.False(k.Locked);
        await Fail(k, 1);
        Assert.True(k.Locked);
    }

    [Fact]
    public async Task WindowSlides_ItIsNotFixedFromTheFirstFailure()
    {
        var k = NewKit();
        await using var _ = k.Db;

        await Fail(k, 1);                                 // minute 0
        k.Clock.Advance(TimeSpan.FromMinutes(15));
        await Fail(k, 1);                                 // 15
        k.Clock.Advance(TimeSpan.FromMinutes(1));
        await Fail(k, 1);                                 // 16
        k.Clock.Advance(TimeSpan.FromMinutes(1));
        await Fail(k, 1);                                 // 17
        k.Clock.Advance(TimeSpan.FromMinutes(4));
        await Fail(k, 1);                                 // 21: minute 0 has dropped out, 15–21 = 4
        Assert.False(k.Locked);

        k.Clock.Advance(TimeSpan.FromMinutes(1));
        await Fail(k, 1);                                 // 22: 5 inside the last 20 minutes
        Assert.True(k.Locked);
    }

    [Fact]
    public async Task SuccessfulLogin_RestartsTheCount()
    {
        var k = NewKit();
        await using var _ = k.Db;

        await Fail(k, 4);
        Assert.IsType<LoginResult.Success>(await k.Login.LoginAsync(Email, Password));
        await Fail(k, 4);
        Assert.False(k.Locked);

        await Fail(k, 1);
        Assert.True(k.Locked);
    }

    [Theory]
    [InlineData(MemberActivityEvent.PasswordReset)]
    [InlineData(MemberActivityEvent.PasswordChanged)]
    [InlineData(MemberActivityEvent.AccountUnlocked)]
    [InlineData(MemberActivityEvent.LoginSucceeded)]
    public async Task EachResetMarker_RestartsTheCount(MemberActivityEvent marker)
    {
        var k = NewKit();
        await using var _ = k.Db;

        await Fail(k, 4);
        await k.Logger.LogAsync(MemberId, marker, "test"); // same clock time as the failures: row order decides
        await Fail(k, 4);
        Assert.False(k.Locked);

        await Fail(k, 1);
        Assert.True(k.Locked);
    }

    [Fact]
    public async Task ResetVerifyOtp_Unlocks_WritesAccountUnlocked_AndRestartsTheCount()
    {
        var k = NewKit();
        await using var _ = k.Db;
        var otp = new OtpChallengeStore(TestCache.Create(), k.Clock);
        var reset = new PasswordResetService(k.Db, new Pbkdf2PasswordHasher(), new FakeMailService(result: true),
            otp, NullLogger<PasswordResetService>.Instance, k.Logger);

        await Fail(k, 5);
        Assert.True(k.Locked);

        var code = otp.Issue(AuthCacheKeys.ResetOtp(Email));
        Assert.IsType<VerifyOtpResult.Valid>(await reset.VerifyOtpAsync(Email, code.ToString()));
        Assert.False(k.Locked);
        var row = Assert.Single(k.Db.MemberActivityLogs, r => r.Activity == "AccountUnlocked");
        Assert.Contains("ResetOtpVerified", row.ActivityJson);

        // The five failures from before the code no longer count.
        await Fail(k, 4);
        Assert.False(k.Locked);
        await Fail(k, 1);
        Assert.True(k.Locked);
    }

    [Fact]
    public async Task AfterAutoUnlock_TheFirstWrongPasswordCountsAsOne()
    {
        var k = NewKit();
        await using var _ = k.Db;

        await Fail(k, 5);
        Assert.True(k.Locked);

        k.Clock.Advance(TimeSpan.FromMinutes(20) + TimeSpan.FromSeconds(1));
        await Fail(k, 1); // auto-unlocks, then counts as 1
        Assert.False(k.Locked);

        await Fail(k, 3); // 4
        Assert.False(k.Locked);
        await Fail(k, 1); // 5
        Assert.True(k.Locked);
    }

    [Fact]
    public async Task LockStillHoldsJustBeforeTwentyMinutes()
    {
        var k = NewKit();
        await using var _ = k.Db;

        await Fail(k, 5);
        k.Clock.Advance(TimeSpan.FromMinutes(20));
        Assert.IsType<LoginResult.AccountLocked>(await k.Login.LoginAsync(Email, Password));

        k.Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.IsType<LoginResult.Success>(await k.Login.LoginAsync(Email, Password));
    }

    [Fact]
    public async Task Restart_NewServiceAndStoreInstances_KeepTheCount()
    {
        var k = NewKit();
        await using var _ = k.Db;
        await Fail(k, 4);

        // "Restart": a new context, logger, store, cache and service on the same database.
        await using var db2 = LockoutTestKit.OpenSameDb(k.DbName);
        var store2 = LockoutTestKit.Store(db2, k.Clock);
        var login2 = LockoutTestKit.Login(db2, ActivityTestDoubles.RealLogger(db2, clock: k.Clock), store2, k.Clock);

        Assert.IsType<LoginResult.InvalidCredentials>(await login2.LoginAsync(Email, "wrong"));
        Assert.True(db2.MemberUsers.Single().IsWrongAttempt);
    }

    [Fact]
    public async Task ParallelWrongPasswords_LoseNoCount_AndLockExactlyOnce()
    {
        var k = NewKit();
        await using var _ = k.Db;
        const int requests = 8;

        // One store shared like the database; each "request" has its own context and service.
        var store = LockoutTestKit.StoreForName(k.DbName, k.Clock);
        var contexts = Enumerable.Range(0, requests).Select(_ => LockoutTestKit.OpenSameDb(k.DbName)).ToList();
        try
        {
            var results = await Task.WhenAll(contexts.Select(db => Task.Run(() =>
                LockoutTestKit.Login(db, ActivityTestDoubles.RealLogger(db, clock: k.Clock), store, k.Clock)
                    .LoginAsync(Email, "wrong"))));

            await using var check = LockoutTestKit.OpenSameDb(k.DbName);
            Assert.True(check.MemberUsers.Single().IsWrongAttempt);
            Assert.Equal(requests, check.MemberActivityLogs.Count(r => r.Activity == "LoginFailed"));
            Assert.Equal(1, check.MemberActivityLogs.Count(r => r.Activity == "AccountLocked"));

            // Requests 5–8 by commit order all see 5 or more; one flips the lock, the rest answer "locked".
            Assert.All(results, r => Assert.True(r is LoginResult.InvalidCredentials or LoginResult.AccountLocked));
            Assert.True(results.Count(r => r is LoginResult.AccountLocked) >= 3);
        }
        finally
        {
            foreach (var c in contexts) await c.DisposeAsync();
        }
    }

    [Fact]
    public async Task LosingTheLockRace_AnswersAsLocked_AndWritesNoLockRow()
    {
        var k = NewKit();
        await using var _ = k.Db;
        var login = LockoutTestKit.Login(k.Db, k.Logger, new LosesRaceLockoutStore(k.Store), k.Clock);

        for (var i = 0; i < 4; i++)
            Assert.IsType<LoginResult.InvalidCredentials>(await login.LoginAsync(Email, "wrong"));

        Assert.IsType<LoginResult.AccountLocked>(await login.LoginAsync(Email, "wrong"));
        Assert.True(k.Locked);
        Assert.Equal(0, k.Rows("AccountLocked")); // the simulated winner is the one that logs it
    }

    [Fact]
    public async Task UnknownUser_IsNeverCounted()
    {
        var k = NewKit();
        await using var _ = k.Db;

        for (var i = 0; i < 6; i++)
            Assert.IsType<LoginResult.InvalidCredentials>(await k.Login.LoginAsync("nobody@x.lk", "wrong"));

        Assert.Empty(k.Db.MemberActivityLogs);
        Assert.False(k.Locked);
    }

    [Fact]
    public async Task InactiveUser_IsNeverCounted_AndGetsTheWrongPasswordAnswer()
    {
        var k = NewKit(status: UserStatusType.NotActive);
        await using var _ = k.Db;

        for (var i = 0; i < 6; i++)
            Assert.IsType<LoginResult.InvalidCredentials>(await k.Login.LoginAsync(Email, "wrong"));

        Assert.Empty(k.Db.MemberActivityLogs);
        Assert.False(k.Locked);
    }

    [Fact]
    public async Task EregFailures_CountTheSameWay_FifthAnswersLocked()
    {
        var k = NewKit(type: MemberType.CompanyMasterMember, requiredEreg: true, eregOk: false);
        await using var _ = k.Db;

        for (var i = 0; i < 4; i++)
            Assert.IsType<LoginResult.InvalidCredentials>(await k.Login.LoginAsync(Email, "wrong"));
        Assert.False(k.Locked);

        Assert.IsType<LoginResult.AccountLocked>(await k.Login.LoginAsync(Email, "wrong"));
        Assert.True(k.Locked);
        Assert.Equal(5, k.Rows("LoginFailed"));
        Assert.Equal(1, k.Rows("AccountLocked"));
    }

    [Fact]
    public async Task FailureRowWriteError_Surfaces_AndIsNotSwallowed()
    {
        var k = NewKit();
        await using var _ = k.Db;
        var broken = new LoginLockoutStore(new ThrowingScopeFactory(), new Microsoft.AspNetCore.Http.HttpContextAccessor(), k.Clock);
        var login = LockoutTestKit.Login(k.Db, k.Logger, broken, k.Clock);

        await Assert.ThrowsAsync<InvalidOperationException>(() => login.LoginAsync(Email, "wrong"));
    }
}
