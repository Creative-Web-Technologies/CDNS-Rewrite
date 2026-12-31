using System.Globalization;
using Cdns.Application.Interfaces;
using Cdns.Domain.Entities.SystemInfrastructureAuditing;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Sync;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Cdns.Worker.Modes;

/// <summary>
/// <c>--backfill</c>: runs <see cref="SyncCycleRunner"/> (the Worker's 11 steps and processors)
/// over consecutive windows from <c>--from</c> to <c>--to</c>, one chunk at a time. PaymentSummary
/// is not part of it: that is a full-history recompute the hourly PaymentSummaryWorker does.
/// </summary>
/// <remarks>
/// Progress is kept in its own task_schedule_app_details row; the Worker's and the
/// PaymentSummaryWorker's rows are never read or written. LastRunDateTime is the end of the
/// last fully completed chunk. A chunk that throws or skips a row stops the run without
/// advancing it, so a re-run with the same <c>--from</c> resumes at that chunk.
/// A run with <c>--limit-cusdecs</c> loads only part of each chunk, so it never creates or
/// changes that row, on success or failure. It still reads it to choose where to start.
/// </remarks>
public sealed class BackfillRunner(IServiceScopeFactory scopeFactory, TextWriter output, Func<DateTime>? utcNow = null)
{
    // The backfill's own row in task_schedule_app_details. Fixed GUID generated once on
    // 2026-12-17: never change this value, or the backfill's resume point is lost.
    public static readonly Guid BackfillAppId = new("a7cca28f-1e58-4668-a14d-0019cc6b04d9");
    public const string AppName = "AsycudaBackfill";

    /// <summary>Exit code when the run refuses to start (no --yes, or nothing sensible to do).</summary>
    public const int RefusedExitCode = 2;

    private readonly Func<DateTime> _utcNow = utcNow ?? (() => DateTime.UtcNow);

    public async Task<int> RunAsync(BackfillArgs args, CancellationToken ct)
    {
        var nowUtc = _utcNow();
        var fromUtc = ColomboMidnightToUtc(args.From);
        var toUtc = args.To is { } to ? ColomboMidnightToUtc(to) : nowUtc;
        if (toUtc > nowUtc)
        {
            await output.WriteLineAsync($"--to is in the future; stopping at now ({Colombo(nowUtc)} Colombo) instead.");
            toUtc = nowUtc;
        }

        if (fromUtc >= toUtc)
        {
            await output.WriteLineAsync($"Nothing to backfill: --from {Colombo(fromUtc)} is not before {Colombo(toUtc)} (Colombo).");
            return RefusedExitCode;
        }

        DateTime startUtc;
        using (var scope = scopeFactory.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
            await output.WriteLineAsync(await DescribeTargetAsync(db, ct));

            var stored = await db.TaskScheduleAppDetails.AsNoTracking()
                .FirstOrDefaultAsync(a => a.AppId == BackfillAppId, ct);
            var storedUtc = stored?.LastRunDateTime?.UtcDateTime;

            startUtc = fromUtc;
            if (storedUtc is { } resumeUtc && resumeUtc > fromUtc)
            {
                startUtc = resumeUtc;
                await output.WriteLineAsync(
                    $"Resuming from the stored backfill point {Colombo(resumeUtc)} Colombo (later than --from {Colombo(fromUtc)}).");
            }

            if (startUtc >= toUtc)
            {
                await output.WriteLineAsync(
                    $"Nothing to do: the stored backfill point {Colombo(startUtc)} is at or after the end {Colombo(toUtc)} (Colombo).");
                return 0;
            }
        }

        var chunk = TimeSpan.FromHours(args.ChunkHours);
        var chunkCount = (int)Math.Ceiling((toUtc - startUtc) / chunk);
        await output.WriteLineAsync(
            $"Plan: Colombo {Colombo(startUtc)} to {Colombo(toUtc)} (end exclusive), {chunkCount} chunk(s) of up to "
            + $"{args.ChunkHours} h. All 11 sync steps per chunk; PaymentSummary is not included.");
        if (args.LimitCusDecs is { } planLimit)
        {
            await output.WriteLineAsync(
                $"--limit-cusdecs {planLimit}: each chunk writes only its first {planLimit} CusDec(s) by "
                + "CusDecExternalSystemNumber, and only their child rows.");
            await output.WriteLineAsync(
                "WARNING: this upserts ASYCUDA rows into the database named above. "
                + "The resume position is not saved.");
        }
        else
        {
            await output.WriteLineAsync(
                "WARNING: this upserts ASYCUDA rows into the database named above and stores its progress in "
                + $"task_schedule_app_details ({AppName}).");
        }

        if (!args.Yes)
        {
            await output.WriteLineAsync("Nothing written. Check the database name, then re-run with --yes to proceed.");
            return RefusedExitCode;
        }

        var n = 0;
        var totals = new List<(string Name, int Kept)>();
        for (var chunkStart = startUtc; chunkStart < toUtc; chunkStart += chunk)
        {
            n++;
            var chunkEnd = chunkStart + chunk < toUtc ? chunkStart + chunk : toUtc;
            var window = new SyncWindow(chunkStart, chunkEnd);
            var label = $"[{n}/{chunkCount}] Colombo {window.StartColomboText} to {window.EndColomboText}";

            using var scope = scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
            // A limited run gets its own runner around a filtering service, and no app-detail row:
            // with nothing tracked, none of the SaveChanges calls below can create or move it.
            LimitedAsycudaSyncService? limited = null;
            SyncCycleRunner runner;
            TaskScheduleAppDetail? appDetail = null;
            if (args.LimitCusDecs is { } limit)
            {
                limited = new LimitedAsycudaSyncService(
                    scope.ServiceProvider.GetRequiredService<IAsycudaSyncService>(), limit);
                runner = ActivatorUtilities.CreateInstance<SyncCycleRunner>(scope.ServiceProvider, limited);
            }
            else
            {
                runner = scope.ServiceProvider.GetRequiredService<SyncCycleRunner>();
                appDetail = await LoadOrAddAppDetailAsync(db, ct);
            }

            SyncCycleResult result;
            try
            {
                result = await runner.RunAsync(window, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                await output.WriteLineAsync($"{label} cancelled. Backfill point not advanced.");
                await ReportLimitedEndAsync();
                return 1;
            }
            catch (Exception ex)
            {
                if (appDetail is not null)
                {
                    appDetail.IsSuccess = false;
                    appDetail.Errors = $"Backfill chunk {label} failed:{Environment.NewLine}{ex}";
                    await db.SaveChangesAsync(CancellationToken.None);
                }

                await output.WriteLineAsync($"{label} FAILED. Backfill point not advanced; stopping.");
                await output.WriteLineAsync(ex.ToString());
                await ReportLimitedEndAsync();
                return 1;
            }

            if (limited is not null)
            {
                foreach (var step in limited.Counts)
                {
                    await output.WriteLineAsync($"{label} {step.Name}: extracted {step.Extracted}, kept {step.Kept}");
                    var i = totals.FindIndex(t => t.Name == step.Name);
                    if (i < 0)
                    {
                        totals.Add((step.Name, step.Kept));
                    }
                    else
                    {
                        totals[i] = (step.Name, totals[i].Kept + step.Kept);
                    }
                }
            }

            if (result.HadSkippedRows)
            {
                var summaries = string.Join(Environment.NewLine, result.SkippedSummaries);
                if (appDetail is not null)
                {
                    appDetail.IsSuccess = false;
                    appDetail.Errors = $"Backfill chunk {label} skipped rows; backfill point not advanced.{Environment.NewLine}{summaries}";
                    await db.SaveChangesAsync(CancellationToken.None);
                }

                await output.WriteLineAsync($"{label} SKIPPED ROWS. Backfill point not advanced; stopping.");
                await output.WriteLineAsync(summaries);
                await ReportLimitedEndAsync();
                return 1;
            }

            if (appDetail is not null)
            {
                appDetail.LastRunDateTime = new DateTimeOffset(DateTime.SpecifyKind(chunkEnd, DateTimeKind.Utc));
                appDetail.IsSuccess = true;
                appDetail.Errors = null;
                await db.SaveChangesAsync(CancellationToken.None);
            }

            await output.WriteLineAsync(FormatProgress(label, result));
        }

        await output.WriteLineAsync($"Backfill complete up to {Colombo(toUtc)} Colombo.");
        await ReportLimitedEndAsync();
        return 0;

        // Totals are rows passed to the sync functions in chunks that ran all 11 steps.
        async Task ReportLimitedEndAsync()
        {
            if (args.LimitCusDecs is null)
            {
                return;
            }

            if (totals.Count > 0)
            {
                await output.WriteLineAsync(
                    "Total rows written: " + string.Join(", ", totals.Select(t => $"{t.Name}={t.Kept}")));
            }

            await output.WriteLineAsync("Resume position NOT saved because --limit-cusdecs was used.");
        }
    }

    public static string FormatProgress(string label, SyncCycleResult result)
    {
        var counts = string.Join(", ", result.Steps.Select(s => $"{s.Name}={s.RowCount}"));
        var elapsed = result.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture);
        return $"{label} ok | {counts} | {elapsed}s";
    }

    /// <summary>Colombo midnight at the start of <paramref name="day"/>, as UTC.</summary>
    public static DateTime ColomboMidnightToUtc(DateOnly day) =>
        DateTime.SpecifyKind(SriLankaTime.FromColomboToUtc(day.ToDateTime(TimeOnly.MinValue)), DateTimeKind.Utc);

    private static string Colombo(DateTime utc) => SyncWindow.FormatForOracle(SriLankaTime.ToColombo(utc));

    private static async Task<string> DescribeTargetAsync(CdnsDbContext db, CancellationToken ct)
    {
        var database = await db.Database
            .SqlQueryRaw<string>("SELECT current_database() AS \"Value\"")
            .SingleAsync(ct);
        var builder = new NpgsqlConnectionStringBuilder(db.Database.GetConnectionString());
        return $"Target Postgres: database '{database}' on {builder.Host}:{builder.Port}.";
    }

    private static async Task<TaskScheduleAppDetail> LoadOrAddAppDetailAsync(CdnsDbContext db, CancellationToken ct)
    {
        var appDetail = await db.TaskScheduleAppDetails.FirstOrDefaultAsync(a => a.AppId == BackfillAppId, ct);
        if (appDetail is null)
        {
            appDetail = new TaskScheduleAppDetail
            {
                AppId = BackfillAppId,
                AppName = AppName,
                LastRunDateTime = null,
                IsSuccess = false,
            };
            db.TaskScheduleAppDetails.Add(appDetail);
        }

        return appDetail;
    }
}
