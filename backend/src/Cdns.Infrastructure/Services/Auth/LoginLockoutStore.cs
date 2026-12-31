using System.ComponentModel.DataAnnotations.Schema;
using Cdns.Application.Auth;
using Cdns.Domain.Entities.MemberLoginTables;
using Cdns.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Cdns.Infrastructure.Services.Auth;

/// <summary>
/// The attempt counter and lock on member_users. Each call is a single UPDATE in its own DbContext
/// scope, so it commits at once and holds no lock or connection while a password is checked.
/// PostgreSQL re-evaluates the WHERE and SET of a waiting UPDATE against the latest row, so
/// parallel requests can never reserve more than the limit. The InMemory provider supports none of
/// this; see LoginLockoutPostgresTests. Query filters are ignored because callers have already
/// loaded the member through them.
/// </summary>
public sealed class LoginLockoutStore(
    IServiceScopeFactory scopeFactory,
    TimeProvider clock) : ILoginLockoutStore
{
    public async Task<PasswordAttempt?> TryReserveAsync(long memberId)
    {
        var now = clock.GetUtcNow();
        var cutoff = now - LoginLockoutPolicy.Window;
        const int max = LoginLockoutPolicy.MaxFailedAttempts;

        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();

        // The count restarts when no window is open, the window has expired, or the lock is set:
        // the WHERE only lets a locked row through once that lock has expired. Must not be
        // composed over: PostgreSQL does not allow UPDATE ... RETURNING inside a subquery.
        var rows = await db.Database.SqlQuery<ReservedRow>($"""
            UPDATE member_users SET
                password_attempts_used = CASE
                    WHEN is_wrong_attempt
                         OR password_attempt_window_start IS NULL
                         OR password_attempt_window_start <= {cutoff}
                    THEN 1 ELSE password_attempts_used + 1 END,
                password_attempt_window_start = CASE
                    WHEN is_wrong_attempt
                         OR password_attempt_window_start IS NULL
                         OR password_attempt_window_start <= {cutoff}
                    THEN {now} ELSE password_attempt_window_start END,
                is_wrong_attempt = FALSE
            WHERE member_id = {memberId}
              AND (NOT is_wrong_attempt
                   OR last_login_attempt_date_time IS NULL
                   OR last_login_attempt_date_time < {cutoff})
              AND (is_wrong_attempt
                   OR password_attempt_window_start IS NULL
                   OR password_attempt_window_start <= {cutoff}
                   OR password_attempts_used < {max})
            RETURNING password_attempts_used, password_attempt_window_start
            """).ToListAsync(CancellationToken.None);

        return rows is [var row] ? new PasswordAttempt(row.Used, row.WindowStart) : null;
    }

    public async Task<bool> TryLockAsync(long memberId, PasswordAttempt attempt)
    {
        if (attempt.Number < LoginLockoutPolicy.MaxFailedAttempts)
            return false;

        var now = clock.GetUtcNow();

        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();

        return await db.MemberUsers.IgnoreQueryFilters()
            .Where(u => u.MemberId == memberId
                        && !u.IsWrongAttempt
                        && u.PasswordAttemptWindowStart == attempt.WindowStart
                        && u.PasswordAttemptsUsed >= LoginLockoutPolicy.MaxFailedAttempts)
            .ExecuteUpdateAsync(s => s
                .SetProperty(u => u.IsWrongAttempt, true)
                .SetProperty(u => u.LastLoginAttemptDateTime, (DateTimeOffset?)now),
                CancellationToken.None) == 1;
    }

    public async Task<bool> TryReleaseAsync(long memberId, PasswordAttempt attempt)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();

        return await db.MemberUsers.IgnoreQueryFilters()
            .Where(u => u.MemberId == memberId
                        && !u.IsWrongAttempt
                        && u.PasswordAttemptWindowStart == attempt.WindowStart
                        && u.PasswordAttemptsUsed > 0)
            .ExecuteUpdateAsync(s => s
                .SetProperty(u => u.PasswordAttemptsUsed, u => u.PasswordAttemptsUsed - 1),
                CancellationToken.None) == 1;
    }

    public async Task<bool> TryCompleteLoginAsync(long memberId, PasswordAttempt attempt)
    {
        var now = clock.GetUtcNow();

        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();

        return await db.MemberUsers.IgnoreQueryFilters()
            .Where(u => u.MemberId == memberId
                        && (!u.IsWrongAttempt || u.PasswordAttemptWindowStart == attempt.WindowStart))
            .ExecuteUpdateAsync(s => s
                .SetProperty(u => u.IsWrongAttempt, false)
                .SetProperty(u => u.PasswordAttemptsUsed, 0)
                .SetProperty(u => u.PasswordAttemptWindowStart, (DateTimeOffset?)null)
                .SetProperty(u => u.LastLoginAttemptDateTime, (DateTimeOffset?)now),
                CancellationToken.None) == 1;
    }

    /// <summary>
    /// Clears the lock and the counter on a tracked member, to be saved together with a password
    /// change or a reset. The columns are marked as modified explicitly: the entity was loaded
    /// before the attempt was reserved, so EF may still see 0 and would leave them out of the UPDATE.
    /// </summary>
    internal static void MarkReset(CdnsDbContext db, MemberUser memberUser)
    {
        memberUser.IsWrongAttempt = false;
        memberUser.PasswordAttemptsUsed = 0;
        memberUser.PasswordAttemptWindowStart = null;

        var entry = db.Entry(memberUser);
        entry.Property(u => u.IsWrongAttempt).IsModified = true;
        entry.Property(u => u.PasswordAttemptsUsed).IsModified = true;
        entry.Property(u => u.PasswordAttemptWindowStart).IsModified = true;
    }

    private sealed class ReservedRow
    {
        [Column("password_attempts_used")]
        public int Used { get; set; }

        [Column("password_attempt_window_start")]
        public DateTimeOffset WindowStart { get; set; }
    }
}
