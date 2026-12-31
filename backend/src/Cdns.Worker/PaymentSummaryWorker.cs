using System.Diagnostics;
using Cdns.Application.Interfaces;
using Cdns.Domain.Entities.SystemInfrastructureAuditing;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Sync;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Cdns.Worker;

/// <summary>
/// Hourly full-history recompute of cus_dec_payment_summaries (replaces legacy AsycudaHourSync).
/// Runs independently of <see cref="Worker"/>, with its own row in task_schedule_app_details.
/// </summary>
/// <remarks>
/// There is no date window: every cycle re-reads all totals from Oracle and overwrites them, so
/// LastRunDateTime here only records the start of the last fully successful cycle. It is not
/// used to compute anything. If a cycle fails part-way, the batches already written keep their
/// new totals and the rest keep the previous cycle's totals until the next successful cycle.
/// </remarks>
public class PaymentSummaryWorker(IServiceScopeFactory scopeFactory, IOptions<SyncOptions> options, ILogger<PaymentSummaryWorker> logger) : BackgroundService
{
    // Identifies this job's own row in task_schedule_app_details. Fixed GUID generated once on
    // 2026-12-17. NEVER change this value: a new value would create a second row and lose this
    // job's run history.
    private static readonly Guid PaymentSummarySyncAppId = new("e0234fe0-1d16-435d-a8db-46114357d760");
    private const string AppName = "AsycudaPaymentSummarySync";

    // Timing comes from the "Sync" configuration section; see SyncOptions for each default
    // (hourly, first cycle 10 minutes after start). Tests set the initial delay to zero.
    private readonly TimeSpan SyncInterval = options.Value.PaymentSummaryInterval;
    private readonly TimeSpan InitialDelay = options.Value.PaymentSummaryInitialDelay;

    private const int BatchSize = 5000;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            logger.LogInformation("PaymentSummary sync is off (Sync:Enabled is false).");
            return;
        }

        if (InitialDelay > TimeSpan.Zero)
        {
            logger.LogInformation("PaymentSummary sync: first cycle in {InitialDelay}.", InitialDelay);
            try
            {
                await Task.Delay(InitialDelay, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                // Shut down before the first cycle.
                return;
            }
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunSyncCycleAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // Shutting down: exit the loop cleanly.
                return;
            }
            catch (Exception ex)
            {
                // Only reached when reading or saving the app-detail row itself fails (e.g.
                // Postgres unreachable). Sync failures are recorded inside RunSyncCycleAsync.
                // Swallowed so the hosted service keeps looping: an exception escaping
                // ExecuteAsync would stop this service and, by default, the whole host,
                // including the CusDec Worker.
                logger.LogError(ex, "PaymentSummary sync cycle could not record its result. Next attempt in {Interval}.", SyncInterval);
            }

            try
            {
                await Task.Delay(SyncInterval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                // Shutting down: exit the loop cleanly.
            }
        }
    }

    private async Task RunSyncCycleAsync(CancellationToken stoppingToken)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var asycudaSyncService = scope.ServiceProvider.GetRequiredService<IAsycudaSyncService>();
        var processor = scope.ServiceProvider.GetRequiredService<CusDecPaymentSummarySyncProcessor>();

        var appDetail = await db.TaskScheduleAppDetails
            .FirstOrDefaultAsync(a => a.AppId == PaymentSummarySyncAppId, stoppingToken);

        if (appDetail is null)
        {
            appDetail = new TaskScheduleAppDetail
            {
                AppId = PaymentSummarySyncAppId,
                AppName = AppName,
                LastRunDateTime = null,
                IsSuccess = false,
            };
            db.TaskScheduleAppDetails.Add(appDetail);
        }

        var cycleStart = DateTimeOffset.UtcNow;
        var stopwatch = Stopwatch.StartNew();
        var rowCount = 0;
        var batchCount = 0;

        try
        {
            logger.LogInformation("PaymentSummary sync starting (full-history recompute, batches of about {BatchSize} rows).", BatchSize);

            await foreach (var batch in asycudaSyncService.ReadPaymentSummaryBatchesAsync(BatchSize, stoppingToken))
            {
                await processor.ProcessAsync(batch, stoppingToken);
                rowCount += batch.Count;
                batchCount++;
            }

            appDetail.LastRunDateTime = cycleStart;
            appDetail.IsSuccess = true;
            appDetail.Errors = null;

            logger.LogInformation(
                "PaymentSummary sync finished. {RowCount} Oracle rows written in {BatchCount} batches in {Elapsed}.",
                rowCount, batchCount, stopwatch.Elapsed);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down mid-cycle: not a sync failure, don't record it as one.
            return;
        }
        catch (Exception ex)
        {
            logger.LogError(
                ex,
                "PaymentSummary sync failed after {RowCount} Oracle rows in {BatchCount} batches in {Elapsed}. "
                + "Batches already written keep their new totals; the next cycle recomputes everything.",
                rowCount, batchCount, stopwatch.Elapsed);

            appDetail.IsSuccess = false;
            appDetail.Errors = ex.ToString();
            // LastRunDateTime intentionally left untouched on failure.
        }

        await db.SaveChangesAsync(stoppingToken);
    }
}
