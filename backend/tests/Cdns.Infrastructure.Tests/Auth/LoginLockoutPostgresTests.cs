using Cdns.Application.Auth;
using Cdns.Application.Feature.Profile;
using Cdns.Application.Interfaces;
using Cdns.Domain.Entities.MemberLoginTables;
using Cdns.Domain.Enums;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Security;
using Cdns.Infrastructure.Services.Activity;
using Cdns.Infrastructure.Services.Auth;
using Cdns.Infrastructure.Tests.Activity;
using Cdns.Infrastructure.Tests.AuthLimits;
using Cdns.Infrastructure.Tests.Email;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Cdns.Infrastructure.Tests.Auth;

// PostgreSQL tests for the attempt counter. LoginLockoutStore relies on conditional UPDATEs, which
// the InMemory provider does not support, so only these tests prove the limit holds in parallel.
// Same pattern as CusDecClaimPostgresTests: they run only when CDNS_TEST_CLAIM_CONNECTION names a
// throwaway, empty database whose name contains "test" (cdns_dev is refused); otherwise they are
// reported as skipped. The tables come from the EF model (EnsureCreated), not from migrations.
[Collection(ClaimPostgresCollection.Name)]
public class LoginLockoutStorePostgresTests
{
    private const long MemberId = 1;
    private const string Email = "lock@test";
    private const string Right = "Correct#Pass1";
    private const string NewPassword = "NewPass#123";
    private const int Parallel = 30;

    private sealed class Harness(string cs, CdnsDbContext db, ManualClock clock) : IAsyncDisposable
    {
        /// <summary>Every scope opens its own connection, as separate requests would.</summary>
        private readonly IServiceScopeFactory _scopes = new ServiceCollection()
            .AddScoped(_ => ClaimPgDatabase.OpenAdditional(cs))
            .BuildServiceProvider()
            .GetRequiredService<IServiceScopeFactory>();

        public CdnsDbContext Db => db;
        public ManualClock Clock => clock;
        public LoginLockoutStore Store => new(_scopes, clock);
        public MemberActivityLogger Logger => new(
            _scopes, new HttpContextAccessor(), NullLogger<MemberActivityLogger>.Instance, clock);

        public async Task<LoginResult> LoginAsync(string password, IPasswordHasher? hasher = null, IEregService? ereg = null)
        {
            await using var own = ClaimPgDatabase.OpenAdditional(cs);
            return await LockoutTestKit.Login(own, Logger, Store, clock, hasher: hasher, ereg: ereg)
                .LoginAsync(Email, password);
        }

        public async Task<ChangePasswordResult> ChangePasswordAsync(string current, IPasswordHasher? hasher = null)
        {
            await using var own = ClaimPgDatabase.OpenAdditional(cs);
            return await LockoutTestKit.Profile(own, MemberId, Logger, Store, hasher)
                .ChangePasswordAsync(current, NewPassword);
        }

        public Task<MemberUser> UserAsync() => db.MemberUsers.AsNoTracking().SingleAsync(u => u.MemberId == MemberId);

        public Task<int> RowsAsync(string activity) => db.MemberActivityLogs.CountAsync(r => r.Activity == activity);

        public ValueTask DisposeAsync() => db.DisposeAsync();
    }

    private static Harness NewHarness(Action<MemberUser>? change = null, string connectionOptions = "")
    {
        var cs = ClaimPgDatabase.ConnectionString();
        var db = ClaimPgDatabase.OpenFresh(cs);
        var clock = new ManualClock();
        // Whole seconds never show whether a time survives the round trip; PostgreSQL keeps microseconds.
        clock.Advance(TimeSpan.FromTicks(1_234_567));

        ClaimSeed.Member(db, MemberId, "Lee", "Lock", Email, MemberType.Member);
        var (hash, salt) = new Pbkdf2PasswordHasher().HashNewPassword(Right);
        var user = new MemberUser
        {
            MemberId = MemberId, UserName = Email, Password = hash, PasswordSalt = salt,
            CreatedDateTime = clock.GetUtcNow(), LastOtpGeneratedDateTime = clock.GetUtcNow(),
            UserStatusType = UserStatusType.Active, MemberType = MemberType.Member,
        };
        change?.Invoke(user);
        db.MemberUsers.Add(user);
        db.SaveChanges();

        return new Harness(cs + connectionOptions, db, clock);
    }

    private static Task<T[]> InParallel<T>(int count, Func<int, Task<T>> request) =>
        Task.WhenAll(Enumerable.Range(0, count).Select(i => Task.Run(() => request(i))));

    /// <summary>Holds every check open until released, and says when five are running.</summary>
    private sealed class HeldChecks : IDisposable
    {
        private readonly CountdownEvent _started = new(LoginLockoutPolicy.MaxFailedAttempts);
        private readonly ManualResetEventSlim _release = new();

        public HeldChecks() => Hasher = new RecordingHasher(_ =>
        {
            if (!_started.IsSet) _started.Signal();
            Assert.True(_release.Wait(TimeSpan.FromSeconds(30)), "The held check was never released.");
        });

        public RecordingHasher Hasher { get; }
        public Task FiveRunningAsync() => Task.Run(() => Assert.True(_started.Wait(TimeSpan.FromSeconds(30))));
        public void Release() => _release.Set();

        public void Dispose()
        {
            _release.Set();
            _started.Dispose();
        }
    }

    // ── Parallel requests ─────────────────────────────────────────────────────

    [ClaimPostgresFact]
    public async Task Login_ThirtyParallelWrongPasswords_CheckExactlyFive_AndLockOnce()
    {
        await using var h = NewHarness();
        var hasher = new RecordingHasher();

        var results = await InParallel(Parallel, i => h.LoginAsync("wrong" + i, hasher));

        Assert.Equal(5, hasher.Checked.Count);
        Assert.Equal(5, results.Count(r => r is LoginResult.InvalidCredentials));
        Assert.Equal(25, results.Count(r => r is LoginResult.AccountLocked));
        Assert.Equal(5, await h.RowsAsync("LoginFailed"));
        Assert.Equal(1, await h.RowsAsync("AccountLocked"));
        var user = await h.UserAsync();
        Assert.True(user.IsWrongAttempt);
        Assert.Equal(5, user.PasswordAttemptsUsed);
    }

    [ClaimPostgresFact]
    public async Task ChangePassword_ThirtyParallelWrongPasswords_CheckExactlyFive_AndLockOnce()
    {
        await using var h = NewHarness();
        var hasher = new RecordingHasher();

        var results = await InParallel(Parallel, i => h.ChangePasswordAsync("wrong" + i, hasher));

        Assert.Equal(5, hasher.Checked.Count);
        Assert.Equal(4, results.Count(r => r is ChangePasswordResult.IncorrectCurrentPassword));
        Assert.Equal(26, results.Count(r => r is ChangePasswordResult.AccountLocked)); // the fifth says so too
        Assert.Equal(5, await h.RowsAsync("PasswordChangeFailed"));
        Assert.Equal(1, await h.RowsAsync("AccountLocked"));
        Assert.True((await h.UserAsync()).IsWrongAttempt);
    }

    [ClaimPostgresFact]
    public async Task Ereg_ThirtyParallelRejections_CallEregExactlyFiveTimes()
    {
        await using var h = NewHarness(u =>
        {
            u.MemberType = MemberType.CompanyMasterMember;
            u.RequiredEregVerification = true;
        });
        var ereg = new ScriptedEreg(() => false);

        await InParallel(Parallel, i => h.LoginAsync("wrong" + i, ereg: ereg));

        Assert.Equal(5, ereg.Calls);
        Assert.True((await h.UserAsync()).IsWrongAttempt);
    }

    [ClaimPostgresFact]
    public async Task Login_CorrectPasswordBeyondTheFive_IsRefusedAndNeverChecked()
    {
        await using var h = NewHarness();
        using var held = new HeldChecks();

        var five = InParallel(5, i => h.LoginAsync("wrong" + i, held.Hasher));
        await held.FiveRunningAsync();

        // All five are reserved but none has failed yet: refused, not locked, and nothing written.
        Assert.IsType<LoginResult.AccountLocked>(await h.LoginAsync(Right, held.Hasher));
        Assert.False((await h.UserAsync()).IsWrongAttempt);
        Assert.Equal(0, await h.Db.MemberActivityLogs.CountAsync());

        held.Release();
        await five;
        Assert.DoesNotContain(Right, held.Hasher.Checked);
        Assert.True((await h.UserAsync()).IsWrongAttempt);
    }

    [ClaimPostgresFact]
    public async Task ChangePassword_CorrectPasswordBeyondTheFive_IsRefusedAndNeverChecked()
    {
        await using var h = NewHarness();
        using var held = new HeldChecks();

        var five = InParallel(5, i => h.ChangePasswordAsync("wrong" + i, held.Hasher));
        await held.FiveRunningAsync();

        Assert.IsType<ChangePasswordResult.AccountLocked>(await h.ChangePasswordAsync(Right, held.Hasher));
        Assert.False((await h.UserAsync()).IsWrongAttempt);

        held.Release();
        await five;
        Assert.DoesNotContain(Right, held.Hasher.Checked);
        Assert.True((await h.UserAsync()).IsWrongAttempt);
        Assert.Equal(0, await h.RowsAsync("PasswordChanged"));
    }

    [ClaimPostgresFact]
    public async Task Login_CorrectPasswordAmongTheFive_SignsIn_AndClearsTheLockTheFifthSet()
    {
        await using var h = NewHarness();
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var slow = new RecordingHasher(_ =>
        {
            started.Set();
            Assert.True(release.Wait(TimeSpan.FromSeconds(30)));
        });

        var right = Task.Run(() => h.LoginAsync(Right, slow));
        Assert.True(await Task.Run(() => started.Wait(TimeSpan.FromSeconds(30))));
        for (var i = 0; i < 4; i++)
            Assert.IsType<LoginResult.InvalidCredentials>(await h.LoginAsync("wrong"));
        Assert.True((await h.UserAsync()).IsWrongAttempt); // attempt 5 failed first

        release.Set();
        Assert.IsType<LoginResult.Success>(await right);
        await AssertClearedAsync(h);
    }

    [ClaimPostgresFact]
    public async Task ExpiredLock_ParallelRequests_ClearItOnce_AndStillGetFiveAttempts()
    {
        await using var h = NewHarness();
        for (var i = 0; i < 5; i++) await h.LoginAsync("wrong");
        Assert.True((await h.UserAsync()).IsWrongAttempt);

        h.Clock.Advance(LoginLockoutPolicy.Window); // exactly 20 minutes: still locked
        Assert.Null(await h.Store.TryReserveAsync(MemberId));

        h.Clock.Advance(TimeSpan.FromSeconds(1));
        var attempts = await InParallel(Parallel, _ => h.Store.TryReserveAsync(MemberId));

        Assert.Equal([1, 2, 3, 4, 5], attempts.OfType<PasswordAttempt>().Select(a => a.Number).Order());
        Assert.Single(attempts.OfType<PasswordAttempt>().Select(a => a.WindowStart).Distinct());
        Assert.False((await h.UserAsync()).IsWrongAttempt);
    }

    // ── One conditional UPDATE each ───────────────────────────────────────────

    [ClaimPostgresFact]
    public async Task Reserve_RestartsTheCount_OnlyWhenTheWindowHasExpired()
    {
        await using var h = NewHarness();
        for (var i = 1; i <= 4; i++)
            Assert.Equal(i, (await h.Store.TryReserveAsync(MemberId))!.Number);

        h.Clock.Advance(LoginLockoutPolicy.Window - TimeSpan.FromSeconds(1));
        Assert.Equal(5, (await h.Store.TryReserveAsync(MemberId))!.Number);
        Assert.Null(await h.Store.TryReserveAsync(MemberId));

        h.Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(1, (await h.Store.TryReserveAsync(MemberId))!.Number);
    }

    [ClaimPostgresFact]
    public async Task Reserve_ClearsALegacyLockWithoutADate()
    {
        await using var h = NewHarness();
        await h.Db.MemberUsers.ExecuteUpdateAsync(s => s
            .SetProperty(u => u.IsWrongAttempt, true)
            .SetProperty(u => u.LastLoginAttemptDateTime, (DateTimeOffset?)null));

        Assert.Equal(1, (await h.Store.TryReserveAsync(MemberId))!.Number);
        Assert.False((await h.UserAsync()).IsWrongAttempt);
    }

    [ClaimPostgresFact]
    public async Task Release_GivesOneAttemptBack_AndNeverGoesBelowZero()
    {
        await using var h = NewHarness();
        await h.Store.TryReserveAsync(MemberId);
        var second = (await h.Store.TryReserveAsync(MemberId))!;

        Assert.True(await h.Store.TryReleaseAsync(MemberId, second));
        Assert.Equal(1, (await h.UserAsync()).PasswordAttemptsUsed);

        Assert.True(await h.Store.TryReleaseAsync(MemberId, second));
        Assert.False(await h.Store.TryReleaseAsync(MemberId, second)); // already 0
        Assert.Equal(0, (await h.UserAsync()).PasswordAttemptsUsed);
    }

    [ClaimPostgresFact]
    public async Task LateRelease_AfterAReset_ChangesNothing()
    {
        await using var h = NewHarness();
        var late = (await h.Store.TryReserveAsync(MemberId))!;
        Assert.IsType<LoginResult.Success>(await h.LoginAsync(Right)); // the reset

        Assert.False(await h.Store.TryReleaseAsync(MemberId, late));
        await AssertClearedAsync(h);

        // Nor may it free an attempt in the window that opens after the reset.
        h.Clock.Advance(TimeSpan.FromSeconds(1));
        await h.LoginAsync("wrong");
        await h.LoginAsync("wrong");
        Assert.False(await h.Store.TryReleaseAsync(MemberId, late));
        Assert.Equal(2, (await h.UserAsync()).PasswordAttemptsUsed);
    }

    [ClaimPostgresFact]
    public async Task LateRelease_AfterTheWindowExpired_DoesNotTouchTheNewWindow()
    {
        await using var h = NewHarness();
        var late = (await h.Store.TryReserveAsync(MemberId))!;
        h.Clock.Advance(LoginLockoutPolicy.Window);
        for (var i = 0; i < 3; i++) await h.Store.TryReserveAsync(MemberId);

        Assert.False(await h.Store.TryReleaseAsync(MemberId, late));

        Assert.Equal(3, (await h.UserAsync()).PasswordAttemptsUsed);
    }

    [ClaimPostgresFact]
    public async Task Release_OnALockedAccount_ChangesNothing()
    {
        await using var h = NewHarness();
        var first = (await h.Store.TryReserveAsync(MemberId))!;
        for (var i = 0; i < 4; i++) await h.LoginAsync("wrong");

        Assert.False(await h.Store.TryReleaseAsync(MemberId, first));

        var user = await h.UserAsync();
        Assert.True(user.IsWrongAttempt);
        Assert.Equal(5, user.PasswordAttemptsUsed);
    }

    [ClaimPostgresFact]
    public async Task LateFailure_AfterAReset_DoesNotLock()
    {
        await using var h = NewHarness();
        PasswordAttempt? fifth = null;
        for (var i = 0; i < 5; i++) fifth = await h.Store.TryReserveAsync(MemberId);
        await h.Store.TryCompleteLoginAsync(MemberId, fifth!); // one of the five was right
        h.Clock.Advance(TimeSpan.FromSeconds(1));
        for (var i = 0; i < 5; i++) await h.Store.TryReserveAsync(MemberId);

        Assert.False(await h.Store.TryLockAsync(MemberId, fifth!));

        Assert.False((await h.UserAsync()).IsWrongAttempt);
    }

    [ClaimPostgresFact]
    public async Task CompleteLogin_IsRefused_WhenALaterWindowLockedTheAccount()
    {
        await using var h = NewHarness();
        var late = (await h.Store.TryReserveAsync(MemberId))!;
        h.Clock.Advance(LoginLockoutPolicy.Window);
        for (var i = 0; i < 5; i++) await h.LoginAsync("wrong");

        Assert.False(await h.Store.TryCompleteLoginAsync(MemberId, late));

        Assert.True((await h.UserAsync()).IsWrongAttempt);
    }

    // ── Resets are saved with the change ──────────────────────────────────────

    [ClaimPostgresFact]
    public async Task ChangePassword_SavesTheNewPasswordAndTheClearedCounterTogether()
    {
        await using var h = NewHarness();
        for (var i = 0; i < 3; i++) await h.LoginAsync("wrong");

        Assert.IsType<ChangePasswordResult.Success>(await h.ChangePasswordAsync(Right));

        await AssertClearedAsync(h);
        Assert.IsType<LoginResult.Success>(await h.LoginAsync(NewPassword));
    }

    [ClaimPostgresFact]
    public async Task ResetCode_ClearsALockSetAfterTheMemberWasLoaded()
    {
        await using var h = NewHarness();
        var otp = new OtpChallengeStore(TestCache.Create(), h.Clock);
        var code = otp.Issue(AuthCacheKeys.ResetOtp(Email));

        // This context loads the member before the lock, so its copy says "not locked, 0 used".
        await using var stale = ClaimPgDatabase.OpenAdditional(ClaimPgDatabase.ConnectionString());
        await stale.MemberUsers.SingleAsync(u => u.MemberId == MemberId);
        for (var i = 0; i < 5; i++) await h.LoginAsync("wrong");
        Assert.True((await h.UserAsync()).IsWrongAttempt);

        var reset = new PasswordResetService(stale, new Pbkdf2PasswordHasher(), new FakeMailService(result: true),
            otp, NullLogger<PasswordResetService>.Instance, h.Logger, h.Clock);
        Assert.IsType<VerifyOtpResult.Valid>(await reset.VerifyOtpAsync(Email, code.ToString()));

        await AssertClearedAsync(h);
    }

    // ── Nothing is held while a password is checked ───────────────────────────

    [ClaimPostgresFact]
    public async Task NoConnectionIsHeldWhileThePasswordIsChecked()
    {
        // One connection in the pool: the query inside the check times out if the request holds it.
        const string onlyOne = ";Maximum Pool Size=1;Timeout=5";
        await using var h = NewHarness(connectionOptions: onlyOne);
        var hasher = new RecordingHasher(_ =>
        {
            using var connection = new NpgsqlConnection(ClaimPgDatabase.OpenAdditional(
                ClaimPgDatabase.ConnectionString() + onlyOne).Database.GetConnectionString());
            connection.Open();
            using var command = new NpgsqlCommand("SELECT 1", connection);
            Assert.Equal(1, command.ExecuteScalar());
        });

        Assert.IsType<LoginResult.InvalidCredentials>(await h.LoginAsync("wrong", hasher));
        Assert.IsType<ChangePasswordResult.Success>(await h.ChangePasswordAsync(Right, hasher));
        Assert.Equal(2, hasher.Checked.Count);
    }

    private static async Task AssertClearedAsync(Harness h)
    {
        var user = await h.UserAsync();
        Assert.False(user.IsWrongAttempt);
        Assert.Equal(0, user.PasswordAttemptsUsed);
        Assert.Null(user.PasswordAttemptWindowStart);
    }
}
