namespace Cdns.Application.Auth;

/// <summary>
/// The attempt limit shared by login, eReg activation and change-password. The counter is on
/// member_users, so it survives a restart and is shared by every instance.
/// </summary>
public static class LoginLockoutPolicy
{
    /// <summary>Password checks allowed per window. The fifth one locks the account when it fails.</summary>
    public const int MaxFailedAttempts = 5;

    /// <summary>
    /// How long a window lasts, measured from its first attempt (it does not slide), and how long
    /// a lock lasts.
    /// </summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(20);

    /// <summary>
    /// Whether a lock is still in force. The flag stays set after the lock has expired, until the
    /// next login clears it. Must match the rule in <see cref="ILoginLockoutStore.TryReserveAsync"/>.
    /// </summary>
    /// <param name="lockFlag">is_wrong_attempt.</param>
    /// <param name="lockedAt">last_login_attempt_date_time, which holds the lock time while the flag is set.</param>
    public static bool IsLocked(bool lockFlag, DateTimeOffset? lockedAt, DateTimeOffset now) =>
        lockFlag && lockedAt >= now - Window;
}

/// <summary>
/// One reserved password check. <paramref name="WindowStart"/> is the value the database stored
/// and identifies the window, so a late call cannot touch a counter that has been reset since.
/// </summary>
/// <param name="Number">Position in the window, from 1 to <see cref="LoginLockoutPolicy.MaxFailedAttempts"/>.</param>
/// <param name="WindowStart">Start of the window the attempt was reserved in.</param>
public sealed record PasswordAttempt(int Number, DateTimeOffset WindowStart);

/// <summary>
/// The attempt counter and the lock on member_users. Every method is one conditional UPDATE.
/// None takes a cancellation token: a client that disconnects must not undo or skip a write.
/// All of them throw when the database write fails, and callers must not check a password then.
/// </summary>
public interface ILoginLockoutStore
{
    /// <summary>
    /// Reserves one password check. Call it before verifying a password or calling eReg. Starts a
    /// new window when the last one, or the lock, has expired. Null means refused: the account is
    /// locked, or every attempt in the window is used.
    /// </summary>
    Task<PasswordAttempt?> TryReserveAsync(long memberId);

    /// <summary>
    /// Call when the check failed. Locks the account if this was the last attempt of a window that
    /// is still current. True only for the call that set the lock.
    /// </summary>
    Task<bool> TryLockAsync(long memberId, PasswordAttempt attempt);

    /// <summary>
    /// Gives an attempt back. Applies only if the window is still the one it was reserved in, the
    /// count is above 0 and the account is not locked. False when it did not apply.
    /// </summary>
    Task<bool> TryReleaseAsync(long memberId, PasswordAttempt attempt);

    /// <summary>
    /// Call when the login password was right, before creating the session. Clears the counter, and
    /// also a lock set by a parallel attempt in the same window. False when the account was locked
    /// in a later window: do not sign in.
    /// </summary>
    Task<bool> TryCompleteLoginAsync(long memberId, PasswordAttempt attempt);
}
