using System.Globalization;
using Cdns.Application.DTOs.Sync;
using Cdns.Application.Interfaces;
using Oracle.ManagedDataAccess.Client;

namespace Cdns.Infrastructure.ExternalServices;

public partial class AsycudaSyncService
{
    /// <summary>
    /// Declaration workflow status history (legacy GetCusDecStatus, WS:1398-1510).
    /// </summary>
    public Task<SyncExtract<CusDecStatusSyncRow>> GetChangedCusDecStatusesAsync(SyncWindow window, CancellationToken cancellationToken)
    {
        // Windowed directly on the track row (not through EXISTS), as in legacy. The ORDER BY adds
        // IED_ID and DOC_VER to legacy's ORDER BY sgs.INSTANCEID so paging is stable.
        const string query = @"
            SELECT *
            FROM (
                SELECT
                    sgs.INSTANCEID,
                    uat.STATUS AS Status,
                    uat.OP_DATE_TIME,
                    uat.CLOSED_DATE_TIME,
                    uat.OP_NAME,
                    uat.IED_ID,
                    uat.DOC_VER
                FROM AWUNADM.UN_ASYBRK_TRACK uat
                INNER JOIN AWUNADM.UN_ASYBRK_IED uai ON uai.IED_ID = uat.IED_ID
                INNER JOIN AWUNADM.SAD_GENERAL_SEGMENT sgs ON sgs.INSTANCEID = uai.INSTANCE_ID
                WHERE uat.OP_DATE_TIME BETWEEN TO_DATE(:startDate, 'YYYY-MM-DD HH24:MI:SS')
                                          AND TO_DATE(:endDate, 'YYYY-MM-DD HH24:MI:SS')
                  AND uai.BINDER_ID = 'B_asysad'
                ORDER BY sgs.INSTANCEID, uat.IED_ID, uat.DOC_VER
            )
            OFFSET :offset ROWS FETCH NEXT :pageSize ROWS ONLY";

        return ReadAllPagesAsync<CusDecStatusSyncRow>(
            "CusDecStatus", query, pageSize: 3000, keyColumn: "INSTANCEID",
            reader => [new CusDecStatusSyncRow
            {
                CusDecExternalSystemNumber = Convert.ToInt64(reader["INSTANCEID"]),
                Status = GetString(reader, "Status"),
                Description = GetString(reader, "OP_NAME"),
                // Oracle DATE is Colombo local time; status_date_time is timestamptz.
                StatusDateTime = SriLankaTime.FromColomboToUtc(GetNullableDateTime(reader, "CLOSED_DATE_TIME")),
                ExternalSystemNumber = Convert.ToInt64(reader["IED_ID"]),
                CusDecStatusNumber = Convert.ToInt32(reader["DOC_VER"]),
                TableName = "UN_ASYBRK_TRACK",
            }],
            window, cancellationToken);
    }

    /// <summary>
    /// Exit notes (legacy GetCusDecExitStatus, WS:1513-1653), written as CusDecStatus rows with
    /// Status "Exit". Processed by the same CusDecStatusSyncProcessor as the status history.
    /// </summary>
    public Task<SyncExtract<CusDecStatusSyncRow>> GetChangedCusDecExitNotesAsync(SyncWindow window, CancellationToken cancellationToken)
    {
        // The window is the declaration's track OP_DATE_TIME (through EXISTS), not the exit
        // note's own date, as in legacy. The ORDER BY adds endgs.INSTANCE_ID to legacy's
        // ORDER BY g.INSTANCEID so paging is stable.
        const string query = @"
            SELECT *
            FROM (
                SELECT
                    g.INSTANCEID AS Instance_ID,
                    endgs.INSTANCE_ID AS Exit_Id,
                    endgs.VAL_DAT,
                    endgs.VAL_TIM
                FROM awunadm.sad_general_Segment g
                INNER JOIN AWUNADM.EXIT_NOTE_DETAIL_GENERAL_SEG endgs
                    ON endgs.IDE_CUO_COD = g.IDE_CUO_COD
                    AND endgs.SAD_YER = g.DEC_REF_YER
                    AND endgs.SAD_SER = g.IDE_REG_SER
                    AND endgs.SAD_NBR = g.IDE_REG_NBR
                WHERE EXISTS (
                    SELECT *
                    FROM awunadm.UN_ASYBRK_TRACK k
                    JOIN awunadm.UN_ASYBRK_IED e ON e.ied_id = k.ied_id
                    WHERE
                        g.instanceid = e.instance_id AND
                        k.OP_DATE_TIME BETWEEN TO_DATE(:startDate, 'YYYY-MM-DD HH24:MI:SS')
                                           AND TO_DATE(:endDate, 'YYYY-MM-DD HH24:MI:SS') AND
                        e.BINDER_ID = 'B_asysad'
                )
                ORDER BY g.INSTANCEID, endgs.INSTANCE_ID
            )
            OFFSET :offset ROWS FETCH NEXT :pageSize ROWS ONLY";

        return ReadAllPagesAsync<CusDecStatusSyncRow>(
            "CusDecStatus (exit notes)", query, pageSize: 3000, keyColumn: "Instance_ID",
            reader =>
            {
                var datePart = GetNullableDateTime(reader, "VAL_DAT");
                var timePart = GetNullableDateTimeLikeLegacy(reader, "VAL_TIM");

                // Legacy (WS:1582-1613): the date from VAL_DAT plus hour and minute from VAL_TIM,
                // seconds dropped, and only when both are present.
                DateTime? statusDateTime = null;
                if (datePart is not null && timePart is not null)
                {
                    var d = datePart.Value;
                    var t = timePart.Value;
                    statusDateTime = SriLankaTime.FromColomboToUtc(
                        new DateTime(d.Year, d.Month, d.Day, t.Hour, t.Minute, 0));
                }

                return [new CusDecStatusSyncRow
                {
                    CusDecExternalSystemNumber = Convert.ToInt64(reader["Instance_ID"]),
                    Status = "Exit",
                    Description = "Exit",
                    StatusDateTime = statusDateTime,
                    ExternalSystemNumber = Convert.ToInt64(reader["Exit_Id"]),
                    CusDecStatusNumber = 0,
                    TableName = "EXIT_NOTE_DETAIL_GENERAL_SEG",
                }];
            },
            window, cancellationToken);
    }

    /// <summary>
    /// Inspection-act statuses (legacy GetCusDecInspectStatus, WS:1712-1898). Each Oracle row
    /// yields zero to four rows (WS:1787-1861).
    /// </summary>
    public Task<SyncExtract<CusDecInspectStatusSyncRow>> GetChangedCusDecInspectStatusesAsync(SyncWindow window, CancellationToken cancellationToken)
    {
        // LEFT JOIN to INS_FRD_TAB gives one Oracle row per finding, so the Appraised, Satisfied
        // and detention rows repeat across those Oracle rows with the same key. No C# dedup: the
        // SQL function keeps the last one. The ORDER BY adds iat.INSTANCE_ID and ift.KEY_FRD_NBR to
        // legacy's ORDER BY sgs.INSTANCEID so paging is stable.
        // DIS_REL, DIS_NA2 and DIS_RDT are selected but unused, as in legacy.
        const string query = @"
            SELECT *
            FROM (
                SELECT
                    sgs.INSTANCEID,
                    iat.INSTANCE_ID AS INSP_ACT_TAB_ID,
                    iat.DIS_DTN,
                    iat.DIS_NAM,
                    iat.DIS_DDT,
                    iat.DIS_REL,
                    iat.DIS_NA2,
                    iat.DIS_RDT,
                    iat.APR,
                    iat.STF,
                    ift.FRD_TYP AS Status,
                    ift.FRD_VAL,
                    ift.FRD_RMK AS Description
                FROM AWUNADM.INSP_ACT_TAB iat
                INNER JOIN AWUNADM.SAD_GENERAL_SEGMENT sgs ON sgs.INSTANCEID = iat.SAD_SID
                LEFT JOIN AWUNADM.INS_FRD_TAB ift ON ift.INSTANCE_ID = iat.INSTANCE_ID
                WHERE
                    EXISTS (
                        SELECT *
                        FROM awunadm.UN_ASYBRK_TRACK k
                        JOIN awunadm.UN_ASYBRK_IED e ON e.ied_id = k.ied_id
                        WHERE
                            sgs.instanceid = e.instance_id AND
                            k.OP_DATE_TIME >= TO_DATE(:startDate, 'YYYY-MM-DD HH24:MI:SS') AND
                            k.OP_DATE_TIME <= TO_DATE(:endDate, 'YYYY-MM-DD HH24:MI:SS') AND
                            e.BINDER_ID = 'B_asysad'
                    )
                ORDER BY sgs.INSTANCEID, iat.INSTANCE_ID, ift.KEY_FRD_NBR
            )
            OFFSET :offset ROWS FETCH NEXT :pageSize ROWS ONLY";

        return ReadAllPagesAsync<CusDecInspectStatusSyncRow>(
            "CusDecInspectStatus", query, pageSize: 3000, keyColumn: "INSTANCEID",
            reader =>
            {
                var instanceId = Convert.ToInt64(reader["INSTANCEID"]);
                var inspActTabId = Convert.ToInt64(reader["INSP_ACT_TAB_ID"]);
                // Decided: NULL DIS_DDT stays NULL. Legacy used DateTime.Now, which moved the
                // value on every run.
                var statusDateTime = SriLankaTime.FromColomboToUtc(GetNullableDateTime(reader, "DIS_DDT"));

                CusDecInspectStatusSyncRow NewRow(string status, string? description) => new()
                {
                    CusDecExternalSystemNumber = instanceId,
                    ExternalSystemNumber = inspActTabId,
                    TableName = "INSP_ACT_TAB",
                    Status = status,
                    Description = description,
                    StatusDateTime = statusDateTime,
                    CusDecStatusNumber = 0, // legacy sets 0 for all four
                };

                var rows = new List<CusDecInspectStatusSyncRow>(4);

                // GetText: legacy compared row["APR"]?.ToString() to "1", which works whether the
                // flag is stored as text or as a number.
                if (GetText(reader, "APR") == "1")
                {
                    rows.Add(NewRow("Appraised", "CusDec Appraised"));
                }

                if (GetText(reader, "STF") == "1")
                {
                    rows.Add(NewRow("Satisfied", "CusDec Satisfied"));
                }

                var detention = GetString(reader, "DIS_DTN");
                if (!string.IsNullOrEmpty(detention))
                {
                    rows.Add(NewRow(detention == "RTF" ? "Consignment Detained" : detention, GetString(reader, "DIS_NAM")));
                }

                var finding = GetString(reader, "Status");
                if (!string.IsNullOrEmpty(finding))
                {
                    var description = GetString(reader, "Description");
                    var findingValue = GetNullableDecimal(reader, "FRD_VAL");
                    if (findingValue is not null)
                    {
                        description += " " + findingValue.Value.ToString("N2", CultureInfo.InvariantCulture);
                    }

                    rows.Add(NewRow(finding, description));
                }

                return rows;
            },
            window, cancellationToken);
    }

    /// <summary>
    /// Reads a column the way legacy's <c>Convert.ToDateTime(row["X"])</c> did: an Oracle DATE as
    /// is, or text such as "14:35" parsed as a date/time. Throws (so the row is skipped) when the
    /// value is neither. Used for VAL_TIM, whose Oracle type has not been confirmed.
    /// </summary>
    private static DateTime? GetNullableDateTimeLikeLegacy(OracleDataReader reader, string column)
    {
        var ordinal = reader.GetOrdinal(column);
        if (reader.IsDBNull(ordinal))
        {
            return null;
        }

        var value = reader.GetValue(ordinal);
        return value is DateTime dateTime
            ? dateTime
            : Convert.ToDateTime(value, CultureInfo.InvariantCulture);
    }
}
