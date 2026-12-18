using System.Text.Json;
using Cdns.Application.DTOs.Sync;
using Cdns.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;

namespace Cdns.Infrastructure.Sync;

public class CusDecInspectStatusSyncProcessor
{
    private readonly CdnsDbContext _db;
    private readonly ILogger<CusDecInspectStatusSyncProcessor> _logger;

    public CusDecInspectStatusSyncProcessor(CdnsDbContext db, ILogger<CusDecInspectStatusSyncProcessor> logger)
    {
        _db = db;
        _logger = logger;
    }

    public async Task ProcessAsync(IReadOnlyList<CusDecInspectStatusSyncRow> rows, CancellationToken cancellationToken)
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
            "SELECT sync_cus_dec_inspect_status(@p_rows, @p_now)",
            new object[] { rowsParam, nowParam },
            cancellationToken);
    }
}