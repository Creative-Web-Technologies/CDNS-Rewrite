using Cdns.Application.DTOs.Sync;
using Cdns.Application.Interfaces;

namespace Cdns.Infrastructure.ExternalServices;

public partial class AsycudaSyncService
{
    /// <summary>
    /// Paid tax lines (legacy GetCusDecTaxes, WS:1957-2062).
    /// </summary>
    public Task<SyncExtract<CusDecTaxSyncRow>> GetChangedCusDecTaxesAsync(SyncWindow window, CancellationToken cancellationToken)
    {
        // The ORDER BY adds KEY_ITM_NBR and KEY_TAX_RNK to legacy's ORDER BY sgs.INSTANCEID so
        // paging is stable. Unlike legacy (no per-row try/catch), a row that fails to map goes
        // to the skipped path.
        const string query = @"
            SELECT *
            FROM (
                SELECT sgs.INSTANCEID, st.TAX_LIN_COD, st.TAX_LIN_AMT, st.KEY_ITM_NBR, st.KEY_TAX_RNK
                FROM awunadm.SAD_GENERAL_SEGMENT sgs
                INNER JOIN awunadm.SAD_TAX st ON sgs.INSTANCEID = st.INSTANCEID
                WHERE st.TAX_LIN_MOP = '1' AND st.TAX_LIN_AMT > 0 AND EXISTS (
                    SELECT 1
                    FROM awunadm.UN_ASYBRK_TRACK k
                    JOIN awunadm.UN_ASYBRK_IED e ON e.ied_id = k.ied_id
                    WHERE sgs.instanceid = e.instance_id
                      AND k.OP_DATE_TIME >= TO_DATE(:startDate, 'YYYY-MM-DD HH24:MI:SS')
                      AND k.OP_DATE_TIME <= TO_DATE(:endDate, 'YYYY-MM-DD HH24:MI:SS')
                      AND e.BINDER_ID = 'B_asysad'
                )
                ORDER BY sgs.INSTANCEID, st.KEY_ITM_NBR, st.KEY_TAX_RNK
            )
            OFFSET :offset ROWS FETCH NEXT :pageSize ROWS ONLY";

        return ReadAllPagesAsync<CusDecTaxSyncRow>(
            "CusDecTax", query, pageSize: 3000, keyColumn: "INSTANCEID",
            reader => [new CusDecTaxSyncRow
            {
                CusDecExternalSystemNumber = Convert.ToInt64(reader["INSTANCEID"]),
                ItemNumber = Convert.ToInt32(reader["KEY_ITM_NBR"]),
                TaxRank = Convert.ToInt32(reader["KEY_TAX_RNK"]),
                TaxAmount = GetNullableDecimal(reader, "TAX_LIN_AMT") ?? 0,
                TaxCode = GetString(reader, "TAX_LIN_COD"),
            }],
            window, cancellationToken);
    }
}
