using System.Collections.Concurrent;
using Cdns.Application.Auth;
using Cdns.Application.Email;
using Cdns.Application.Interfaces;
using Cdns.Domain.Entities.MemberLoginTables;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Security;
using Cdns.Infrastructure.Services.Activity;
using Cdns.Infrastructure.Services.Auth;
using Cdns.Infrastructure.Services.Profile;
using Cdns.Infrastructure.Tests.AuthLimits;
using Cdns.Infrastructure.Tests.Email;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Cdns.Infrastructure.Tests.Activity;

/// <summary>
/// Stands in for <see cref="LoginLockoutStore"/>: EF Core's InMemory provider runs neither raw SQL
/// nor ExecuteUpdate. It applies the same conditions to the row under a gate, so it can show how the
/// services use the store. It does not prove the SQL; LoginLockoutPostgresTests does that.
/// </summary>
internal sealed class InMemoryLockoutStore(IServiceScopeFactory scopes, TimeProvider clock) : ILoginLockoutStore
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<PasswordAttempt?> TryReserveAsync(long memberId)
    {
        PasswordAttempt? attempt = null;
        await UpdateAsync(memberId, u =>
        {
            var now = clock.GetUtcNow();
            var cutoff = now - LoginLockoutPolicy.Window;
            if (u.IsWrongAttempt && u.LastLoginAttemptDateTime >= cutoff)
                return false;

            if (u.IsWrongAttempt || u.PasswordAttemptWindowStart is null || u.PasswordAttemptWindowStart <= cutoff)
            {
                u.PasswordAttemptsUsed = 0;
                u.PasswordAttemptWindowStart = now;
            }
            else if (u.PasswordAttemptsUsed >= LoginLockoutPolicy.MaxFailedAttempts)
            {
                return false;
            }

            u.IsWrongAttempt = false;
            u.PasswordAttemptsUsed++;
            attempt = new PasswordAttempt(u.PasswordAttemptsUsed, u.PasswordAttemptWindowStart!.Value);
            return true;
        });
        return attempt;
    }

    public Task<bool> TryLockAsync(long memberId, PasswordAttempt attempt) =>
        UpdateAsync(memberId, u =>
        {
            if (attempt.Number < LoginLockoutPolicy.MaxFailedAttempts || u.IsWrongAttempt
                || u.PasswordAttemptWindowStart != attempt.WindowStart
                || u.PasswordAttemptsUsed < LoginLockoutPolicy.MaxFailedAttempts)
                return false;

            u.IsWrongAttempt = true;
            u.LastLoginAttemptDateTime = clock.GetUtcNow();
            return true;
        });

    public Task<bool> TryReleaseAsync(long memberId, PasswordAttempt attempt) =>
        UpdateAsync(memberId, u =>
        {
            if (u.IsWrongAttempt || u.PasswordAttemptWindowStart != attempt.WindowStart || u.PasswordAttemptsUsed <= 0)
                return false;

            u.PasswordAttemptsUsed--;
            return true;
        });

    public Task<bool> TryCompleteLoginAsync(long memberId, PasswordAttempt attempt) =>
        UpdateAsync(memberId, u =>
        {
            if (u.IsWrongAttempt && u.PasswordAttemptWindowStart != attempt.WindowStart)
                return false;

            u.IsWrongAttempt = false;
            u.PasswordAttemptsUsed = 0;
            u.PasswordAttemptWindowStart = null;
            u.LastLoginAttemptDateTime = clock.GetUtcNow();
            return true;
        });

    private async Task<bool> UpdateAsync(long memberId, Func<MemberUser, bool> change)
    {
        await _gate.WaitAsync();
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
            var user = await db.MemberUsers.SingleOrDefaultAsync(u => u.MemberId == memberId);
            if (user is null || !change(user))
                return false;

            await db.SaveChangesAsync();
            return true;
        }
        finally
        {
            _gate.Release();
        }
    }
}

/// <summary>
/// The real hasher, recording every password it is asked to check. <paramref name="onVerify"/>
/// runs inside the check, to hold it open or to act while it is running.
/// </summary>
internal sealed class RecordingHasher(Action<string>? onVerify = null) : IPasswordHasher
{
    private readonly Pbkdf2PasswordHasher _real = new();
    private readonly ConcurrentQueue<string> _checked = new();

    public IReadOnlyCollection<string> Checked => _checked;

    public (string Hash, string Salt) HashNewPassword(string plainPassword) => _real.HashNewPassword(plainPassword);

    public bool Verify(string plainPassword, string storedHash, string storedSalt)
    {
        _checked.Enqueue(plainPassword);
        onVerify?.Invoke(plainPassword);
        return _real.Verify(plainPassword, storedHash, storedSalt);
    }
}

/// <summary>An eReg whose answer, or failure, the test decides per call. Counts its calls.</summary>
internal sealed class ScriptedEreg(Func<bool> answer) : IEregService
{
    private int _calls;
    public int Calls => _calls;

    public Task<bool> ValidateMasterActivation(string username, string password)
    {
        Interlocked.Increment(ref _calls);
        return Task.FromResult(answer());
    }
}

internal static class LockoutTestKit
{
    public sealed class StubEreg(bool ok) : IEregService
    {
        public Task<bool> ValidateMasterActivation(string username, string password) => Task.FromResult(ok);
    }

    public sealed class StubIssuer : IAuthResultIssuer
    {
        public Task<string> IssueAsync(long memberId, string userName, CancellationToken ct = default) =>
            Task.FromResult(Guid.NewGuid().ToString());
    }

    /// <summary>A lockout store whose scopes all resolve the given context (single-threaded tests).</summary>
    public static InMemoryLockoutStore Store(CdnsDbContext db, TimeProvider? clock = null) =>
        new(ActivityTestDoubles.ScopeFactoryFor(db), clock ?? TimeProvider.System);

    /// <summary>A lockout store that opens a new context on the named InMemory database per scope.</summary>
    public static InMemoryLockoutStore StoreForName(string dbName, TimeProvider clock) =>
        new(ScopeFactoryForName(dbName), clock);

    /// <summary>Scopes that each open their own context on the same InMemory database.</summary>
    public static IServiceScopeFactory ScopeFactoryForName(string dbName) =>
        new ServiceCollection()
            .AddScoped(_ => OpenSameDb(dbName))
            .BuildServiceProvider()
            .GetRequiredService<IServiceScopeFactory>();

    /// <summary>Another context on an InMemory database that already exists (no seeding).</summary>
    public static CdnsDbContext OpenSameDb(string dbName) =>
        new(new DbContextOptionsBuilder<CdnsDbContext>()
            .UseInMemoryDatabase(dbName)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);

    public static LoginService Login(
        CdnsDbContext db, IMemberActivityLogger logger, ILoginLockoutStore store,
        TimeProvider? clock = null, bool eregOk = false,
        IPasswordHasher? hasher = null, IEregService? ereg = null, ILogger<RefusedLoginLog>? refusedLog = null,
        ILoginOtpService? loginOtp = null) =>
        new(db, hasher ?? new Pbkdf2PasswordHasher(), ereg ?? new StubEreg(eregOk), new StubIssuer(),
            new AuthTicketStore(TestCache.Create(), clock ?? TimeProvider.System), logger, store,
            new RefusedLoginLog(new HttpContextAccessor(), refusedLog ?? NullLogger<RefusedLoginLog>.Instance,
                clock ?? TimeProvider.System),
            loginOtp!); // only used when the member's sign-in code is on

    /// <summary>A profile service for the password and sign-in code settings: it never touches photo storage.</summary>
    public static ProfileService Profile(
        CdnsDbContext db, long memberId, IMemberActivityLogger logger, ILoginLockoutStore store,
        IPasswordHasher? hasher = null, OtpChallengeStore? otp = null, IMailService? mail = null)
    {
        otp ??= new OtpChallengeStore(TestCache.Create(), TimeProvider.System);
        return new(db, new FakeCurrentUser(memberId), hasher ?? new Pbkdf2PasswordHasher(), storage: null!,
            new HttpContextAccessor { HttpContext = new DefaultHttpContext() }, logger, store,
            otp, new EmailedCodeSender(otp, mail ?? new FakeMailService(result: true)));
    }
}
