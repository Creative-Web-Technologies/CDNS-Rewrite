using System.Text.Json;
using Cdns.Application.DTOs.Sync;
using Cdns.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;

namespace Cdns.Infrastructure.Sync;

/// <summary>
/// Writes one batch of the full-history recompute of CusDecPaymentSummary. Each row carries
/// all three totals of one raw (declarant TIN, consignee TIN) pair. sync_cus_dec_payment_summary
/// adds up the case/trailing-space variants of a pair within the call and then OVERWRITES the
/// stored totals, so every variant of a normalised pair must arrive in the same call: a variant
/// sent in a later call would replace the total instead of adding to it. The caller
/// (AsycudaSyncService.ReadPaymentSummaryBatchesAsync with PaymentSummaryBatcher) guarantees
/// this by never splitting a normalised pair across batches. Different pairs may arrive in
/// different calls.
/// </summary>
public class CusDecPaymentSummarySyncProcessor
{
    private readonly CdnsDbContext _db;
    private readonly ILogger<CusDecPaymentSummarySyncProcessor> _logger;

    public CusDecPaymentSummarySyncProcessor(CdnsDbContext db, ILogger<CusDecPaymentSummarySyncProcessor> logger)
    {
        _db = db;
        _logger = logger;
    }

    public async Task ProcessAsync(IReadOnlyList<CusDecPaymentSummarySyncRow> rows, CancellationToken cancellationToken)
    {
        if (rows.Count == 0)
        {
            return;
        }

        var now = DateTime.UtcNow;
        var json = JsonSerializer.Serialize(rows);

        var rowsParam = new NpgsqlParameter("p_rows", NpgsqlDbType.Jsonb) { Value = json };
        var nowParam = new NpgsqlParameter("p_now", NpgsqlDbType.TimestampTz) { Value = now };

        await _db.Database.ExecuteSqlRawAsync(
            "SELECT sync_cus_dec_payment_summary(@p_rows, @p_now)",
            new object[] { rowsParam, nowParam },
            cancellationToken);
    }
}