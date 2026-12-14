namespace Cdns.Domain.Entities.CusdecTables;

/// <summary>
/// Lookup row for the shared completion rule. A status history row whose text
/// matches <see cref="StatusValue"/> (trimmed, case-insensitive) allows the CusDec
/// to be completed. <see cref="CountsAsExit"/> says whether that match means the
/// declaration has exited. <see cref="OfficeCode"/> empty means all offices.
/// New rules are added as rows; no code change is needed.
/// </summary>
public class CusDecCompletionRule
{
    public int CompletionRuleId { get; set; }

    public string StatusValue { get; set; } = null!;

    public string OfficeCode { get; set; } = string.Empty;

    public bool CountsAsExit { get; set; }
}
