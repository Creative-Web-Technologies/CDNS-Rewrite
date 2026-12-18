using Cdns.Application.DTOs.Sync;

namespace Cdns.Application.Interfaces;

public interface IAsycudaSyncService
{
    Task<SyncExtract<CusDecSyncRow>> GetChangedCusDecsAsync(SyncWindow window, CancellationToken cancellationToken);
    Task<SyncExtract<CusDecItemSyncRow>> GetChangedCusDecItemsAsync(SyncWindow window, CancellationToken cancellationToken);
    Task<SyncExtract<CusDecContainerSyncRow>> GetChangedCusDecContainersAsync(SyncWindow window, CancellationToken cancellationToken);
    Task<SyncExtract<CusDecContainerSyncRow>> GetChangedDispatchCusDecContainersAsync(SyncWindow window, CancellationToken cancellationToken);
    Task<SyncExtract<CusDecContainerStatusSyncRow>> GetChangedCusDecContainerStatusesAsync(SyncWindow window, CancellationToken cancellationToken);
    Task<SyncExtract<CusDecStatusSyncRow>> GetChangedCusDecStatusesAsync(SyncWindow window, CancellationToken cancellationToken);
    Task<SyncExtract<CusDecStatusSyncRow>> GetChangedCusDecExitNotesAsync(SyncWindow window, CancellationToken cancellationToken);
    Task<SyncExtract<CusDecInspectStatusSyncRow>> GetChangedCusDecInspectStatusesAsync(SyncWindow window, CancellationToken cancellationToken);
    Task<SyncExtract<CusDecTaxSyncRow>> GetChangedCusDecTaxesAsync(SyncWindow window, CancellationToken cancellationToken);
    Task<SyncExtract<CusDecInspectionSyncRow>> GetChangedCusDecInspectionsAsync(SyncWindow window, CancellationToken cancellationToken);
    Task<SyncExtract<CusDecInspectionSectionTabSyncRow>> GetChangedCusDecInspectionSectionTabsAsync(SyncWindow window, CancellationToken cancellationToken);

    /// <summary>
    /// Full-history PaymentSummary totals in one pass (no window), streamed in batches of about
    /// <paramref name="batchSize"/> rows. A batch never splits rows whose normalised TIN pair is equal.
    /// </summary>
    IAsyncEnumerable<IReadOnlyList<CusDecPaymentSummarySyncRow>> ReadPaymentSummaryBatchesAsync(int batchSize, CancellationToken cancellationToken);
}
