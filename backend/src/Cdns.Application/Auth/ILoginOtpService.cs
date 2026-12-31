namespace Cdns.Application.Auth;

public abstract record LoginOtpResult
{
    /// <summary>The code was right: the session exists and its cookie is set.</summary>
    public sealed record Success(string SessionToken, string Portal) : LoginOtpResult;

    public sealed record InvalidCode : LoginOtpResult;

    /// <summary>There is no live code (expired, used, or replaced). No attempt was used.</summary>
    public sealed record CodeExpired : LoginOtpResult;

    /// <summary>The ticket is unknown, used or expired, or the account is no longer active: sign in again.</summary>
    public sealed record InvalidTicket : LoginOtpResult;

    public sealed record AccountLocked : LoginOtpResult;
}

public abstract record ResendLoginOtpResult
{
    public sealed record Sent(int ResendAfterSeconds) : ResendLoginOtpResult;

    /// <summary>The 60-second wait or the hourly limit. A code sent earlier keeps working.</summary>
    public sealed record TooSoon(int RetryAfterSeconds) : ResendLoginOtpResult;

    public sealed record EmailNotSent : ResendLoginOtpResult;
    public sealed record InvalidTicket : ResendLoginOtpResult;
    public sealed record AccountLocked : ResendLoginOtpResult;
}

/// <summary>
/// The emailed code asked for after a correct password when the member has turned it on.
/// No session or cookie exists until <see cref="VerifyAsync"/> accepts the code.
/// </summary>
public interface ILoginOtpService
{
    /// <summary>
    /// Call only after the password was accepted. Emails a code, or reuses the live one when the send
    /// limit refuses another, and returns a new ticket for the code step.
    /// </summary>
    Task<LoginResult> StartAsync(long memberId, string? accountEmail, string userName, CancellationToken ct = default);

    /// <summary>
    /// Checks the code and signs in. A wrong code uses one attempt of the counter shared with
    /// passwords, so signing in again or asking for a new code gives no extra tries.
    /// </summary>
    Task<LoginOtpResult> VerifyAsync(string? ticket, string? code, CancellationToken ct = default);

    /// <summary>Emails a new code for the same sign-in. The ticket keeps its original expiry.</summary>
    Task<ResendLoginOtpResult> ResendAsync(string? ticket, CancellationToken ct = default);
}
