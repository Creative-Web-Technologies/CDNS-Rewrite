namespace Cdns.Application.Auth;

public abstract record LoginResult
{
    public sealed record Success(string SessionToken, string Portal) : LoginResult;

    // eReg validated — client must proceed through profile-fill + set-password before a session is issued.
    // ActivationToken is a short-lived random ticket (not the account's GlobalIdentity).
    public sealed record MasterActivationRequired(string ActivationToken) : LoginResult;

    // Wrong password OR eReg call failed — intentionally indistinguishable to callers (matches legacy)
    public sealed record InvalidCredentials : LoginResult;

    public sealed record AccountLocked : LoginResult;

    // Password right, emailed code still needed: there is no session yet. The ticket is a short-lived
    // random value for the code step. SentRecently: no new email was sent, the earlier code still works.
    public sealed record OtpRequired(
        string Ticket, string MaskedEmail, bool SentRecently, int ResendAfterSeconds) : LoginResult;

    // Password right, but the code email was not delivered. The code step is never skipped.
    public sealed record OtpNotSent : LoginResult;

    // Password right, but the send limit is reached and no earlier code is still live.
    public sealed record OtpWait(int RetryAfterSeconds) : LoginResult;
}

public interface ILoginService
{
    Task<LoginResult> LoginAsync(string userName, string password, CancellationToken ct = default);
}
