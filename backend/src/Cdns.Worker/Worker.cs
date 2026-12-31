using Cdns.Application.Interfaces;
using Cdns.Domain.Entities.SystemInfrastructureAuditing;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Sync;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Cdns.Worker;

public class Worker(IServiceScopeFactory scopeFactory, IOptions<SyncOptions> options, ILogger<Worker> logger) : BackgroundService
{
    // Identifies this sync job's own row in task_schedule_app_details, so its watermark
    // (LastRunDateTime) is tracked independently of any other scheduled job that might
    // use the same table later. Fixed, arbitrary GUID generated once — never change this
    // value once it's live, or the watermark history for this job effectively resets.
    private static readonly Guid AsycudaSyncAppId = new("3f2a9c1e-6b7d-4e3a-9f0a-5d8c4b1e2a77");
    private const string AppName = "AsycudaCusDecSync";

    // Timing comes from the "Sync" configuration section; see SyncOptions for what each value
    // means and its default.
    private readonly TimeSpan SyncInterval = options.Value.Interval;
    private readonly TimeSpan SyncOverlap = options.Value.Overlap;
    private readonly TimeSpan FirstRunLookback = options.Value.FirstRunLookback;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            logger.LogInformation("ASYCUDA sync is off (Sync:Enabled is false).");
            return;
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
                // Only reached when something outside the cycle's own try fails: creating the
                // scope's services (e.g. a missing AsycudaDb connection string), or reading or
                // saving the app-detail row (e.g. Postgres unreachable). Sync failures are
                // recorded inside RunSyncCycleAsync. Swallowed so the hosted service keeps
                // looping: an exception escaping ExecuteAsync would stop this service and, by
                // default, the whole host, including PaymentSummaryWorker.
                logger.LogError(ex, "ASYCUDA sync cycle could not record its result. Next attempt in {Interval}.", SyncInterval);
            }

            try
            {
                await Task.Delay(SyncInterval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                // Shutting down — exit the loop cleanly.
            }
        }
    }

    private async Task RunSyncCycleAsync(CancellationToken stoppingToken)
    {
        // Worker itself is a long-lived singleton, but CdnsDbContext etc. are scoped
        // services, so each cycle gets its own scope.
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var syncCycleRunner = scope.ServiceProvider.GetRequiredService<SyncCycleRunner>();

        var appDetail = await db.TaskScheduleAppDetails
            .FirstOrDefaultAsync(a => a.AppId == AsycudaSyncAppId, stoppingToken);

        if (appDetail is null)
        {
            appDetail = new TaskScheduleAppDetail
            {
                AppId = AsycudaSyncAppId,
                AppName = AppName,
                LastRunDateTime = null,
                IsSuccess = false,
            };
            db.TaskScheduleAppDetails.Add(appDetail);
        }

        // Capture the run's start time up front — this becomes the new watermark on
        // success, same idea as legacy's SetDate(). One window is computed here and shared
        // by every step: from the watermark (or FirstRunLookback ago if there is none yet)
        // minus SyncOverlap, up to the run's start.
        var runStartTime = DateTimeOffset.UtcNow;
        var windowAnchorUtc = appDetail.LastRunDateTime?.UtcDateTime
            ?? runStartTime.UtcDateTime - FirstRunLookback;
        var window = new SyncWindow(windowAnchorUtc - SyncOverlap, runStartTime.UtcDateTime);

        try
        {
            logger.LogInformation(
                "ASYCUDA sync starting. Window (UTC): {StartUtc:o} to {EndUtc:o}. Oracle (Colombo): {StartColombo} to {EndColombo}",
                window.StartUtc, window.EndUtc, window.StartColomboText, window.EndColomboText);

            // The 11 extraction + process steps, in order; see SyncCycleRunner.
            var result = await syncCycleRunner.RunAsync(window, stoppingToken);
            var skippedSummaries = result.SkippedSummaries;

            if (skippedSummaries.Count > 0)
            {
                // The good rows are already processed, but a skipped row would be lost for
                // good if the watermark moved past it, so treat the run as failed and let
                // the next cycle re-read the same window.
                var errors = "Rows were skipped during Oracle extraction because they failed to map. "
                    + "Watermark not advanced; next run retries the same window."
                    + Environment.NewLine
                    + string.Join(Environment.NewLine, skippedSummaries);

                logger.LogWarning("ASYCUDA sync finished with skipped rows. {Errors}", errors);

                appDetail.IsSuccess = false;
                appDetail.Errors = errors;
                // LastRunDateTime intentionally left untouched.
            }
            else
            {
                // Only advance the watermark when the whole cycle succeeds — this is the
                // legacy bug we're deliberately fixing: a failed run must not lose its window.
                appDetail.LastRunDateTime = runStartTime;
                appDetail.IsSuccess = true;
                appDetail.Errors = null;

                logger.LogInformation("ASYCUDA sync finished. Watermark advanced to {RunStartTime:o}.", runStartTime);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down mid-cycle — not a sync failure, don't record it as one.
            return;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "ASYCUDA sync failed. Watermark not advanced; next run retries the same window.");

            appDetail.IsSuccess = false;
            appDetail.Errors = ex.ToString();
            // LastRunDateTime intentionally left untouched on failure.
        }

        await db.SaveChangesAsync(stoppingToken);
    }
}
