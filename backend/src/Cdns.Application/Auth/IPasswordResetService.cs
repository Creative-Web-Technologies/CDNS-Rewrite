namespace Cdns.Application.Auth;

public abstract record SendOtpResult
{
    public sealed record Sent : SendOtpResult;
    public sealed record UserNotFound : SendOtpResult;
    // Cooldown or hourly cap hit; the endpoint still answers 200 so nothing is revealed.
    public sealed record RateLimited(int RetryAfterSeconds) : SendOtpResult;
}

public abstract record VerifyOtpResult
{
    public sealed record Valid : VerifyOtpResult;
    public sealed record Invalid : VerifyOtpResult;
}

public abstract record ResetPasswordResult
{
    public sealed record Success : ResetPasswordResult;
    public sealed record InvalidOtp : ResetPasswordResult;
    public sealed record UserNotFound : ResetPasswordResult;
    public sealed record WeakPassword : ResetPasswordResult;
}

public interface IPasswordResetService
{
    Task<SendOtpResult> SendOtpAsync(string userName, CancellationToken ct = default);
    Task<VerifyOtpResult> VerifyOtpAsync(string userName, string otp, CancellationToken ct = default);
    Task<ResetPasswordResult> ResetPasswordAsync(string userName, string otp, string newPassword, CancellationToken ct = default);
}
