namespace Cdns.Infrastructure.Services.Auth;

public static class AuthCacheKeys
{
    /// <summary>Trimmed, lower-cased email/user name, so "A@x.com " and "a@x.com" share limits.</summary>
    public static string NormalizeEmail(string? email) => (email ?? string.Empty).Trim().ToLowerInvariant();

    /// <summary>Password-reset code; verify-otp and reset-password share it, and so share the attempt count.</summary>
    public static string ResetOtp(string userName) => $"reset:{NormalizeEmail(userName)}";

    public static string ResetSends(string userName) => $"reset:{NormalizeEmail(userName)}";

    public static string EmployeeActivation(long employeeId) =>
        $"employee-activation:{employeeId.ToString(System.Globalization.CultureInfo.InvariantCulture)}";

    public static string EmployeePasswordReset(long employeeId) =>
        $"employee-password-reset:{employeeId.ToString(System.Globalization.CultureInfo.InvariantCulture)}";

    public static string SignupOtp(string signupTokenHash) => $"signup:{signupTokenHash}";

    public static string SignupSends(string email) => $"signup:{NormalizeEmail(email)}";

    /// <summary>Sign-in code and its send limit, per member: every sign-in of that member shares them.</summary>
    public static string LoginOtp(long memberId) => $"login:{memberId}";

    /// <summary>The code that turns the sign-in code on in Settings, and its send limit.</summary>
    public static string LoginOtpSetup(long memberId) => $"login-otp-setup:{memberId}";
}
