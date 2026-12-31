namespace Cdns.Application.Feature.Subscriptions;

/// <summary>
/// The TIN a member types to find a company: exactly 9 digits, 0-9 only. Strict on purpose:
/// anything else is rejected, never cleaned up into a different TIN.
/// </summary>
public static class CompanyTin
{
    public const int Length = 9;

    /// <summary>The value without spaces around it, or null when it is not exactly 9 digits.</summary>
    public static string? Parse(string? value)
    {
        var tin = value?.Trim();
        return tin?.Length == Length && tin.All(char.IsAsciiDigit) ? tin : null;
    }
}
