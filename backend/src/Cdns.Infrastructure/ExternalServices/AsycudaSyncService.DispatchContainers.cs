using Cdns.Application.DTOs.Sync;
using Cdns.Application.Interfaces;
using Cdns.Domain.Entities.CusdecTables;

namespace Cdns.Infrastructure.ExternalServices;

public partial class AsycudaSyncService
{
    /// <summary>
    /// Containers from the dispatch source (legacy GetDispatchContainers, WS:839-972). Written
    /// to the same table as the main source, kept apart by <see cref="CusDecContainerSources.Dispatch"/>.
    /// </summary>
    public Task<SyncExtract<CusDecContainerSyncRow>> GetChangedDispatchCusDecContainersAsync(SyncWindow window, CancellationToken cancellationToken)
    {
        // GROUP BY every selected column acts as a DISTINCT (legacy). The ORDER BY adds
        // cadt.INSTANCE_ID and cadt.CTN_NBR to legacy's ORDER BY sgs.INSTANCEID so paging is stable.
        const string query = @"
            SELECT *
            FROM (
                SELECT
                    sgs.INSTANCEID,
                    cadt.CTN_NBR AS Container_Number,
                    cadt.INSTANCE_ID AS Container_Key,
                    cadt.CTN_TYP AS Container_Type,
                    cadt.EXVESSEL AS Vessel,
                    cadt.CDN_DAT AS ArrivalTime,
                    cadt.LRY_CLN AS Location,
                    cadt.PRT_ULD AS DESTINATION,
                    cadt.CDN_NBR
                FROM AWUNADM.CUSDEC_DISPATCH_TAB cdt
                INNER JOIN AWUNADM.SAD_GENERAL_SEGMENT sgs ON cdt.SAD_COD = sgs.IDE_CUO_COD
                    AND cdt.SAD_YEA = sgs.DEC_REF_YER
                    AND cdt.SAD_SER = sgs.IDE_REG_SER
                    AND cdt.SAD_NBR = sgs.IDE_REG_NBR
                INNER JOIN AWUNADM.CARGO_DISPATCH_TAB cadt ON cadt.INSTANCE_ID = cdt.INSTANCE_ID
                WHERE EXISTS (
                    SELECT *
                    FROM awunadm.UN_ASYBRK_TRACK k
                    JOIN awunadm.UN_ASYBRK_IED e ON e.ied_id = k.ied_id
                    WHERE sgs.instanceid = e.instance_id
                        AND k.OP_DATE_TIME >= TO_DATE(:startDate, 'YYYY-MM-DD HH24:MI:SS')
                        AND k.OP_DATE_TIME <= TO_DATE(:endDate, 'YYYY-MM-DD HH24:MI:SS')
                        AND e.BINDER_ID = 'B_asysad'
                )
                GROUP BY sgs.INSTANCEID, cadt.CTN_NBR, cadt.INSTANCE_ID, cadt.CTN_TYP, cadt.EXVESSEL,
                         cadt.CDN_DAT, cadt.LRY_CLN, cadt.PRT_ULD, cadt.CDN_NBR
                ORDER BY sgs.INSTANCEID, cadt.INSTANCE_ID, cadt.CTN_NBR
            )
            OFFSET :offset ROWS FETCH NEXT :pageSize ROWS ONLY";

        return ReadAllPagesAsync<CusDecContainerSyncRow>(
            "CusDecContainer (dispatch)", query, pageSize: 1000, keyColumn: "INSTANCEID",
            reader => [new CusDecContainerSyncRow
            {
                CusDecExternalSystemNumber = Convert.ToInt64(reader["INSTANCEID"]),
                Source = CusDecContainerSources.Dispatch,
                // container_key is int. A dispatch INSTANCE_ID too large for int throws
                // OverflowException here and the row goes to the skipped path (as in legacy).
                ContainerKey = Convert.ToInt32(reader["Container_Key"]),
                Container = GetString(reader, "Container_Number"),
                Type = GetString(reader, "Container_Type"),
                Vessel = GetString(reader, "Vessel"),
                Location = GetString(reader, "Location"),
                CurrentStatus = GetString(reader, "DESTINATION"),
                // Oracle DATE is Colombo local time; arrival_date is timestamptz.
                ArrivalDate = SriLankaTime.FromColomboToUtc(GetNullableDateTime(reader, "ArrivalTime")),
                ContainerPassNumber = GetNullableInt(reader, "CDN_NBR") ?? 0,
                GlobalIdentity = Guid.NewGuid(),
            }],
            window, cancellationToken);
    }
}
