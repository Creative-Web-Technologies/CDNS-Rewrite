using Cdns.Application.Interfaces;

namespace Cdns.Application.Auth;

/// <summary>
/// The failed-attempt lockout shared by login and change-password. Failures are counted from
/// member_activity_logs rows, so the count survives a restart and is shared by every instance.
/// </summary>
public static class LoginLockoutPolicy
{
    public const int MaxFailedAttempts = 5;

    /// <summary>Sliding window for counting failures, and how long a lock lasts.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(20);

    /// <summary>Events that count as one failed attempt.</summary>
    public static readonly IReadOnlyList<string> FailureActivities =
    [
        nameof(MemberActivityEvent.LoginFailed),
        nameof(MemberActivityEvent.PasswordChangeFailed),
    ];

    /// <summary>
    /// Events that restart the count: only failures newer than the latest of these count.
    /// AccountLocked is deliberately not one: a request racing the lock must still count the
    /// failures before it and answer "locked". The failures that tripped a lock fall out of the
    /// window by the time it auto-expires, and a reset-code unlock writes AccountUnlocked.
    /// </summary>
    public static readonly IReadOnlyList<string> ResetMarkerActivities =
    [
        nameof(MemberActivityEvent.LoginSucceeded),
        nameof(MemberActivityEvent.PasswordReset),
        nameof(MemberActivityEvent.PasswordChanged),
        nameof(MemberActivityEvent.AccountUnlocked),
    ];

    /// <summary>Every activity the count query needs to read.</summary>
    public static readonly IReadOnlyList<string> CountedActivities =
        [.. FailureActivities, .. ResetMarkerActivities];

    /// <summary>
    /// Counts the failures newer than the latest reset marker. <paramref name="rows"/> are one
    /// member's rows inside the window; order is by time, then by row id for equal times.
    /// </summary>
    public static int CountFailures(IEnumerable<LockoutActivityRow> rows)
    {
        var list = rows.ToList();
        var latestMarker = list
            .Where(r => ResetMarkerActivities.Contains(r.Activity))
            .OrderByDescending(r => r.At).ThenByDescending(r => r.Id)
            .FirstOrDefault();

        return list.Count(r => FailureActivities.Contains(r.Activity)
            && (latestMarker is null
                || r.At > latestMarker.At
                || (r.At == latestMarker.At && r.Id > latestMarker.Id)));
    }
}

/// <summary>One member_activity_logs row as the lockout count reads it.</summary>
public sealed record LockoutActivityRow(long Id, string Activity, DateTimeOffset At);

/// <summary>
/// Records failed attempts and sets the lock. Both calls write to the database and throw on
/// failure: a lost failure row would silently weaken the lockout, so it must not be swallowed.
/// </summary>
public interface ILoginLockoutStore
{
    /// <summary>
    /// Inserts one failure row and commits it, then returns how many failures the member has
    /// inside the window that are newer than the latest reset marker (this one included).
    /// Insert-then-count means parallel failures are never lost: the last one to commit sees all.
    /// </summary>
    Task<int> RecordFailureAndCountAsync(
        long memberId, MemberActivityEvent failure, string operation, string reason, CancellationToken ct = default);

    /// <summary>
    /// Sets IsWrongAttempt and LastLoginAttemptDateTime only if the member is not already locked.
    /// True only for the one caller that actually flipped the lock.
    /// </summary>
    Task<bool> TryLockAsync(long memberId, CancellationToken ct = default);
}
