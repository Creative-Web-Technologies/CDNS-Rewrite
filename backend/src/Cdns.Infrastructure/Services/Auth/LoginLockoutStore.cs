using Cdns.Application.Auth;
using Cdns.Application.Interfaces;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Services.Activity;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Cdns.Infrastructure.Services.Auth;

/// <summary>
/// The failed-attempt count, read from member_activity_logs. Each call uses its own DbContext
/// scope so the failure row is committed before counting and never rides on the caller's
/// pending changes. Errors are not swallowed.
/// </summary>
public sealed class LoginLockoutStore(
    IServiceScopeFactory scopeFactory,
    IHttpContextAccessor http,
    TimeProvider clock) : ILoginLockoutStore
{
    public async Task<int> RecordFailureAndCountAsync(
        long memberId, MemberActivityEvent failure, string operation, string reason, CancellationToken ct = default)
    {
        var now = clock.GetUtcNow();

        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();

        db.MemberActivityLogs.Add(MemberActivityLogger.CreateRow(http, memberId, failure, operation, reason, now));
        await db.SaveChangesAsync(ct);

        var since = now - LoginLockoutPolicy.Window;
        var activities = LoginLockoutPolicy.CountedActivities.ToList();

        // Served by ix_member_activity_logs_member_id today; an index on (member_id, log_date_time)
        // would bound it to the window.
        var rows = await db.MemberActivityLogs.AsNoTracking()
            .Where(a => a.MemberId == memberId
                        && a.LogDateTime != null && a.LogDateTime > since
                        && a.Activity != null && activities.Contains(a.Activity))
            .Select(a => new LockoutActivityRow(a.MemberActivityLogId, a.Activity!, a.LogDateTime!.Value))
            .ToListAsync(ct);

        return LoginLockoutPolicy.CountFailures(rows);
    }

    public async Task<bool> TryLockAsync(long memberId, CancellationToken ct = default)
    {
        var now = clock.GetUtcNow();

        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();

        // One conditional UPDATE: only the request that sees the flag still false flips it.
        // EF Core's InMemory provider does not support ExecuteUpdate; see the PostgreSQL test.
        var updated = await db.MemberUsers
            .Where(u => u.MemberId == memberId && !u.IsWrongAttempt)
            .ExecuteUpdateAsync(s => s
                .SetProperty(u => u.IsWrongAttempt, true)
                .SetProperty(u => u.LastLoginAttemptDateTime, (DateTimeOffset?)now), ct);

        return updated == 1;
    }
}
