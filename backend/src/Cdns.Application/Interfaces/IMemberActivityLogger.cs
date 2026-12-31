namespace Cdns.Application.Interfaces;

/// <summary>
/// Member account events recorded in member_activity_logs. History only: the login lockout is
/// decided by the counter on member_users, never by these rows.
/// </summary>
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
    /// <summary>A wrong current password on change-password.</summary>
    PasswordChangeFailed,
    /// <summary>A valid password-reset code ended a lock that was still in force.</summary>
    AccountUnlocked,
    /// <summary>A Master passed eReg and set a CDNS password: the account is now active.</summary>
    MasterActivated,
    /// <summary>A new member finished signup: the account now exists.</summary>
    SignupCompleted,
    /// <summary>The member turned the emailed sign-in code on, after confirming one.</summary>
    LoginOtpEnabled,
    LoginOtpDisabled,
    /// <summary>A wrong password or code while turning the sign-in code on or off.</summary>
    LoginOtpChangeFailed,
    AutoCompleteEnabled,
    AutoCompleteDisabled,
    /// <summary>
    /// CDNS completed one side of a CusDec for the member. ActivityJson holds the CusDec id and the
    /// side. Belongs to one company, so it is never listed as an account event.
    /// </summary>
    CusDecAutoCompleted,
    /// <summary>
    /// The member changed their own name, mobile or designation. The reason lists which fields
    /// changed, never the values.
    /// </summary>
    PersonalDetailsChanged,
    /// <summary>
    /// A Master released one side of a CusDec the member had acknowledged. ActivityJson holds the
    /// company, CusDec, side, Master and the original claim time. Belongs to one company, so it is
    /// never listed as an account event.
    /// </summary>
    CusDecReleased,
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
