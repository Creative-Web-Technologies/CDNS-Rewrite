using System.Runtime.CompilerServices;
using Cdns.Application.DTOs.Sync;
using Cdns.Application.Interfaces;
using Cdns.Infrastructure.Sync;

namespace Cdns.Worker.Modes;

/// <summary>Rows one step read from Oracle and how many of them passed the limit.</summary>
public sealed record LimitedStepCount(string Name, int Extracted, int Kept);

/// <summary>
/// <c>--backfill --limit-cusdecs N</c>: wraps the real service so that only the N CusDecs with the
/// lowest CusDecExternalSystemNumber, and only their child rows, reach the processors. The Oracle
/// reads are unchanged: every row is still read, and filtered here afterwards. Skipped-row counts
/// are passed through untouched, so a mapping failure still stops the run.
/// </summary>
/// <remarks>
/// Use one instance per chunk. The CusDec step must run first (as <see cref="SyncCycleRunner"/>
/// does), because it decides which declarations the other steps keep.
/// </remarks>
public sealed class LimitedAsycudaSyncService(IAsycudaSyncService inner, int limit) : IAsycudaSyncService
{
    private readonly List<LimitedStepCount> _counts = new(11);
    private HashSet<long>? _selected;

    /// <summary>One entry per step that has run, in order.</summary>
    public IReadOnlyList<LimitedStepCount> Counts => _counts;

    public async Task<SyncExtract<CusDecSyncRow>> GetChangedCusDecsAsync(SyncWindow window, CancellationToken cancellationToken)
    {
        var extract = await inner.GetChangedCusDecsAsync(window, cancellationToken);
        var kept = extract.Rows.OrderBy(r => r.CusDecExternalSystemNumber).Take(limit).ToList();
        _selected = kept.Select(r => r.CusDecExternalSystemNumber).ToHashSet();
        _counts.Add(new LimitedStepCount(SyncStepNames.CusDec, extract.Rows.Count, kept.Count));
        return extract with { Rows = kept };
    }

    public Task<SyncExtract<CusDecItemSyncRow>> GetChangedCusDecItemsAsync(SyncWindow window, CancellationToken cancellationToken) =>
        KeepChildrenAsync(SyncStepNames.CusDecItem,
            inner.GetChangedCusDecItemsAsync(window, cancellationToken), r => r.CusDecExternalSystemNumber);

    public Task<SyncExtract<CusDecContainerSyncRow>> GetChangedCusDecContainersAsync(SyncWindow window, CancellationToken cancellationToken) =>
        KeepChildrenAsync(SyncStepNames.CusDecContainer,
            inner.GetChangedCusDecContainersAsync(window, cancellationToken), r => r.CusDecExternalSystemNumber);

    public Task<SyncExtract<CusDecContainerSyncRow>> GetChangedDispatchCusDecContainersAsync(SyncWindow window, CancellationToken cancellationToken) =>
        KeepChildrenAsync(SyncStepNames.CusDecContainerDispatch,
            inner.GetChangedDispatchCusDecContainersAsync(window, cancellationToken), r => r.CusDecExternalSystemNumber);

    public Task<SyncExtract<CusDecContainerStatusSyncRow>> GetChangedCusDecContainerStatusesAsync(SyncWindow window, CancellationToken cancellationToken) =>
        KeepChildrenAsync(SyncStepNames.CusDecContainerStatus,
            inner.GetChangedCusDecContainerStatusesAsync(window, cancellationToken), r => r.CusDecExternalSystemNumber);

    public Task<SyncExtract<CusDecStatusSyncRow>> GetChangedCusDecStatusesAsync(SyncWindow window, CancellationToken cancellationToken) =>
        KeepChildrenAsync(SyncStepNames.CusDecStatus,
            inner.GetChangedCusDecStatusesAsync(window, cancellationToken), r => r.CusDecExternalSystemNumber);

    public Task<SyncExtract<CusDecStatusSyncRow>> GetChangedCusDecExitNotesAsync(SyncWindow window, CancellationToken cancellationToken) =>
        KeepChildrenAsync(SyncStepNames.CusDecStatusExitNotes,
            inner.GetChangedCusDecExitNotesAsync(window, cancellationToken), r => r.CusDecExternalSystemNumber);

    public Task<SyncExtract<CusDecInspectStatusSyncRow>> GetChangedCusDecInspectStatusesAsync(SyncWindow window, CancellationToken cancellationToken) =>
        KeepChildrenAsync(SyncStepNames.CusDecInspectStatus,
            inner.GetChangedCusDecInspectStatusesAsync(window, cancellationToken), r => r.CusDecExternalSystemNumber);

    public Task<SyncExtract<CusDecTaxSyncRow>> GetChangedCusDecTaxesAsync(SyncWindow window, CancellationToken cancellationToken) =>
        KeepChildrenAsync(SyncStepNames.CusDecTax,
            inner.GetChangedCusDecTaxesAsync(window, cancellationToken), r => r.CusDecExternalSystemNumber);

    public Task<SyncExtract<CusDecInspectionSyncRow>> GetChangedCusDecInspectionsAsync(SyncWindow window, CancellationToken cancellationToken) =>
        KeepChildrenAsync(SyncStepNames.CusDecInspection,
            inner.GetChangedCusDecInspectionsAsync(window, cancellationToken), r => r.CusDecExternalSystemNumber);

    public Task<SyncExtract<CusDecInspectionSectionTabSyncRow>> GetChangedCusDecInspectionSectionTabsAsync(SyncWindow window, CancellationToken cancellationToken) =>
        KeepChildrenAsync(SyncStepNames.CusDecInspectionSectionTab,
            inner.GetChangedCusDecInspectionSectionTabsAsync(window, cancellationToken), r => r.CusDecExternalSystemNumber);

    // Backfill never runs PaymentSummary, so a limited run has nothing to limit there. Fail
    // loudly rather than pass an unlimited full-history read through.
    public async IAsyncEnumerable<IReadOnlyList<CusDecPaymentSummarySyncRow>> ReadPaymentSummaryBatchesAsync(
        int batchSize, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await Task.CompletedTask;
        throw new NotSupportedException("PaymentSummary is not part of a limited backfill.");
#pragma warning disable CS0162 // Unreachable: the yield only makes this an async iterator.
        yield break;
#pragma warning restore CS0162
    }

    private async Task<SyncExtract<T>> KeepChildrenAsync<T>(
        string name, Task<SyncExtract<T>> read, Func<T, long> cusDecNumber)
    {
        var selected = _selected
            ?? throw new InvalidOperationException("The CusDec step must run before the child steps.");
        var extract = await read;
        var kept = extract.Rows.Where(r => selected.Contains(cusDecNumber(r))).ToList();
        _counts.Add(new LimitedStepCount(name, extract.Rows.Count, kept.Count));
        return extract with { Rows = kept };
    }
}
