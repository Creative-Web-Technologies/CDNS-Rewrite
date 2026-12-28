namespace Cdns.Infrastructure.Services.Auth;

public static class AuthCacheKeys
{
    /// <summary>Trimmed, lower-cased email/user name, so "A@x.com " and "a@x.com" share limits.</summary>
    public static string NormalizeEmail(string? email) => (email ?? string.Empty).Trim().ToLowerInvariant();

    internal static string WrongAttempts(string userName) =>
        $"wrong-attempts:{NormalizeEmail(userName)}";

    /// <summary>Password-reset code; verify-otp and reset-password share it, and so share the attempt count.</summary>
    public static string ResetOtp(string userName) => $"reset:{NormalizeEmail(userName)}";

    public static string ResetSends(string userName) => $"reset:{NormalizeEmail(userName)}";

    public static string EmployeeActivation(long employeeId) =>
        $"employee-activation:{employeeId.ToString(System.Globalization.CultureInfo.InvariantCulture)}";

    public static string EmployeePasswordReset(long employeeId) =>
        $"employee-password-reset:{employeeId.ToString(System.Globalization.CultureInfo.InvariantCulture)}";

    public static string SignupOtp(string tempSignupToken) => $"signup:{tempSignupToken}";

    public static string SignupSends(string email) => $"signup:{NormalizeEmail(email)}";
}
