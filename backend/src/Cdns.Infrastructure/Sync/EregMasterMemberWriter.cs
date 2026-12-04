using System.Data;
using System.Text.Json;
using Cdns.Application.DTOs.Sync;
using Cdns.Application.Sync;
using Cdns.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;

namespace Cdns.Infrastructure.Sync;

/// <summary>
/// Sends all VALID eReg rows to sync_ereg_master_members in one call.
/// Uses the DbContext's connection, so if the caller has started a transaction
/// (the sync service will, in Step 6) this call runs inside it.
/// </summary>
public class EregMasterMemberWriter
{
    private readonly CdnsDbContext _db;

    public EregMasterMemberWriter(CdnsDbContext db)
    {
        _db = db;
    }

    public async Task<EregMasterMemberWriteResult> WriteAsync(
        IReadOnlyList<NormalizedEregRow> rows,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        // timestamptz needs UTC, otherwise dates shift (same bug we fixed in ASYCUDA).
        if (nowUtc.Kind != DateTimeKind.Utc)
            throw new ArgumentException("nowUtc must be UTC.", nameof(nowUtc));

        // Only valid rows go to the database. Skipped/rejected rows are counted in C# (Step 6).
        // Property names must match the JSON keys the SQL function reads.
        var payload = rows
            .Where(r => r.Status == EregRowStatus.Valid)
            .Select(r => new { r.EregId, r.Email, r.CompanyName, r.TinKey, r.TinRaw })
            .ToList();

        var json = JsonSerializer.Serialize(payload);

        var connection = (NpgsqlConnection)_db.Database.GetDbConnection();
        var openedHere = false;
        if (connection.State != ConnectionState.Open)
        {
            await _db.Database.OpenConnectionAsync(cancellationToken);
            openedHere = true;
        }

        try
        {
            await using var command = new NpgsqlCommand(
                "SELECT * FROM sync_ereg_master_members(@p_rows, @p_now)", connection);

            command.Transaction = (NpgsqlTransaction?)_db.Database.CurrentTransaction?.GetDbTransaction();
            command.CommandTimeout = 300; // first full run (~80k rows) can take a while

            command.Parameters.Add(new NpgsqlParameter("p_rows", NpgsqlDbType.Jsonb) { Value = json });
            command.Parameters.Add(new NpgsqlParameter("p_now", NpgsqlDbType.TimestampTz) { Value = nowUtc });

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
                throw new InvalidOperationException("sync_ereg_master_members returned no row.");

            return new EregMasterMemberWriteResult(
                CompaniesInserted:      reader.GetInt32(0),
                CompaniesUpdated:       reader.GetInt32(1),
                MembersInserted:        reader.GetInt32(2),
                MemberUsersInserted:    reader.GetInt32(3),
                MappingsInserted:       reader.GetInt32(4),
                ExistingMembersSkipped: reader.GetInt32(5),
                CompaniesNotInEreg:     reader.GetInt32(6));
        }
        finally
        {
            if (openedHere)
                await _db.Database.CloseConnectionAsync();
        }
    }
}