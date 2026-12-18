using System.Globalization;

namespace Cdns.Infrastructure.ExternalServices;

/// <summary>Pure parsing helpers for text-like Oracle columns.</summary>
public static class OracleValueParsing
{
    /// <summary>
    /// Parses a free-text column as an int; anything that is not a valid integer ('.', 'TW',
    /// '0.', 'O', '', '3.5', overflow) returns null instead of throwing. Whitespace around the
    /// number and a leading sign are accepted. Used only where legacy swallowed the error.
    /// </summary>
    public static int? ParseLenientInt(string? text) =>
        int.TryParse(
            text,
            NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite | NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture,
            out var value)
            ? value
            : null;
}
