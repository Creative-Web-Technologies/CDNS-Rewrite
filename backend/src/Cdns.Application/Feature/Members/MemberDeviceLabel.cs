namespace Cdns.Application.Feature.Members;

/// <summary>Turns a user agent into a short "Browser on OS" label. The raw string is never returned.</summary>
public static class MemberDeviceLabel
{
    public static string From(string? userAgent)
    {
        if (string.IsNullOrWhiteSpace(userAgent))
            return "Unknown device";

        // Order matters: Edge and Opera user agents also contain "Chrome/", and Chrome also contains "Safari/".
        var browser =
            userAgent.Contains("Edg/") ? "Edge"
            : userAgent.Contains("OPR/") ? "Opera"
            : userAgent.Contains("Firefox/") ? "Firefox"
            : userAgent.Contains("Chrome/") ? "Chrome"
            : userAgent.Contains("Safari/") ? "Safari"
            : "Browser";

        // Android user agents also contain "Linux", so Android is checked first.
        var os =
            userAgent.Contains("Windows") ? "Windows"
            : userAgent.Contains("Android") ? "Android"
            : userAgent.Contains("iPhone") || userAgent.Contains("iPad") ? "iOS"
            : userAgent.Contains("Mac OS X") || userAgent.Contains("Macintosh") ? "macOS"
            : userAgent.Contains("Linux") ? "Linux"
            : "Unknown OS";

        return $"{browser} on {os}";
    }
}
