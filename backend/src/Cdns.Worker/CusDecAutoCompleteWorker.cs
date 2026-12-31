using Cdns.Application.Feature.Cusdec;

namespace Cdns.Worker;

/// <summary>
/// Runs automatic CusDec completion on its own timer, apart from the ASYCUDA sync. The interval
/// is CusDecAutoComplete:IntervalMinutes. An error never stops the Worker: the next run tries again.
/// </summary>
public sealed class CusDecAutoCompleteWorker(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<CusDecAutoCompleteWorker> logger) : BackgroundService
{
    public const string IntervalKey = "CusDecAutoComplete:IntervalMinutes";
    private const string SecretKey = "Cdns:MemberSubscriptionSecret";
    private const int DefaultIntervalMinutes = 5;
    private const int MaxIntervalMinutes = 24 * 60;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = Interval();
        while (!stoppingToken.IsCancellationRequested)
        {
            await RunOnceAsync(stoppingToken);
            try
            {
                await Task.Delay(interval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                // Shutting down.
            }
        }
    }

    internal TimeSpan Interval()
    {
        var configured = configuration[IntervalKey];
        if (int.TryParse(configured, out var minutes) && minutes is >= 1 and <= MaxIntervalMinutes)
            return TimeSpan.FromMinutes(minutes);

        if (!string.IsNullOrWhiteSpace(configured))
            logger.LogWarning("{Key} must be a whole number from 1 to {Max}. Using {Default}.",
                IntervalKey, MaxIntervalMinutes, DefaultIntervalMinutes);
        return TimeSpan.FromMinutes(DefaultIntervalMinutes);
    }

    internal async Task RunOnceAsync(CancellationToken ct)
    {
        // Without the secret no subscription key can be checked, so nothing may be completed.
        if (string.IsNullOrWhiteSpace(configuration[SecretKey]))
        {
            logger.LogError(
                "Automatic CusDec completion did not run: '{Key}' is not set for the Worker. " +
                "Set it to the same value as the API.", SecretKey);
            return;
        }

        try
        {
            using var scope = scopeFactory.CreateScope();
            var result = await scope.ServiceProvider
                .GetRequiredService<ICusDecAutoCompleteService>().RunAsync(ct: ct);
            logger.LogInformation("Automatic CusDec completion finished. Completed: {Completed}. Failed: {Failed}.",
                result.Completed, result.Failed);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogError(ex, "Automatic CusDec completion failed. The next run tries again.");
        }
        catch (Exception) when (ct.IsCancellationRequested)
        {
            // Shutting down mid-run. Each completion is its own transaction, so none is half done.
        }
    }
}
