using Cdns.Application.DTOs.Sync;
using Cdns.Application.Interfaces;
using Cdns.Application.Sync;
using Cdns.Domain.Entities.SystemInfrastructureAuditing;
using Cdns.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Cdns.Infrastructure.Sync;

/// <summary>
/// Runs ONE full eReg -> CDNS master-member sync (replaces legacy ERegDataSYncWindowsService).
/// Read eReg -> clean rows -> (transaction + lock) -> write -> commit -> record the run.
/// Spec: docs/ereg-sync-spec.md
/// </summary>
public class EregSyncRunner
{
    // This job's row in task_schedule_app_details. Fixed GUID: never change it once live.
    public static readonly Guid AppId = new("b7c1e2d4-5a8f-4c3e-9d21-6f0a3e8b4c17");
    public const string AppName = "EReg"; // same AppName as legacy

    // Key for the Postgres advisory lock. Any fixed number works; this is "EREGSYNC" in hex.
    private const long RunLockKey = 0x45524547_53594E43;

    private const int ErrorsMaxLength = 4000; // task_schedule_app_details.errors is varchar(4000)
    private const int MaxIdsInLog = 20;

    private readonly CdnsDbContext _db;
    private readonly IEregTradeUserSource _source;
    private readonly EregMasterMemberWriter _writer;
    private readonly ILogger<EregSyncRunner> _logger;

    public EregSyncRunner(
        CdnsDbContext db,
        IEregTradeUserSource source,
        EregMasterMemberWriter writer,
        ILogger<EregSyncRunner> logger)
    {
        _db = db;
        _source = source;
        _writer = writer;
        _logger = logger;
    }

    public async Task<EregSyncRunResult> RunAsync(CancellationToken cancellationToken)
    {
        var startedAt = DateTimeOffset.UtcNow;
        _logger.LogInformation("eReg sync starting.");

        EregSyncRunResult result;
        try
        {
            // 1. Read eReg (outside the transaction: it is slow and over the network).
            var rows = await _source.ReadActiveUsersAsync(cancellationToken);

            // 2. Safety check: real eReg has ~81k active users. 0 means eReg is down/misconfigured.
            if (rows.Count == 0)
                throw new InvalidOperationException("eReg returned 0 active users. Refusing to sync.");

            // 3. Clean every row and count the bad ones (spec B4: legacy hid these).
            var normalized = rows.Select(EregRowNormalizer.Normalize).ToList();
            var skippedEmpty = normalized.Count(r => r.Status == EregRowStatus.SkippedEmptyUsername);
            var rejected     = normalized.Where(r => r.Status == EregRowStatus.RejectedInvalidTin).ToList();
            var flagged      = normalized.Where(r => r.IsFlagged).ToList();
            var valid        = normalized.Count(r => r.Status == EregRowStatus.Valid);

            // Log eReg ids only (never emails or TINs: personal data).
            if (rejected.Count > 0)
                _logger.LogWarning("eReg sync: {Count} rows rejected (TIN shorter than 9). eReg ids: {Ids}",
                    rejected.Count, FirstIds(rejected));
            if (flagged.Count > 0)
                _logger.LogWarning("eReg sync: {Count} rows have a risky TIN shape. eReg ids: {Ids}",
                    flagged.Count, FirstIds(flagged));

            // 4-6. Transaction + lock + write + commit.
            EregMasterMemberWriteResult? write;
            await using (var transaction = await _db.Database.BeginTransactionAsync(cancellationToken))
            {
                if (!await TryTakeRunLockAsync(cancellationToken))
                {
                    _logger.LogWarning("eReg sync skipped: another run is already in progress.");
                    return new EregSyncRunResult(EregSyncRunStatus.SkippedAlreadyRunning,
                        rows.Count, valid, skippedEmpty, rejected.Count, flagged.Count, null, null);
                    // transaction is disposed here -> rolled back, lock never taken.
                }

                write = await _writer.WriteAsync(normalized, startedAt.UtcDateTime, cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }

            result = new EregSyncRunResult(EregSyncRunStatus.Succeeded,
                rows.Count, valid, skippedEmpty, rejected.Count, flagged.Count, write, null);

            _logger.LogInformation(
                "eReg sync finished. Read {Read}, valid {Valid}, skipped {Skipped}, rejected {Rejected}, flagged {Flagged}. " +
                "Companies +{CompIns} ~{CompUpd}, members +{MemIns}, logins +{UserIns}, links +{MapIns}, " +
                "existing normal members skipped {ExistSkip}, companies no longer in eReg {NotInEreg}.",
                result.RowsRead, result.RowsValid, result.SkippedEmptyUsername, result.RejectedInvalidTin, result.FlaggedRiskyTin,
                write.CompaniesInserted, write.CompaniesUpdated, write.MembersInserted, write.MemberUsersInserted,
                write.MappingsInserted, write.ExistingMembersSkipped, write.CompaniesNotInEreg);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // App is shutting down: not a sync failure. Transaction already rolled back.
            throw;
        }
        catch (Exception ex)
        {
            // Spec B3: legacy swallowed errors. We log AND record them.
            _logger.LogError(ex, "eReg sync failed. Nothing was saved (transaction rolled back).");
            result = new EregSyncRunResult(EregSyncRunStatus.Failed, 0, 0, 0, 0, 0, null, ex.ToString());
        }

        // 7. Record the run (outside the sync transaction, so a failure is recorded too).
        await RecordRunAsync(startedAt, result, cancellationToken);
        return result;
    }

    private async Task<bool> TryTakeRunLockAsync(CancellationToken cancellationToken)
    {
        // Transaction-level lock: released automatically on commit/rollback, even if the app crashes.
        var connection = (NpgsqlConnection)_db.Database.GetDbConnection();
        await using var command = new NpgsqlCommand("SELECT pg_try_advisory_xact_lock(@key)", connection);
        command.Transaction = (NpgsqlTransaction?)_db.Database.CurrentTransaction?.GetDbTransaction();
        command.Parameters.AddWithValue("key", RunLockKey);
        return (bool)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    private async Task RecordRunAsync(DateTimeOffset startedAt, EregSyncRunResult result, CancellationToken cancellationToken)
    {
        try
        {
            _db.ChangeTracker.Clear(); // start clean after a possibly failed transaction

            var detail = await _db.TaskScheduleAppDetails
                .FirstOrDefaultAsync(a => a.AppId == AppId, cancellationToken);

            if (detail is null)
            {
                detail = new TaskScheduleAppDetail { AppId = AppId, AppName = AppName };
                _db.TaskScheduleAppDetails.Add(detail);
            }

            detail.LastRunDateTime = startedAt;
            detail.IsSuccess = result.Status == EregSyncRunStatus.Succeeded;
            detail.Errors = result.Error is null ? null
                : result.Error.Length <= ErrorsMaxLength ? result.Error
                : result.Error[..ErrorsMaxLength];

            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Don't let a logging-table problem hide the real result; it is already in the logs.
            _logger.LogError(ex, "eReg sync: could not record the run in task_schedule_app_details.");
        }
    }

    private static string FirstIds(IEnumerable<NormalizedEregRow> rows) =>
        string.Join(", ", rows.Take(MaxIdsInLog).Select(r => r.EregId));
}