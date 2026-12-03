using Cdns.Application.DTOs.Sync;
using Cdns.Application.Interfaces;
using Microsoft.Extensions.Options;
using MySqlConnector;

namespace Cdns.Infrastructure.ExternalServices;

/// <summary>
/// Reads active users from eReg (MariaDB 5.5, customs_web_db.trade_users).
/// - Only 4 columns: the table also holds passwords (spec A1/B15).
/// - Keyset paging in id order: no rows skipped or read twice (spec B5).
/// - No date columns: eReg uses '0000-00-00' dates, which break .NET (spec B16).
/// </summary>
public sealed class MariaDbEregTradeUserSource : IEregTradeUserSource
{
    private const string Sql = @"
SELECT id, username, company, tin
FROM customs_web_db.trade_users
WHERE status = 1 AND id > @lastId
ORDER BY id
LIMIT @pageSize";

    private readonly EregSyncOptions _options;

    public MariaDbEregTradeUserSource(IOptions<EregSyncOptions> options) => _options = options.Value;

    public async Task<IReadOnlyList<EregTradeUserRow>> ReadActiveUsersAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_options.ConnectionString))
            throw new InvalidOperationException("EregSync:ConnectionString is not configured.");

        var rows = new List<EregTradeUserRow>();

        await using var connection = new MySqlConnection(_options.ConnectionString);
        await connection.OpenAsync(cancellationToken);

        long lastId = 0;
        while (true)
        {
            await using var command = new MySqlCommand(Sql, connection);
            command.Parameters.AddWithValue("@lastId", lastId);
            command.Parameters.AddWithValue("@pageSize", _options.PageSize);

            var rowsInPage = 0;
            await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
            {
                while (await reader.ReadAsync(cancellationToken))
                {
                    // id is bigint UNSIGNED in eReg; convert to long for CDNS.
                    var id = Convert.ToInt64(reader.GetValue(0));

                    rows.Add(new EregTradeUserRow
                    {
                        EregId   = id,
                        Username = reader.IsDBNull(1) ? null : reader.GetString(1),
                        Company  = reader.IsDBNull(2) ? null : reader.GetString(2),
                        Tin      = reader.IsDBNull(3) ? null : reader.GetString(3),
                    });

                    lastId = id;
                    rowsInPage++;
                }
            }

            // A short page means we reached the end.
            if (rowsInPage < _options.PageSize)
                break;
        }

        return rows;
    }
}