using Cdns.Application.DTOs.Sync;

namespace Cdns.Infrastructure.ExternalServices;

/// <summary>
/// Cuts an ordered stream of PaymentSummary rows into batches of about <c>batchSize</c> rows,
/// never splitting consecutive rows whose normalised TIN pair is equal.
/// </summary>
/// <remarks>
/// sync_cus_dec_payment_summary adds up the case/trailing-space variants of one TIN pair only
/// within one call, and then OVERWRITES the stored totals. If two variants of one pair landed
/// in different batches, the second batch would overwrite the first one's total instead of
/// adding to it. So a batch is closed only when it has reached <c>batchSize</c> rows AND the
/// next row's normalised pair differs from the last row's. A batch can therefore be larger
/// than <c>batchSize</c> by the length of one run of equal pairs.
/// This relies on the input being ordered so that equal normalised pairs are adjacent (the
/// Oracle query orders by NLSSORT(UPPER(RTRIM(..)), 'NLS_SORT=BINARY') of both TINs first).
/// </remarks>
public sealed class PaymentSummaryBatcher
{
    private readonly int _batchSize;
    private List<CusDecPaymentSummarySyncRow> _current;

    public PaymentSummaryBatcher(int batchSize)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(batchSize, 1);
        _batchSize = batchSize;
        _current = new List<CusDecPaymentSummarySyncRow>(batchSize);
    }

    /// <summary>
    /// Adds the next row. Returns the batch completed BEFORE this row when one is ready to send,
    /// otherwise null. The row itself always goes into the batch that is still open.
    /// </summary>
    public IReadOnlyList<CusDecPaymentSummarySyncRow>? Add(CusDecPaymentSummarySyncRow row)
    {
        IReadOnlyList<CusDecPaymentSummarySyncRow>? completed = null;

        if (_current.Count >= _batchSize && !HaveSameNormalisedPair(_current[^1], row))
        {
            completed = _current;
            _current = new List<CusDecPaymentSummarySyncRow>(_batchSize);
        }

        _current.Add(row);
        return completed;
    }

    /// <summary>Returns the last open batch (null if it is empty) and starts a new one.</summary>
    public IReadOnlyList<CusDecPaymentSummarySyncRow>? Flush()
    {
        if (_current.Count == 0)
        {
            return null;
        }

        var last = _current;
        _current = new List<CusDecPaymentSummarySyncRow>(_batchSize);
        return last;
    }

    /// <summary>Batches a whole ordered sequence (convenience for callers and tests).</summary>
    public static IEnumerable<IReadOnlyList<CusDecPaymentSummarySyncRow>> Split(
        IEnumerable<CusDecPaymentSummarySyncRow> orderedRows, int batchSize)
    {
        var batcher = new PaymentSummaryBatcher(batchSize);
        foreach (var row in orderedRows)
        {
            var completed = batcher.Add(row);
            if (completed is not null)
            {
                yield return completed;
            }
        }

        var last = batcher.Flush();
        if (last is not null)
        {
            yield return last;
        }
    }

    /// <summary>
    /// The pair as sync_cus_dec_payment_summary stores it: upper(rtrim(COALESCE(tin, ''))).
    /// rtrim removes trailing spaces only, so this trims ' ' only (not tabs or newlines).
    /// </summary>
    public static (string Declarant, string Consignee) NormalisedPair(CusDecPaymentSummarySyncRow row) =>
        (NormaliseTin(row.DeclarantTinNumber), NormaliseTin(row.ConsigneeTinNumber));

    public static bool HaveSameNormalisedPair(CusDecPaymentSummarySyncRow a, CusDecPaymentSummarySyncRow b) =>
        NormalisedPair(a) == NormalisedPair(b);

    private static string NormaliseTin(string? tin) => (tin ?? string.Empty).TrimEnd(' ').ToUpperInvariant();
}
