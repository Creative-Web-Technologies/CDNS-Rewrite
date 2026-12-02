namespace Cdns.Infrastructure.Services.Profile;

/// <summary>
/// Detects an image's real type from its leading bytes (magic numbers), so the
/// upload can be validated by content rather than a client-supplied extension.
/// Only the three accepted formats are recognised.
/// </summary>
internal static class ImageSniffer
{
    /// <summary>Returns "jpg", "png" or "webp", or <c>null</c> for anything else.</summary>
    public static string? Detect(byte[] b)
    {
        // JPEG: FF D8 FF
        if (b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF)
            return "jpg";

        // PNG: 89 50 4E 47 0D 0A 1A 0A
        if (b.Length >= 8 &&
            b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47 &&
            b[4] == 0x0D && b[5] == 0x0A && b[6] == 0x1A && b[7] == 0x0A)
            return "png";

        // WEBP: "RIFF" .... "WEBP"
        if (b.Length >= 12 &&
            b[0] == 0x52 && b[1] == 0x49 && b[2] == 0x46 && b[3] == 0x46 &&
            b[8] == 0x57 && b[9] == 0x45 && b[10] == 0x42 && b[11] == 0x50)
            return "webp";

        return null;
    }

    public static string ContentType(string extension) => extension switch
    {
        "jpg" => "image/jpeg",
        "png" => "image/png",
        "webp" => "image/webp",
        _ => "application/octet-stream",
    };
}
