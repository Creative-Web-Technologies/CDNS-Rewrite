using Cdns.Application.Auth;
using Cdns.Application.Feature.Profile;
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
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;

namespace Cdns.Infrastructure.Tests.Auth;

/// <summary>
/// How login, change-password and reset use the attempt counter, over an InMemory database and a
/// hand-moved clock. The SQL behind the counter is covered by LoginLockoutPostgresTests.
/// </summary>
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

        public MemberUser User => Db.MemberUsers.Single();
        public bool Locked => User.IsWrongAttempt;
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

    private static Kit NewEregKit() =>
        NewKit(UserStatusType.NotActive, MemberType.CompanyMasterMember, requiredEreg: true);

    private static void AssertCounterCleared(Kit k)
    {
        Assert.False(k.Locked);
        Assert.Equal(0, k.User.PasswordAttemptsUsed);
        Assert.Null(k.User.PasswordAttemptWindowStart);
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
    public async Task WindowRestarts_TwentyMinutesAfterItsFirstAttempt()
    {
        var k = NewKit();
        await using var _ = k.Db;

        await Fail(k, 4);
        k.Clock.Advance(TimeSpan.FromMinutes(20));
        await Fail(k, 4); // a new window: 4 used, not 8

        Assert.False(k.Locked);
        await Fail(k, 1);
        Assert.True(k.Locked);
    }

    [Fact]
    public async Task WindowIsFixedFromItsFirstAttempt_ItDoesNotSlide()
    {
        var k = NewKit();
        await using var _ = k.Db;

        await Fail(k, 1);                                 // minute 0 opens the window
        k.Clock.Advance(TimeSpan.FromMinutes(19));
        await Fail(k, 3);                                 // 19: 4 used
        k.Clock.Advance(TimeSpan.FromMinutes(1));
        await Fail(k, 1);                                 // 20: a new window, 1 used
        Assert.False(k.Locked);
        Assert.Equal(1, k.User.PasswordAttemptsUsed);
        Assert.Equal(k.Clock.GetUtcNow(), k.User.PasswordAttemptWindowStart);

        await Fail(k, 4);                                 // 5 used in the new window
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

    [Fact]
    public async Task PasswordChange_RestartsTheCount_EvenThoughTheMemberWasLoadedBeforeTheReservation()
    {
        var k = NewKit();
        await using var _ = k.Db;
        var store = LockoutTestKit.StoreForName(k.DbName, k.Clock);

        // Separate contexts, like production: the service's copy still says 0 attempts used.
        await using (var db = LockoutTestKit.OpenSameDb(k.DbName))
        {
            var profile = LockoutTestKit.Profile(db, MemberId, k.Logger, store);
            Assert.IsType<ChangePasswordResult.Success>(await profile.ChangePasswordAsync(Password, "NewPass#123"));
        }

        await using var check = LockoutTestKit.OpenSameDb(k.DbName);
        Assert.Equal(0, check.MemberUsers.Single().PasswordAttemptsUsed);
        Assert.Null(check.MemberUsers.Single().PasswordAttemptWindowStart);
    }

    [Fact]
    public async Task ResetWithCode_ClearsTheLockAndTheCount_WithTheNewPassword()
    {
        var k = NewKit();
        await using var _ = k.Db;
        var otp = new OtpChallengeStore(TestCache.Create(), k.Clock);
        var reset = new PasswordResetService(k.Db, new Pbkdf2PasswordHasher(), new FakeMailService(result: true),
            otp, NullLogger<PasswordResetService>.Instance, k.Logger, k.Clock);
        await Fail(k, 5);
        Assert.True(k.Locked);

        var code = otp.Issue(AuthCacheKeys.ResetOtp(Email));
        Assert.IsType<ResetPasswordResult.Success>(await reset.ResetPasswordAsync(Email, code.ToString(), "NewPass#123"));

        AssertCounterCleared(k);
        Assert.IsType<LoginResult.Success>(await k.Login.LoginAsync(Email, "NewPass#123"));
    }

    // ── reset-password: when it records AccountUnlocked ───────────────────────

    private static PasswordResetService Reset(Kit k, OtpChallengeStore otp, CdnsDbContext? db = null) =>
        new(db ?? k.Db, new Pbkdf2PasswordHasher(), new FakeMailService(result: true),
            otp, NullLogger<PasswordResetService>.Instance, k.Logger, k.Clock);

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 0)]
    [InlineData(2, 0)]
    [InlineData(3, 0)]
    [InlineData(4, 0)]
    [InlineData(5, 1)] // the fifth locks the account
    public async Task ResetPassword_WritesAccountUnlocked_OnlyForALockedAccount(int failures, int rows)
    {
        var k = NewKit();
        await using var _ = k.Db;
        var otp = new OtpChallengeStore(TestCache.Create(), k.Clock);
        await Fail(k, failures);
        Assert.Equal(rows == 1, k.Locked);

        var code = otp.Issue(AuthCacheKeys.ResetOtp(Email));
        Assert.IsType<ResetPasswordResult.Success>(await Reset(k, otp).ResetPasswordAsync(Email, code.ToString(), "NewPass#123"));

        AssertCounterCleared(k);
        Assert.Equal(1, k.Rows("PasswordReset"));
        var unlocked = k.Db.MemberActivityLogs.Where(r => r.Activity == "AccountUnlocked").ToList();
        Assert.Equal(rows, unlocked.Count);
        Assert.All(unlocked, r =>
        {
            Assert.Equal(MemberId, r.MemberId);
            Assert.Equal("PasswordResetService.ResetPasswordAsync", r.StoredProcedureName);
            Assert.Equal("{\"reason\":\"PasswordReset\"}", r.ActivityJson);
        });
    }

    [Theory]
    [InlineData(20 * 60, 1)]     // the last moment of the lock
    [InlineData(20 * 60 + 1, 0)] // run out, although the flag is still set
    public async Task ResetPassword_WritesAccountUnlocked_OnlyWhileTheLockIsInForce(int secondsAfterTheLock, int rows)
    {
        var k = NewKit();
        await using var _ = k.Db;
        var otp = new OtpChallengeStore(TestCache.Create(), k.Clock);
        await Fail(k, 5);
        k.Clock.Advance(TimeSpan.FromSeconds(secondsAfterTheLock));
        Assert.True(k.Locked);

        var code = otp.Issue(AuthCacheKeys.ResetOtp(Email));
        Assert.IsType<ResetPasswordResult.Success>(await Reset(k, otp).ResetPasswordAsync(Email, code.ToString(), "NewPass#123"));

        AssertCounterCleared(k);
        Assert.Equal(1, k.Rows("PasswordReset"));
        Assert.Equal(rows, k.Rows("AccountUnlocked"));
    }

    [Fact]
    public async Task VerifyOtpThenResetPassword_WritesAccountUnlockedOnce()
    {
        var k = NewKit();
        await using var _ = k.Db;
        var otp = new OtpChallengeStore(TestCache.Create(), k.Clock);
        await Fail(k, 5);

        var code = otp.Issue(AuthCacheKeys.ResetOtp(Email)).ToString();
        Assert.IsType<VerifyOtpResult.Valid>(await Reset(k, otp).VerifyOtpAsync(Email, code));
        Assert.IsType<ResetPasswordResult.Success>(await Reset(k, otp).ResetPasswordAsync(Email, code, "NewPass#123"));

        Assert.Contains("ResetOtpVerified", Assert.Single(k.Db.MemberActivityLogs, r => r.Activity == "AccountUnlocked").ActivityJson);
        Assert.Equal(1, k.Rows("PasswordReset"));
    }

    [Theory]
    [InlineData(false, "NewPass#123")] // wrong code
    [InlineData(true, "weak")]         // right code, weak password
    public async Task ResetPassword_Refused_KeepsTheLock_AndWritesNoRow(bool rightCode, string newPassword)
    {
        var k = NewKit();
        await using var _ = k.Db;
        var otp = new OtpChallengeStore(TestCache.Create(), k.Clock);
        await Fail(k, 5);
        var rowsBefore = k.Db.MemberActivityLogs.Count();

        var code = otp.Issue(AuthCacheKeys.ResetOtp(Email)).ToString();
        var typed = rightCode ? code : code == "111111" ? "222222" : "111111";
        Assert.IsNotType<ResetPasswordResult.Success>(await Reset(k, otp).ResetPasswordAsync(Email, typed, newPassword));

        Assert.True(k.Locked);
        Assert.Equal(rowsBefore, k.Db.MemberActivityLogs.Count());
    }

    private sealed class FailingSave : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            throw new DbUpdateException("not saved");
    }

    [Fact]
    public async Task ResetPassword_ThatCannotBeSaved_KeepsTheLock_AndWritesNoRow()
    {
        var k = NewKit();
        await using var _ = k.Db;
        var otp = new OtpChallengeStore(TestCache.Create(), k.Clock);
        await Fail(k, 5);
        var rowsBefore = k.Db.MemberActivityLogs.Count();
        // The same options as the other contexts, or EF Core gives this one its own empty database.
        await using var failing = new CdnsDbContext(new DbContextOptionsBuilder<CdnsDbContext>()
            .UseInMemoryDatabase(k.DbName)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .AddInterceptors(new FailingSave()).Options);
        Assert.True((await failing.MemberUsers.AsNoTracking().SingleAsync()).IsWrongAttempt);

        var code = otp.Issue(AuthCacheKeys.ResetOtp(Email));
        await Assert.ThrowsAsync<DbUpdateException>(() =>
            Reset(k, otp, failing).ResetPasswordAsync(Email, code.ToString(), "NewPass#123"));

        await using var check = LockoutTestKit.OpenSameDb(k.DbName);
        Assert.True(check.MemberUsers.Single().IsWrongAttempt);
        Assert.Equal(rowsBefore, check.MemberActivityLogs.Count());
    }

    [Fact]
    public async Task CorrectPasswordThatChangesNothing_UsesNoAttempt()
    {
        var k = NewKit();
        await using var _ = k.Db;
        var profile = LockoutTestKit.Profile(k.Db, MemberId, k.Logger, k.Store);
        await Fail(k, 4);

        Assert.IsType<ChangePasswordResult.SameAsCurrent>(await profile.ChangePasswordAsync(Password, Password));
        Assert.IsType<ChangePasswordResult.WeakPassword>(await profile.ChangePasswordAsync(Password, "weak"));

        Assert.Equal(4, k.User.PasswordAttemptsUsed); // given back, and the earlier failures still count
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
            otp, NullLogger<PasswordResetService>.Instance, k.Logger, k.Clock);

        await Fail(k, 5);
        Assert.True(k.Locked);

        var code = otp.Issue(AuthCacheKeys.ResetOtp(Email));
        Assert.IsType<VerifyOtpResult.Valid>(await reset.VerifyOtpAsync(Email, code.ToString()));
        AssertCounterCleared(k);
        var row = Assert.Single(k.Db.MemberActivityLogs, r => r.Activity == "AccountUnlocked");
        Assert.Contains("ResetOtpVerified", row.ActivityJson);

        // The code still works, but there is no longer a lock to end.
        Assert.IsType<VerifyOtpResult.Valid>(await reset.VerifyOtpAsync(Email, code.ToString()));
        Assert.Equal(1, k.Rows("AccountUnlocked"));

        // The five failures from before the code no longer count.
        await Fail(k, 4);
        Assert.False(k.Locked);
        await Fail(k, 1);
        Assert.True(k.Locked);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task ResetVerifyOtp_WithoutALock_RestartsTheCount_AndWritesNoAccountUnlocked(int failures)
    {
        var k = NewKit();
        await using var _ = k.Db;
        var otp = new OtpChallengeStore(TestCache.Create(), k.Clock);
        var reset = new PasswordResetService(k.Db, new Pbkdf2PasswordHasher(), new FakeMailService(result: true),
            otp, NullLogger<PasswordResetService>.Instance, k.Logger, k.Clock);
        await Fail(k, failures);
        Assert.False(k.Locked);

        var code = otp.Issue(AuthCacheKeys.ResetOtp(Email));
        Assert.IsType<VerifyOtpResult.Valid>(await reset.VerifyOtpAsync(Email, code.ToString()));

        AssertCounterCleared(k);
        Assert.Equal(0, k.Rows("AccountUnlocked"));
        Assert.Equal(failures, k.Db.MemberActivityLogs.Count()); // only the failed logins
    }

    /// <summary>The flag stays set after the lock has run out, but the member could already log in.</summary>
    [Theory]
    [InlineData(20 * 60, 1)]     // the last moment of the lock
    [InlineData(20 * 60 + 1, 0)] // run out
    public async Task ResetVerifyOtp_WritesAccountUnlocked_OnlyWhileTheLockIsInForce(int secondsAfterTheLock, int rows)
    {
        var k = NewKit();
        await using var _ = k.Db;
        var otp = new OtpChallengeStore(TestCache.Create(), k.Clock);
        var reset = new PasswordResetService(k.Db, new Pbkdf2PasswordHasher(), new FakeMailService(result: true),
            otp, NullLogger<PasswordResetService>.Instance, k.Logger, k.Clock);
        await Fail(k, 5);
        k.Clock.Advance(TimeSpan.FromSeconds(secondsAfterTheLock));
        Assert.True(k.Locked);

        var code = otp.Issue(AuthCacheKeys.ResetOtp(Email));
        Assert.IsType<VerifyOtpResult.Valid>(await reset.VerifyOtpAsync(Email, code.ToString()));

        AssertCounterCleared(k);
        Assert.Equal(rows, k.Rows("AccountUnlocked"));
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
    public async Task ParallelWrongPasswords_CheckFive_AndLockExactlyOnce()
    {
        var k = NewKit();
        await using var _ = k.Db;
        const int requests = 8;
        var hasher = new RecordingHasher();

        // One store shared like the database; each "request" has its own context and service.
        var store = LockoutTestKit.StoreForName(k.DbName, k.Clock);
        var contexts = Enumerable.Range(0, requests).Select(_ => LockoutTestKit.OpenSameDb(k.DbName)).ToList();
        try
        {
            var results = await Task.WhenAll(contexts.Select(db => Task.Run(() =>
                LockoutTestKit.Login(db, ActivityTestDoubles.RealLogger(db, clock: k.Clock), store, k.Clock, hasher: hasher)
                    .LoginAsync(Email, "wrong"))));

            await using var check = LockoutTestKit.OpenSameDb(k.DbName);
            Assert.True(check.MemberUsers.Single().IsWrongAttempt);
            Assert.Equal(5, hasher.Checked.Count);
            Assert.Equal(5, check.MemberActivityLogs.Count(r => r.Activity == "LoginFailed"));
            Assert.Equal(1, check.MemberActivityLogs.Count(r => r.Activity == "AccountLocked"));
            Assert.Equal(5, results.Count(r => r is LoginResult.InvalidCredentials));
            Assert.Equal(3, results.Count(r => r is LoginResult.AccountLocked));
        }
        finally
        {
            foreach (var c in contexts) await c.DisposeAsync();
        }
    }

    [Fact]
    public async Task AllAttemptsReservedButUnresolved_RefusesWithoutLocking_UntilTheWindowEnds()
    {
        var k = NewKit();
        await using var _ = k.Db;

        // Five requests that never came back, for example because the process stopped.
        for (var i = 0; i < 5; i++)
            Assert.NotNull(await k.Store.TryReserveAsync(MemberId));

        Assert.IsType<LoginResult.AccountLocked>(await k.Login.LoginAsync(Email, Password));
        Assert.False(k.Locked);
        Assert.Empty(k.Db.MemberActivityLogs);

        k.Clock.Advance(TimeSpan.FromMinutes(20));
        Assert.IsType<LoginResult.Success>(await k.Login.LoginAsync(Email, Password));
    }

    [Fact]
    public async Task SuccessfulLogin_LeavesOneSucceededRow_AndNoFailure()
    {
        var k = NewKit();
        await using var _ = k.Db;

        Assert.IsType<LoginResult.Success>(await k.Login.LoginAsync(Email, Password));

        Assert.Equal("LoginSucceeded", Assert.Single(k.Db.MemberActivityLogs).Activity);
        AssertCounterCleared(k);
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
    public async Task ReservationWriteError_Surfaces_AndNothingIsChecked()
    {
        var k = NewKit();
        await using var _ = k.Db;
        var broken = new LoginLockoutStore(new ThrowingScopeFactory(), k.Clock);
        var hasher = new RecordingHasher();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            LockoutTestKit.Login(k.Db, k.Logger, broken, k.Clock, hasher: hasher).LoginAsync(Email, Password));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            LockoutTestKit.Profile(k.Db, MemberId, k.Logger, broken, hasher).ChangePasswordAsync(Password, "NewPass#123"));

        Assert.Empty(hasher.Checked);
    }

    [Fact]
    public async Task ReservationWriteError_NeverCallsEreg()
    {
        var k = NewEregKit();
        await using var _ = k.Db;
        var ereg = new ScriptedEreg(() => true);
        var login = LockoutTestKit.Login(
            k.Db, k.Logger, new LoginLockoutStore(new ThrowingScopeFactory(), k.Clock), k.Clock, ereg: ereg);

        await Assert.ThrowsAsync<InvalidOperationException>(() => login.LoginAsync(Email, "x"));

        Assert.Equal(0, ereg.Calls);
    }

    [Fact]
    public async Task HistoryWriteError_ChangesNeitherTheLockNorTheLogin()
    {
        var k = NewKit();
        await using var _ = k.Db;
        var brokenHistory = new MemberActivityLogger(new ThrowingScopeFactory(),
            new Microsoft.AspNetCore.Http.HttpContextAccessor(), NullLogger<MemberActivityLogger>.Instance, k.Clock);
        var login = LockoutTestKit.Login(k.Db, brokenHistory, k.Store, k.Clock);

        for (var i = 0; i < 5; i++)
            Assert.IsType<LoginResult.InvalidCredentials>(await login.LoginAsync(Email, "wrong"));
        Assert.True(k.Locked);
        Assert.IsType<LoginResult.AccountLocked>(await login.LoginAsync(Email, Password));

        k.Clock.Advance(TimeSpan.FromMinutes(20) + TimeSpan.FromSeconds(1));
        Assert.IsType<LoginResult.Success>(await login.LoginAsync(Email, Password));
        Assert.Empty(k.Db.MemberActivityLogs);
    }

    // ── Client disconnects and eReg ───────────────────────────────────────────

    [Fact]
    public async Task ClientDisconnectsDuringTheCheck_TheAttemptStillCounts()
    {
        var k = NewKit();
        await using var _ = k.Db;

        for (var i = 0; i < 5; i++)
        {
            using var cts = new CancellationTokenSource();
            var hasher = new RecordingHasher(_ => cts.Cancel());
            await LockoutTestKit.Login(k.Db, k.Logger, k.Store, k.Clock, hasher: hasher).LoginAsync(Email, "wrong", cts.Token);
        }

        Assert.True(k.Locked);
        Assert.Equal(5, k.Rows("LoginFailed"));
    }

    [Fact]
    public async Task EregUnavailable_GivesTheAttemptBack_AndSurfaces()
    {
        var k = NewEregKit();
        await using var _ = k.Db;
        var login = LockoutTestKit.Login(k.Db, k.Logger, k.Store, k.Clock,
            ereg: new ScriptedEreg(() => throw new EregUnavailableException("timeout")));

        for (var i = 0; i < 6; i++)
            await Assert.ThrowsAsync<EregUnavailableException>(() => login.LoginAsync(Email, "x"));

        Assert.Equal(0, k.User.PasswordAttemptsUsed);
        Assert.False(k.Locked);
        Assert.Empty(k.Db.MemberActivityLogs);
    }

    [Fact]
    public async Task EregUnavailable_AfterTheClientDisconnected_KeepsTheAttempt()
    {
        var k = NewEregKit();
        await using var _ = k.Db;
        using var cts = new CancellationTokenSource();
        var login = LockoutTestKit.Login(k.Db, k.Logger, k.Store, k.Clock, ereg: new ScriptedEreg(() =>
        {
            cts.Cancel();
            throw new EregUnavailableException("aborted");
        }));

        await Assert.ThrowsAsync<EregUnavailableException>(() => login.LoginAsync(Email, "x", cts.Token));

        Assert.Equal(1, k.User.PasswordAttemptsUsed);
    }

    [Fact]
    public async Task AnyOtherEregError_KeepsTheAttempt()
    {
        var k = NewEregKit();
        await using var _ = k.Db;
        var login = LockoutTestKit.Login(k.Db, k.Logger, k.Store, k.Clock,
            ereg: new ScriptedEreg(() => throw new HttpRequestException("401")));

        await Assert.ThrowsAsync<HttpRequestException>(() => login.LoginAsync(Email, "x"));

        Assert.Equal(1, k.User.PasswordAttemptsUsed);
    }

    [Fact]
    public async Task EregAccepted_UsesNoAttempt_ButDoesNotRestartTheCount()
    {
        var k = NewEregKit();
        await using var _ = k.Db;
        var ok = false;
        var login = LockoutTestKit.Login(k.Db, k.Logger, k.Store, k.Clock, ereg: new ScriptedEreg(() => ok));

        for (var i = 0; i < 4; i++)
            Assert.IsType<LoginResult.InvalidCredentials>(await login.LoginAsync(Email, "x"));
        ok = true;
        for (var i = 0; i < 3; i++)
            Assert.IsType<LoginResult.MasterActivationRequired>(await login.LoginAsync(Email, "x"));
        Assert.Equal(4, k.User.PasswordAttemptsUsed);

        ok = false;
        Assert.IsType<LoginResult.AccountLocked>(await login.LoginAsync(Email, "x"));
        Assert.True(k.Locked);
    }

    // ── Account enumeration ───────────────────────────────────────────────────

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task BlankPassword_GetsTheGenericAnswer_ForEveryUserName_AndUsesNoAttempt(string? blank)
    {
        var k = NewKit();
        await using var _ = k.Db;
        var hasher = new RecordingHasher();
        var login = LockoutTestKit.Login(k.Db, k.Logger, k.Store, k.Clock, hasher: hasher);

        foreach (var user in new[] { Email, "nobody@x.lk" })
            Assert.IsType<LoginResult.InvalidCredentials>(await login.LoginAsync(user, blank!));

        Assert.Empty(hasher.Checked);
        Assert.Equal(0, k.User.PasswordAttemptsUsed);
        Assert.Empty(k.Db.MemberActivityLogs);
    }

    [Fact]
    public async Task UnknownAndInactiveUsers_CostOneHash_LikeAWrongPassword()
    {
        var k = NewKit(status: UserStatusType.Suspended);
        await using var _ = k.Db;
        k.User.IsWrongAttempt = true; // locked before it was suspended: still the generic answer
        k.User.LastLoginAttemptDateTime = k.Clock.GetUtcNow();
        await k.Db.SaveChangesAsync();
        var hasher = new RecordingHasher();
        var login = LockoutTestKit.Login(k.Db, k.Logger, k.Store, k.Clock, hasher: hasher);

        Assert.IsType<LoginResult.InvalidCredentials>(await login.LoginAsync("nobody@x.lk", Password));
        Assert.Single(hasher.Checked);

        Assert.IsType<LoginResult.InvalidCredentials>(await login.LoginAsync(Email, Password));
        Assert.Equal(2, hasher.Checked.Count);
        Assert.Equal(0, k.User.PasswordAttemptsUsed);
    }
}
