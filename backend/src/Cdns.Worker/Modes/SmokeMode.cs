using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Cdns.Application.DTOs.Sync;
using Cdns.Application.Interfaces;
using Cdns.Infrastructure.ExternalServices;
using Cdns.Infrastructure.Sync;

namespace Cdns.Worker.Modes;

/// <summary>What one smoke step returned. <see cref="Error"/> is set when the step threw.</summary>
public sealed record SmokeStepResult(
    string Name,
    int RowCount,
    int SkippedCount,
    IReadOnlyList<string> SkippedKeys,
    TimeSpan Elapsed,
    string? FirstRowJson,
    Exception? Error,
    string? FirstSkippedMessage = null,
    int CoercedCount = 0,
    TimeSpan? TimedOutAfter = null);

/// <summary>The step names smoke mode can run (<c>--only</c>).</summary>
public static class SmokeSteps
{
    public const string PaymentSummary = "PaymentSummary";

    public static readonly IReadOnlyList<string> ValidNames = new[]
    {
        SyncStepNames.CusDec, SyncStepNames.CusDecItem, SyncStepNames.CusDecContainer,
        SyncStepNames.CusDecContainerDispatch, SyncStepNames.CusDecContainerStatus,
        SyncStepNames.CusDecStatus, SyncStepNames.CusDecStatusExitNotes, SyncStepNames.CusDecInspectStatus,
        SyncStepNames.CusDecTax, SyncStepNames.CusDecInspection, SyncStepNames.CusDecInspectionSectionTab,
        PaymentSummary,
    };

    public static string ValidNamesText => "Valid steps: " + string.Join(", ", ValidNames.Select(n => $"\"{n}\""));

    /// <summary>The canonical name for <paramref name="text"/> (case-insensitive), or null.</summary>
    public static string? Resolve(string text) =>
        ValidNames.FirstOrDefault(n => string.Equals(n, text, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Formatting and exit-code rules for smoke mode, kept apart so they can be unit-tested.</summary>
public static class SmokeReport
{
    public const int MaxKeysShown = 5;

    public static string FormatHeader(SyncWindow window) =>
        $"ASYCUDA smoke test (read-only, no Postgres). Window Colombo {window.StartColomboText} to {window.EndColomboText} "
        + $"(UTC {window.StartUtc:yyyy-MM-dd HH:mm:ss} to {window.EndUtc:yyyy-MM-dd HH:mm:ss}).";

    /// <summary>
    /// One line per step, e.g.
    /// <c>CusDec | rows=12 | skipped=0 | 1.23s | first={"CusDecNumber":...}</c>.
    /// A failed step prints its line and then the exception.
    /// </summary>
    public static string FormatLine(SmokeStepResult r)
    {
        var elapsed = r.Elapsed.TotalSeconds.ToString("0.00", CultureInfo.InvariantCulture) + "s";

        if (r.TimedOutAfter is { } timeout)
        {
            return $"{r.Name} | TIMED OUT after {timeout.TotalSeconds.ToString("0.##", CultureInfo.InvariantCulture)}s";
        }

        if (r.Error is AsycudaStepTimeoutException)
        {
            return $"{r.Name} | FAILED: {r.Error.Message}";
        }

        if (r.Error is not null)
        {
            return $"{r.Name} | FAILED | {elapsed} | {r.Error}";
        }

        var skipped = $"skipped={r.SkippedCount}";
        if (r.SkippedCount > 0)
        {
            var shown = r.SkippedKeys.Take(MaxKeysShown).ToList();
            var more = r.SkippedKeys.Count > shown.Count ? ", ..." : "";
            skipped += $" (keys: {string.Join(", ", shown)}{more})";
            if (!string.IsNullOrEmpty(r.FirstSkippedMessage))
            {
                skipped += $" first error: {r.FirstSkippedMessage}";
            }
        }

        if (r.CoercedCount > 0)
        {
            skipped += $" | coerced={r.CoercedCount}";
        }

        return $"{r.Name} | rows={r.RowCount} | {skipped} | {elapsed} | first={r.FirstRowJson ?? "(none)"}";
    }

    public static string FormatSummary(IReadOnlyCollection<SmokeStepResult> results)
    {
        var failed = results.Count(r => r.Error is not null);
        var withSkips = results.Count(r => r.Error is null && r.SkippedCount > 0);
        return $"Smoke test {(ExitCode(results) == 0 ? "PASSED" : "FAILED")}: {results.Count} steps, "
            + $"{failed} threw, {withSkips} skipped rows.";
    }

    /// <summary>0 if no step threw and no step skipped a row, else 1.</summary>
    public static int ExitCode(IEnumerable<SmokeStepResult> results) =>
        results.Any(r => r.Error is not null || r.SkippedCount > 0) ? 1 : 0;

    /// <summary>Same serialiser settings as the processors (System.Text.Json defaults, PascalCase).</summary>
    public static string? SerializeFirst<T>(IReadOnlyList<T> rows) =>
        rows.Count == 0 ? null : JsonSerializer.Serialize(rows[0]);
}

/// <summary>
/// <c>--smoke</c>: runs every Oracle extraction once for the last N hours and prints what came
/// back. Takes only <see cref="IAsycudaSyncService"/>, so it cannot touch Postgres: no
/// DbContext, no processors, no app-detail row.
/// </summary>
public sealed class SmokeRunner(IAsycudaSyncService asycuda, TextWriter output)
{
    public const string PaymentSummaryStepName = "PaymentSummary (first 2 batches of 500)";
    private const int PaymentSummaryBatchSize = 500;
    private const int PaymentSummaryBatchLimit = 2;

    public async Task<int> RunAsync(SmokeArgs args, DateTime nowUtc, CancellationToken ct)
    {
        var window = new SyncWindow(nowUtc - TimeSpan.FromHours(args.Hours), nowUtc);
        await output.WriteLineAsync(SmokeReport.FormatHeader(window));

        var results = new List<SmokeStepResult>();
        var s = asycuda;

        var timeout = args.StepTimeoutSeconds is { } secs ? TimeSpan.FromSeconds(secs) : (TimeSpan?)null;

        // Prints each page as it starts and as it completes, flushed at once, so a hang shows
        // which page stalls.
        void ReportPage(SyncPageEvent e)
        {
            var text = e.Completed
                ? $"  [{e.Step}] page {e.Page}: {e.Rows} rows, {e.Elapsed.TotalSeconds.ToString("0.00", CultureInfo.InvariantCulture)}s"
                : $"  [{e.Step}] page {e.Page} started";
            lock (output)
            {
                output.WriteLine(text);
                output.Flush();
            }
        }

        async Task Step<T>(string name, Func<CancellationToken, Task<SyncExtract<T>>> extract, string? key = null)
        {
            if (args.Only is not null && !string.Equals(args.Only, key ?? name, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            ct.ThrowIfCancellationRequested();
            var sw = Stopwatch.StartNew();
            SmokeStepResult result;
            using var stepCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            SyncPageProgress.Current = ReportPage;
            try
            {
                var task = extract(stepCts.Token);
                if (timeout is { } limit)
                {
                    var finished = await Task.WhenAny(task, Task.Delay(limit, ct));
                    if (finished != task)
                    {
                        stepCts.Cancel();
                        _ = task.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                        throw new TimeoutException($"{name} timed out after {limit.TotalSeconds}s.");
                    }
                }

                var e = await task;
                result = new SmokeStepResult(name, e.Rows.Count, e.SkippedCount, e.SkippedKeys, sw.Elapsed,
                    SmokeReport.SerializeFirst(e.Rows), null, e.FirstSkippedMessage, e.CoercedCount);
            }
            catch (TimeoutException ex)
            {
                result = new SmokeStepResult(name, 0, 0, Array.Empty<string>(), sw.Elapsed, null, ex, null, 0, timeout);
            }
            catch (Exception ex) when (!(ex is OperationCanceledException && ct.IsCancellationRequested))
            {
                result = new SmokeStepResult(name, 0, 0, Array.Empty<string>(), sw.Elapsed, null, ex);
            }
            finally
            {
                SyncPageProgress.Current = null;
            }

            results.Add(result);
            await output.WriteLineAsync(SmokeReport.FormatLine(result));
        }

        await Step(SyncStepNames.CusDec, tk => s.GetChangedCusDecsAsync(window, tk));
        await Step(SyncStepNames.CusDecItem, tk => s.GetChangedCusDecItemsAsync(window, tk));
        await Step(SyncStepNames.CusDecContainer, tk => s.GetChangedCusDecContainersAsync(window, tk));
        await Step(SyncStepNames.CusDecContainerDispatch, tk => s.GetChangedDispatchCusDecContainersAsync(window, tk));
        await Step(SyncStepNames.CusDecContainerStatus, tk => s.GetChangedCusDecContainerStatusesAsync(window, tk));
        await Step(SyncStepNames.CusDecStatus, tk => s.GetChangedCusDecStatusesAsync(window, tk));
        await Step(SyncStepNames.CusDecStatusExitNotes, tk => s.GetChangedCusDecExitNotesAsync(window, tk));
        await Step(SyncStepNames.CusDecInspectStatus, tk => s.GetChangedCusDecInspectStatusesAsync(window, tk));
        await Step(SyncStepNames.CusDecTax, tk => s.GetChangedCusDecTaxesAsync(window, tk));
        await Step(SyncStepNames.CusDecInspection, tk => s.GetChangedCusDecInspectionsAsync(window, tk));
        await Step(SyncStepNames.CusDecInspectionSectionTab, tk => s.GetChangedCusDecInspectionSectionTabsAsync(window, tk));

        // PaymentSummary has no window (full-history aggregate). Stop after two batches; leaving
        // the await foreach disposes the enumerator, which closes the Oracle reader. A mapping
        // error there throws instead of skipping, so its skipped count is always 0.
        await Step(PaymentSummaryStepName, key: SmokeSteps.PaymentSummary, extract: async tk =>
        {
            var rows = new List<CusDecPaymentSummarySyncRow>();
            var batches = 0;
            await foreach (var batch in s.ReadPaymentSummaryBatchesAsync(PaymentSummaryBatchSize, tk))
            {
                rows.AddRange(batch);
                if (++batches >= PaymentSummaryBatchLimit)
                {
                    break;
                }
            }
            return SyncExtract<CusDecPaymentSummarySyncRow>.Clean(rows);
        });

        await output.WriteLineAsync(SmokeReport.FormatSummary(results));
        return SmokeReport.ExitCode(results);
    }
}
