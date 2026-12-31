using System.Text.RegularExpressions;

namespace Cdns.Application.Sync;

/// <summary>The kinds of TIN found in real eReg data (profiled 2026-12-01).</summary>
public enum TinShape
{
    NineDigits,     // 123456789        normal TIN (77,516 rows)
    SuffixVariant,  // 123456789-1      TIN + branch/VAT suffix (~1,040 rows)
    OldNic,         // 123456789V       old ID card number (528 rows)
    NewNic12,       // 199012345678     new 12-digit ID card (1,237 rows)
    Other           // anything else    unknown meaning
}

public static partial class TinRules
{
    public const int MatchKeyLength = 9;

    /// <summary>
    /// Legacy rule (spec A10): trim, then take the first 9 characters.
    /// Returns null if the TIN is missing or shorter than 9 (spec B2: reject, don't crash).
    /// </summary>
    public static string? DeriveMatchKey(string? rawTin)
    {
        if (string.IsNullOrWhiteSpace(rawTin))
            return null;

        var tin = rawTin.Trim();
        return tin.Length < MatchKeyLength ? null : tin[..MatchKeyLength];
    }

    /// <summary>Works out which kind of TIN this is. Input must already be trimmed.</summary>
    public static TinShape Classify(string trimmedTin)
    {
        if (NineDigitsPattern().IsMatch(trimmedTin)) return TinShape.NineDigits;
        if (SuffixPattern().IsMatch(trimmedTin))     return TinShape.SuffixVariant;
        if (OldNicPattern().IsMatch(trimmedTin))     return TinShape.OldNic;
        if (NewNic12Pattern().IsMatch(trimmedTin))   return TinShape.NewNic12;
        return TinShape.Other;
    }

    /// <summary>
    /// Spec B17: cutting these to 9 may merge different taxpayers, so they are
    /// flagged in the run report (not rejected).
    /// </summary>
    public static bool IsRisky(TinShape shape) =>
        shape is TinShape.NewNic12 or TinShape.Other;

    // [0-9] instead of \d: in .NET, \d also matches non-English digits.
    [GeneratedRegex(@"^[0-9]{9}$")]        private static partial Regex NineDigitsPattern();
    [GeneratedRegex(@"^[0-9]{9}-.+$")]     private static partial Regex SuffixPattern();
    [GeneratedRegex(@"^[0-9]{9}[VvXx]$")]  private static partial Regex OldNicPattern();
    [GeneratedRegex(@"^[0-9]{12}$")]       private static partial Regex NewNic12Pattern();
}