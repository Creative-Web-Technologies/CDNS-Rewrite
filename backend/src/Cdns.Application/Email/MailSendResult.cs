namespace Cdns.Application.Email;

public enum MailSendStatus
{
    Sent,
    SkippedDisabled,
    Failed
}

public sealed record MailSendResult(MailSendStatus Status, string? FailureReason = null)
{
    public static MailSendResult Delivered() => new(MailSendStatus.Sent);

    public static MailSendResult Skipped() => new(MailSendStatus.SkippedDisabled);

    public static MailSendResult Failure(string reason) => new(MailSendStatus.Failed, reason);
}
