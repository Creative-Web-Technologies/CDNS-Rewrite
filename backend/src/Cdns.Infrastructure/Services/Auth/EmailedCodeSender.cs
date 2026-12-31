using Cdns.Application.Email;
using Cdns.Infrastructure.Security;

namespace Cdns.Infrastructure.Services.Auth;

public enum CodeSendStatus
{
    /// <summary>A new code was emailed.</summary>
    Sent,

    /// <summary>Nothing was sent, because of the send limit. The code sent earlier still works.</summary>
    StillLive,

    /// <summary>The send limit refused another code.</summary>
    TooSoon,

    /// <summary>The email was not delivered. The code is cancelled and the send is not counted.</summary>
    NotDelivered
}

/// <param name="WaitSeconds">Seconds until another code may be sent; 0 when the user may retry at once.</param>
public readonly record struct CodeSendResult(CodeSendStatus Status, int WaitSeconds);

/// <summary>
/// Emails a one-time code under the limits of <see cref="OtpChallengeStore"/>. Used by the sign-in
/// code and by the code that turns it on, each with its own key.
/// </summary>
public sealed class EmailedCodeSender(OtpChallengeStore otp, IMailService mail)
{
    /// <param name="key">From <see cref="AuthCacheKeys"/>: identifies both the code and its send limit.</param>
    /// <param name="buildEmail">Builds the message from the code and its lifetime in minutes.</param>
    /// <param name="acceptLiveCode">
    /// When the send limit refuses, answer <see cref="CodeSendStatus.StillLive"/> if the earlier code
    /// still works. That code, its expiry and its used tries are left as they are.
    /// </param>
    public async Task<CodeSendResult> SendAsync(
        string key, Func<int, int, EmailMessage> buildEmail, bool acceptLiveCode, CancellationToken ct = default)
    {
        var permit = otp.TryRecordSend(key);
        if (!permit.Allowed)
        {
            var status = acceptLiveCode && otp.HasLiveCode(key) ? CodeSendStatus.StillLive : CodeSendStatus.TooSoon;
            return new CodeSendResult(status, permit.RetryAfterSeconds);
        }

        var code = otp.Issue(key);
        var sendResult = await mail.SendEmailAsync(
            buildEmail(code, (int)OtpChallengeStore.CodeLifetime.TotalMinutes), ct);
        if (sendResult.Status is MailSendStatus.Sent or MailSendStatus.SkippedDisabled)
            return new CodeSendResult(CodeSendStatus.Sent, (int)OtpChallengeStore.ResendCooldown.TotalSeconds);

        otp.Revoke(key);
        otp.ReleaseSend(key, permit);
        return new CodeSendResult(CodeSendStatus.NotDelivered, 0);
    }
}
