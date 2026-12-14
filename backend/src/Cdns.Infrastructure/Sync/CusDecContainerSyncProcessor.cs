using System.Text.Json;
using Cdns.Application.DTOs.Sync;
using Cdns.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System.Data;
using Microsoft.Data.SqlClient;

namespace Cdns.Infrastructure.Sync;

public class CusDecContainerSyncProcessor
{
    private readonly CdnsDbContext _db;
    private readonly ILogger<CusDecContainerSyncProcessor> _logger;

    public CusDecContainerSyncProcessor(CdnsDbContext db, ILogger<CusDecContainerSyncProcessor> logger)
    {
        _db = db;
        _logger = logger;
    }

    public async Task ProcessAsync(IReadOnlyList<CusDecContainerSyncRow> rows, CancellationToken cancellationToken)
    {
        if (rows.Count == 0)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow; // last_sync_date is timestamptz, same as CusDecItem
        var json = JsonSerializer.Serialize(rows);

        var rowsParam = new SqlParameter("@p_rows", SqlDbType.NVarChar, -1) { Value = json };
        var nowParam = new SqlParameter("@p_now", SqlDbType.DateTimeOffset) { Value = now };

        await _db.Database.ExecuteSqlRawAsync(
            "EXEC dbo.sync_cus_dec_container @p_rows, @p_now",
            new object[] { rowsParam, nowParam },
            cancellationToken);
    }
}