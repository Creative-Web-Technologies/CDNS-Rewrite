using System.Security.Cryptography;
using System.Text;

namespace Cdns.Api.Authentication;

public static class AdminCookieClaims
{
    public static string PasswordFingerprint(string password)
    {
        return Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(password))).ToLowerInvariant();
    }

    public static bool PasswordFingerprintMatches(string password, string claim)
    {
        var current = Encoding.UTF8.GetBytes(PasswordFingerprint(password));
        var supplied = Encoding.UTF8.GetBytes(claim);
        return supplied.Length == current.Length
            && CryptographicOperations.FixedTimeEquals(supplied, current);
    }

    public static bool IsWithinAbsoluteLifetime(long loginAtUnix, DateTimeOffset now)
    {
        return DateTimeOffset.FromUnixTimeSeconds(loginAtUnix).AddHours(8) > now;
    }
}
