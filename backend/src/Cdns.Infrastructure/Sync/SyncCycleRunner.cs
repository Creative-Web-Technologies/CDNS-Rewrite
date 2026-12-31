using System.Diagnostics;
using Cdns.Application.DTOs.Sync;
using Cdns.Application.Interfaces;
using Microsoft.Extensions.Logging;

namespace Cdns.Infrastructure.Sync;

/// <summary>
/// Step names shared by <see cref="SyncCycleRunner"/>, the Worker's <c>Errors</c> text and the
/// worker's smoke mode, so all three always name the same steps the same way.
/// </summary>
public static class SyncStepNames
{
    public const string CusDec = "CusDec";
    public const string CusDecItem = "CusDecItem";
    public const string CusDecContainer = "CusDecContainer";
    public const string CusDecContainerDispatch = "CusDecContainer (dispatch)";
    public const string CusDecContainerStatus = "CusDecContainerStatus";
    public const string CusDecStatus = "CusDecStatus";
    public const string CusDecStatusExitNotes = "CusDecStatus (exit notes)";
    public const string CusDecInspectStatus = "CusDecInspectStatus";
    public const string CusDecTax = "CusDecTax";
    public const string CusDecInspection = "CusDecInspection";
    public const string CusDecInspectionSectionTab = "CusDecInspectionSectionTab";
}

/// <summary>The outcome of one extraction + process step of a sync cycle.</summary>
/// <param name="Name">Step name (see <see cref="SyncStepNames"/>).</param>
/// <param name="RowCount">Rows that mapped and were passed to the processor.</param>
/// <param name="SkippedCount">Oracle rows that failed to map (full count).</param>
/// <param name="SkippedKeys">CusDecExternalSystemNumber of skipped rows, distinct and capped.</param>
/// <param name="Elapsed">Extraction plus processing time.</param>
public sealed record SyncStepResult(
    string Name, int RowCount, int SkippedCount, IReadOnlyList<string> SkippedKeys, TimeSpan Elapsed)
{
    public bool HasSkippedRows => SkippedCount > 0;

    /// <summary>
    /// One line for the app-detail row's <c>Errors</c>, e.g.
    /// "CusDec: 3 row(s) skipped. CusDecExternalSystemNumber: 111, 222". Same text the Worker
    /// wrote before the runner existed.
    /// </summary>
    public string SkippedSummary
    {
        get
        {
            var keys = string.Join(", ", SkippedKeys);
            var keysNote = SkippedKeys.Count < SkippedCount ? " (distinct, first 20 at most)" : "";
            return $"{Name}: {SkippedCount} row(s) skipped. CusDecExternalSystemNumber{keysNote}: {keys}";
        }
    }
}

/// <summary>The outcome of all steps of one sync cycle, in the order they ran.</summary>
public sealed record SyncCycleResult(IReadOnlyList<SyncStepResult> Steps, TimeSpan Elapsed)
{
    /// <summary>True if any step skipped a row; the caller must then not advance its watermark.</summary>
    public bool HadSkippedRows => Steps.Any(s => s.HasSkippedRows);

    /// <summary><see cref="SyncStepResult.SkippedSummary"/> of every step that skipped rows.</summary>
    public IReadOnlyList<string> SkippedSummaries =>
        Steps.Where(s => s.HasSkippedRows).Select(s => s.SkippedSummary).ToList();
}

/// <summary>
/// Runs the 11 ASYCUDA extraction steps for one window, each followed by its processor.
/// Owns no watermark and no app-detail row: the caller (the Worker, or the backfill mode)
/// computes the window and decides what the result means. An exception from any step
/// propagates; steps that already ran stay committed (each processor call commits on its own,
/// and every sync function is an idempotent upsert).
/// </summary>
public sealed class SyncCycleRunner(
    IAsycudaSyncService asycudaSyncService,
    CusDecSyncProcessor cusDecProcessor,
    CusDecItemSyncProcessor itemProcessor,
    CusDecContainerSyncProcessor containerProcessor,
    CusDecContainerStatusSyncProcessor containerStatusProcessor,
    CusDecStatusSyncProcessor statusProcessor,
    CusDecInspectStatusSyncProcessor inspectStatusProcessor,
    CusDecTaxSyncProcessor taxProcessor,
    CusDecInspectionSyncProcessor inspectionProcessor,
    CusDecInspectionSectionTabSyncProcessor inspectionSectionTabProcessor,
    ILogger<SyncCycleRunner> logger)
{
    public async Task<SyncCycleResult> RunAsync(SyncWindow window, CancellationToken cancellationToken)
    {
        var total = Stopwatch.StartNew();
        var steps = new List<SyncStepResult>(11);
        var s = asycudaSyncService;
        var ct = cancellationToken;

        // Parents go first so the children's inline joins resolve within the same cycle.
        // This differs from legacy's order (WS:20-53) in two places: dispatch containers run
        // straight after main containers (legacy ran them near the end, after Inspection
        // section tabs), so container statuses can link to them in the same cycle; and exit
        // notes run before inspect status (legacy ran InspectStatus first). Status, exit
        // notes and inspect status write different keys, so their relative order does not
        // change the result.
        steps.Add(await RunStepAsync(SyncStepNames.CusDec,
            () => s.GetChangedCusDecsAsync(window, ct), cusDecProcessor.ProcessAsync, ct));
        steps.Add(await RunStepAsync(SyncStepNames.CusDecItem,
            () => s.GetChangedCusDecItemsAsync(window, ct), itemProcessor.ProcessAsync, ct));
        steps.Add(await RunStepAsync(SyncStepNames.CusDecContainer,
            () => s.GetChangedCusDecContainersAsync(window, ct), containerProcessor.ProcessAsync, ct));
        steps.Add(await RunStepAsync(SyncStepNames.CusDecContainerDispatch,
            () => s.GetChangedDispatchCusDecContainersAsync(window, ct), containerProcessor.ProcessAsync, ct));
        steps.Add(await RunStepAsync(SyncStepNames.CusDecContainerStatus,
            () => s.GetChangedCusDecContainerStatusesAsync(window, ct), containerStatusProcessor.ProcessAsync, ct));
        steps.Add(await RunStepAsync(SyncStepNames.CusDecStatus,
            () => s.GetChangedCusDecStatusesAsync(window, ct), statusProcessor.ProcessAsync, ct));
        steps.Add(await RunStepAsync(SyncStepNames.CusDecStatusExitNotes,
            () => s.GetChangedCusDecExitNotesAsync(window, ct), statusProcessor.ProcessAsync, ct));
        steps.Add(await RunStepAsync(SyncStepNames.CusDecInspectStatus,
            () => s.GetChangedCusDecInspectStatusesAsync(window, ct), inspectStatusProcessor.ProcessAsync, ct));
        steps.Add(await RunStepAsync(SyncStepNames.CusDecTax,
            () => s.GetChangedCusDecTaxesAsync(window, ct), taxProcessor.ProcessAsync, ct));
        steps.Add(await RunStepAsync(SyncStepNames.CusDecInspection,
            () => s.GetChangedCusDecInspectionsAsync(window, ct), inspectionProcessor.ProcessAsync, ct));
        steps.Add(await RunStepAsync(SyncStepNames.CusDecInspectionSectionTab,
            () => s.GetChangedCusDecInspectionSectionTabsAsync(window, ct), inspectionSectionTabProcessor.ProcessAsync, ct));

        return new SyncCycleResult(steps, total.Elapsed);
    }

    private async Task<SyncStepResult> RunStepAsync<T>(
        string name,
        Func<Task<SyncExtract<T>>> extract,
        Func<IReadOnlyList<T>, CancellationToken, Task> process,
        CancellationToken cancellationToken)
    {
        var sw = Stopwatch.StartNew();
        var extracted = await extract();
        await process(extracted.Rows, cancellationToken);
        var result = new SyncStepResult(
            name, extracted.Rows.Count, extracted.SkippedCount, extracted.SkippedKeys, sw.Elapsed);

        logger.LogInformation(
            "{Step} sync finished. {RowCount} rows processed, {SkippedCount} skipped.",
            name, result.RowCount, result.SkippedCount);

        return result;
    }
}
