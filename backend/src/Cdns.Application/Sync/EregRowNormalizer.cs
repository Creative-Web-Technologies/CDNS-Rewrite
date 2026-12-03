using Cdns.Application.DTOs.Sync;

namespace Cdns.Application.Sync;

public enum EregRowStatus
{
    Valid,                // goes to the database
    SkippedEmptyUsername, // legacy skipped these silently; we count them
    RejectedInvalidTin    // spec B2: legacy crashed the whole run on these
}

/// <summary>One eReg row after cleaning.</summary>
public sealed record NormalizedEregRow(
    long EregId,
    string Email,         // trimmed, case kept (Postgres citext handles case, spec A8)
    string CompanyName,   // trimmed, null -> "" (legacy did the same)
    string TinRaw,        // full TIN, trimmed (spec B17: legacy lost this)
    string? TinKey,       // first 9 characters (spec A10); null when rejected
    TinShape Shape,
    bool IsFlagged,       // risky TIN shape on a valid row (spec B17)
    EregRowStatus Status);

public static class EregRowNormalizer
{
    public static NormalizedEregRow Normalize(EregTradeUserRow row)
    {
        string email   = (row.Username ?? "").Trim().ToLowerInvariant();
        var company = (row.Company ?? "").Trim();
        var tinRaw  = (row.Tin ?? "").Trim();

        var tinKey = TinRules.DeriveMatchKey(tinRaw);
        var shape  = TinRules.Classify(tinRaw);

        // Order matters: an empty username is skipped even if its TIN is also bad,
        // because legacy checked the username first.
        var status =
            email.Length == 0 ? EregRowStatus.SkippedEmptyUsername :
            tinKey is null    ? EregRowStatus.RejectedInvalidTin :
                                EregRowStatus.Valid;

        var isFlagged = status == EregRowStatus.Valid && TinRules.IsRisky(shape);

        return new NormalizedEregRow(
            row.EregId, email, company, tinRaw, tinKey, shape, isFlagged, status);
    }
}