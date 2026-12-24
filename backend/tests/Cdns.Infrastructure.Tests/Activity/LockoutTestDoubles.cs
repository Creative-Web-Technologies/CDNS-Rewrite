using Cdns.Application.Auth;
using Cdns.Application.Interfaces;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Security;
using Cdns.Infrastructure.Services.Auth;
using Cdns.Infrastructure.Tests.AuthLimits;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace Cdns.Infrastructure.Tests.Activity;

/// <summary>
/// The real <see cref="LoginLockoutStore"/> for inserting and counting failure rows, with
/// <see cref="TryLockAsync"/> replaced: EF Core's InMemory provider has no ExecuteUpdate. The
/// replacement does the same conditional flip under a lock, so only one caller wins.
/// </summary>
internal sealed class InMemoryLockoutStore(IServiceScopeFactory scopes, TimeProvider clock) : ILoginLockoutStore
{
    private readonly LoginLockoutStore _real = new(scopes, new HttpContextAccessor(), clock);
    private readonly SemaphoreSlim _gate = new(1, 1);

    public Task<int> RecordFailureAndCountAsync(
        long memberId, MemberActivityEvent failure, string operation, string reason, CancellationToken ct = default) =>
        _real.RecordFailureAndCountAsync(memberId, failure, operation, reason, ct);

    public async Task<bool> TryLockAsync(long memberId, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
            var user = await db.MemberUsers.SingleOrDefaultAsync(u => u.MemberId == memberId, ct);
            if (user is null || user.IsWrongAttempt)
                return false;

            user.IsWrongAttempt = true;
            user.LastLoginAttemptDateTime = clock.GetUtcNow();
            await db.SaveChangesAsync(ct);
            return true;
        }
        finally
        {
            _gate.Release();
        }
    }
}

/// <summary>Simulates losing the race: another request flips the lock between our count and our TryLock.</summary>
internal sealed class LosesRaceLockoutStore(ILoginLockoutStore inner) : ILoginLockoutStore
{
    public async Task<int> RecordFailureAndCountAsync(
        long memberId, MemberActivityEvent failure, string operation, string reason, CancellationToken ct = default)
    {
        var count = await inner.RecordFailureAndCountAsync(memberId, failure, operation, reason, ct);
        if (count >= LoginLockoutPolicy.MaxFailedAttempts)
            await inner.TryLockAsync(memberId, ct); // the other request wins
        return count;
    }

    public Task<bool> TryLockAsync(long memberId, CancellationToken ct = default) => inner.TryLockAsync(memberId, ct);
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
        TimeProvider? clock = null, bool eregOk = false)
    {
        var time = clock ?? TimeProvider.System;
        return new LoginService(db, new Pbkdf2PasswordHasher(), new StubEreg(eregOk), new StubIssuer(),
            new AuthTicketStore(TestCache.Create(), time), logger, store, time);
    }
}
