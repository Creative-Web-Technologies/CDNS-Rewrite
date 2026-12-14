using System.Text.Json;
using Cdns.Application.DTOs.Sync;
using Cdns.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System.Data;
using Microsoft.Data.SqlClient;

namespace Cdns.Infrastructure.Sync;

public class CusDecInspectionSectionTabSyncProcessor
{
    private readonly CdnsDbContext _db;
    private readonly ILogger<CusDecInspectionSectionTabSyncProcessor> _logger;

    public CusDecInspectionSectionTabSyncProcessor(CdnsDbContext db, ILogger<CusDecInspectionSectionTabSyncProcessor> logger)
    {
        _db = db;
        _logger = logger;
    }

    public async Task ProcessAsync(IReadOnlyList<CusDecInspectionSectionTabSyncRow> rows, CancellationToken cancellationToken)
    {
        if (rows.Count == 0)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var json = JsonSerializer.Serialize(rows);

        var rowsParam = new SqlParameter("@p_rows", SqlDbType.NVarChar, -1) { Value = json };
        var nowParam = new SqlParameter("@p_now", SqlDbType.DateTimeOffset) { Value = now };

        await _db.Database.ExecuteSqlRawAsync(
            "EXEC dbo.sync_cus_dec_inspection_section_tab @p_rows, @p_now",
            new object[] { rowsParam, nowParam },
            cancellationToken);
    }
}