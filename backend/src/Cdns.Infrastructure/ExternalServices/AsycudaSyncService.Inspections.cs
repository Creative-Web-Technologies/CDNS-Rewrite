using Cdns.Application.DTOs.Sync;
using Cdns.Application.Interfaces;

namespace Cdns.Infrastructure.ExternalServices;

public partial class AsycudaSyncService
{
    /// <summary>
    /// Inspection findings (legacy GetCusDecInspection, WS:2121-2239).
    /// </summary>
    public Task<SyncExtract<CusDecInspectionSyncRow>> GetChangedCusDecInspectionsAsync(SyncWindow window, CancellationToken cancellationToken)
    {
        // FRD_NFR NOT IN (...) is kept exactly for legacy parity; under SQL three-valued logic it
        // also drops rows whose FRD_NFR is NULL. The ORDER BY adds iat.INSTANCE_ID and
        // ift.KEY_FRD_NBR to legacy's ORDER BY sgs.INSTANCEID so paging is stable. Unlike legacy
        // (no per-row try/catch), a row that fails to map goes to the skipped path.
        const string query = @"
            SELECT *
            FROM (
                SELECT
                    sgs.INSTANCEID,
                    iat.INSTANCE_ID AS INSP_ACT_TAB_ID,
                    ift.KEY_FRD_NBR,
                    ift.FRD_TYP,
                    ift.FRD_VAL,
                    ift.FRD_RMK,
                    ift.FRD_NFR,
                    ift.FRD_UNI,
                    ift.FRD_UBR
                FROM AWUNADM.INSP_ACT_TAB iat
                INNER JOIN AWUNADM.SAD_GENERAL_SEGMENT sgs ON sgs.INSTANCEID = iat.SAD_SID
                INNER JOIN AWUNADM.INS_FRD_TAB ift ON ift.INSTANCE_ID = iat.INSTANCE_ID
                WHERE
                    ift.FRD_NFR NOT IN ('PCA-NOF', 'GEN-NOF') AND
                    EXISTS (
                        SELECT 1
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

        return ReadAllPagesAsync<CusDecInspectionSyncRow>(
            "CusDecInspection", query, pageSize: 3000, keyColumn: "INSTANCEID",
            reader => [new CusDecInspectionSyncRow
            {
                CusDecExternalSystemNumber = Convert.ToInt64(reader["INSTANCEID"]),
                InspectionInstanceId = Convert.ToInt64(reader["INSP_ACT_TAB_ID"]),
                KeyFrdNumber = Convert.ToInt32(reader["KEY_FRD_NBR"]),
                IssueCode = GetString(reader, "FRD_TYP"),
                Description = GetString(reader, "FRD_RMK"),
                // Legacy parity: NULL FRD_VAL becomes 0 (CusDecInspection.Value is non-nullable).
                Value = GetNullableDecimal(reader, "FRD_VAL") ?? 0,
                FrdNfr = GetString(reader, "FRD_NFR"),
                FrdUbr = GetString(reader, "FRD_UBR"),
                FrdUni = GetString(reader, "FRD_UNI"),
            }],
            window, cancellationToken);
    }

    /// <summary>
    /// Inspection section tabs (legacy GetCusDecInspectionSection, WS:2299-2402).
    /// </summary>
    public Task<SyncExtract<CusDecInspectionSectionTabSyncRow>> GetChangedCusDecInspectionSectionTabsAsync(SyncWindow window, CancellationToken cancellationToken)
    {
        // The window column here is INS_SEC_TAB.SEC_DAT, not a track table's OP_DATE_TIME (legacy;
        // the only step that does this). SEC_DAT is Colombo local time like OP_DATE_TIME, so the
        // same Colombo window text applies. The ORDER BY adds iat.INSTANCE_ID and ist.KEY_SEC_NBR
        // to legacy's ORDER BY sgs.INSTANCEID so paging is stable. Unlike legacy (no per-row
        // try/catch), a row that fails to map goes to the skipped path.
        const string query = @"
            SELECT *
            FROM (
                SELECT
                    sgs.INSTANCEID,
                    iat.INSTANCE_ID AS INSP_ACT_TAB_ID,
                    ist.KEY_SEC_NBR,
                    ist.SEC_NAM,
                    ist.SEC_DAT
                FROM AWUNADM.INSP_ACT_TAB iat
                INNER JOIN AWUNADM.SAD_GENERAL_SEGMENT sgs ON sgs.INSTANCEID = iat.SAD_SID
                INNER JOIN AWUNADM.INS_SEC_TAB ist ON ist.INSTANCE_ID = iat.INSTANCE_ID
                WHERE
                    ist.SEC_DAT >= TO_DATE(:startDate, 'YYYY-MM-DD HH24:MI:SS') AND
                    ist.SEC_DAT <= TO_DATE(:endDate, 'YYYY-MM-DD HH24:MI:SS')
                ORDER BY sgs.INSTANCEID, iat.INSTANCE_ID, ist.KEY_SEC_NBR
            )
            OFFSET :offset ROWS FETCH NEXT :pageSize ROWS ONLY";

        return ReadAllPagesAsync<CusDecInspectionSectionTabSyncRow>(
            "CusDecInspectionSectionTab", query, pageSize: 1000, keyColumn: "INSTANCEID",
            reader => [new CusDecInspectionSectionTabSyncRow
            {
                CusDecExternalSystemNumber = Convert.ToInt64(reader["INSTANCEID"]),
                InsTabExternalSystemNumber = Convert.ToInt64(reader["INSP_ACT_TAB_ID"]),
                KeySecNumber = Convert.ToInt32(reader["KEY_SEC_NBR"]),
                SectionName = GetString(reader, "SEC_NAM"),
                // Oracle DATE is Colombo local time.
                SectionDate = SriLankaTime.FromColomboToUtc(GetNullableDateTime(reader, "SEC_DAT")),
            }],
            window, cancellationToken);
    }
}
