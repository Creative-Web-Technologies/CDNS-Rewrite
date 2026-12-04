using Cdns.Infrastructure.ExternalServices;
using Cdns.Infrastructure.Sync;
using Microsoft.Extensions.Options;

namespace Cdns.Worker;

/// <summary>
/// Runs the eReg sync every IntervalMinutes (replaces legacy ERegDataSYncWindowsService).
/// Only registered when EregSync:Enabled = true (see Program.cs).
/// </summary>
public class EregSyncWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<EregSyncOptions> options,
    ILogger<EregSyncWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromMinutes(Math.Max(1, options.Value.IntervalMinutes));
        logger.LogInformation("eReg sync worker started. Runs every {Interval}.", interval);

        using var timer = new PeriodicTimer(interval);
        do
        {
            try
            {
                // New scope per run: DbContext is scoped, the worker lives forever.
                using var scope = scopeFactory.CreateScope();
                var runner = scope.ServiceProvider.GetRequiredService<EregSyncRunner>();
                await runner.RunAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break; // shutting down
            }
            catch (Exception ex)
            {
                // e.g. no eReg source configured. Keep the worker alive; try again next tick.
                logger.LogError(ex, "eReg sync could not start. Will retry next interval.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}