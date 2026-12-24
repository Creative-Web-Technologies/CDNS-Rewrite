namespace Cdns.Application.Interfaces;

/// <summary>Member account events recorded in member_activity_logs.</summary>
public enum MemberActivityEvent
{
    LoginSucceeded,
    LoginFailed,
    AccountLocked,
    Logout,
    PasswordChanged,
    PasswordResetRequested,
    PasswordReset,
    NotificationEmailChanged,
    /// <summary>A wrong current password on change-password; counts toward the login lockout.</summary>
    PasswordChangeFailed,
    /// <summary>A valid password-reset code cleared the lock; restarts the failed-attempt count.</summary>
    AccountUnlocked,
}

/// <summary>
/// Records one activity row for a member. Implementations write in their own scope after the
/// action has been saved, and never throw: a logging failure must not change the action's result.
/// </summary>
public interface IMemberActivityLogger
{
    /// <param name="memberId">The member the event belongs to.</param>
    /// <param name="activityEvent">The event; stored as its name.</param>
    /// <param name="operation">The originating operation key, stored in StoredProcedureName.</param>
    /// <param name="reason">Optional short reason code (for example "WrongPassword"). Never a secret.</param>
    Task LogAsync(long memberId, MemberActivityEvent activityEvent, string operation, string? reason = null);
}
