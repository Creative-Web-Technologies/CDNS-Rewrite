namespace Cdns.Application.DTOs.Sync;

/// <summary>
/// The result of one Oracle extraction step: the rows that mapped, plus how many rows were
/// skipped because they failed to map and which declarations they belonged to.
/// </summary>
/// <param name="Rows">Rows that mapped successfully. These are still processed.</param>
/// <param name="SkippedCount">Total number of Oracle rows that failed to map.</param>
/// <param name="SkippedKeys">
/// CusDecExternalSystemNumber (Oracle INSTANCEID) of the skipped rows, distinct and capped,
/// so <c>Errors</c> stays readable. <paramref name="SkippedCount"/> is always the full count.
/// </param>
/// <param name="FirstSkippedMessage">Exception message of the first skipped row, for diagnostics.</param>
/// <param name="CoercedCount">
/// Values that were not valid for their column and were stored as NULL/default instead of
/// skipping the row (legacy parity). The row itself is kept.
/// </param>
/// <param name="CoercedExamples">Up to 5 examples, "key=value".</param>
public sealed record SyncExtract<T>(
    IReadOnlyList<T> Rows,
    int SkippedCount,
    IReadOnlyList<string> SkippedKeys,
    string? FirstSkippedMessage = null,
    int CoercedCount = 0,
    IReadOnlyList<string>? CoercedExamples = null)
{
    /// <summary>An extract with these rows and nothing skipped.</summary>
    public static SyncExtract<T> Clean(IReadOnlyList<T> rows) => new(rows, 0, Array.Empty<string>());

    public static SyncExtract<T> Empty { get; } = Clean(Array.Empty<T>());

    public bool HasSkippedRows => SkippedCount > 0;
}
