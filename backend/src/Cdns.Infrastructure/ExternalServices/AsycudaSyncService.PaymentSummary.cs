using System.Runtime.CompilerServices;
using Cdns.Application.DTOs.Sync;
using Oracle.ManagedDataAccess.Client;

namespace Cdns.Infrastructure.ExternalServices;

public partial class AsycudaSyncService
{
    // 15 minutes: the query aggregates the whole of SAD_GENERAL_SEGMENT (plus SAD_TAX and the
    // inspection findings) with no date window.
    private const int PaymentSummaryCommandTimeoutSeconds = 900;

    /// <summary>
    /// Full-history CIF, tax-paid and inspection-recovery totals per (declarant TIN, consignee TIN),
    /// read in one pass and streamed in batches. Replaces legacy AsycudaHourSync's three separate
    /// aggregates (GetCusDecCifDetails, GetCusDecTaxPaidDetails,
    /// GetCusDecInspectionRecoveriesDetails), which had no ORDER BY and re-ran the whole
    /// aggregate for every OFFSET page.
    /// </summary>
    /// <remarks>
    /// Batches never split a run of rows with the same normalised TIN pair (see
    /// <see cref="PaymentSummaryBatcher"/>). A row that fails to map fails the whole read: there
    /// is no window to retry, so a silently skipped pair would just be missing.
    /// </remarks>
    public async IAsyncEnumerable<IReadOnlyList<CusDecPaymentSummarySyncRow>> ReadPaymentSummaryBatchesAsync(
        int batchSize, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // The three legacy aggregates, merged with UNION ALL and re-grouped by the same TIN pair.
        // NVL on every outer SUM: legacy crashed when a SUM was NULL (Convert.ToDecimal("")).
        // ROUND(.., 2): the target columns are numeric(28,2) anyway, and an unrounded SUM with
        // more than ~28 significant digits would make OracleDataReader.GetDecimal overflow.
        // The ORDER BY puts every case/trailing-space variant of one pair next to each other,
        // which the batching relies on. NLSSORT(.., 'NLS_SORT=BINARY') forces a byte-wise order
        // whatever the session's NLS_SORT is: a linguistic sort (e.g. *_CI, or one that ignores
        // punctuation) can rank two different normalised pairs as equal and interleave them.
        // The raw columns make the order fully deterministic.
        const string query = @"
            SELECT DEC_COD, CMP_CODE,
                   ROUND(NVL(SUM(TOTAL_CIF), 0), 2) AS TOTAL_CIF,
                   ROUND(NVL(SUM(TAX), 0), 2) AS TAX,
                   ROUND(NVL(SUM(RECOV), 0), 2) AS RECOV
            FROM (
              SELECT sgs.DEC_COD,
                     CASE WHEN sgs.IDE_TYP_SAD = 'EX' THEN sgs.CMP_EXP_COD WHEN sgs.IDE_TYP_SAD = 'IM' THEN sgs.CMP_CON_COD END AS CMP_CODE,
                     SUM(sgs.VGS_CIF) AS TOTAL_CIF, 0 AS TAX, 0 AS RECOV
              FROM AWUNADM.SAD_GENERAL_SEGMENT sgs
              GROUP BY sgs.DEC_COD, CASE WHEN sgs.IDE_TYP_SAD = 'EX' THEN sgs.CMP_EXP_COD WHEN sgs.IDE_TYP_SAD = 'IM' THEN sgs.CMP_CON_COD END
              UNION ALL
              SELECT sgs.DEC_COD,
                     CASE WHEN sgs.IDE_TYP_SAD = 'EX' THEN sgs.CMP_EXP_COD WHEN sgs.IDE_TYP_SAD = 'IM' THEN sgs.CMP_CON_COD END AS CMP_CODE,
                     0, SUM(st.TAX_LIN_AMT), 0
              FROM AWUNADM.SAD_GENERAL_SEGMENT sgs
              INNER JOIN AWUNADM.SAD_TAX st ON st.INSTANCEID = sgs.INSTANCEID
              WHERE st.TAX_LIN_MOP = '1'
              GROUP BY sgs.DEC_COD, CASE WHEN sgs.IDE_TYP_SAD = 'EX' THEN sgs.CMP_EXP_COD WHEN sgs.IDE_TYP_SAD = 'IM' THEN sgs.CMP_CON_COD END
              UNION ALL
              SELECT sgs.DEC_COD,
                     CASE WHEN sgs.IDE_TYP_SAD = 'EX' THEN sgs.CMP_EXP_COD WHEN sgs.IDE_TYP_SAD = 'IM' THEN sgs.CMP_CON_COD END AS CMP_CODE,
                     0, 0, SUM(ift.FRD_VAL)
              FROM AWUNADM.SAD_GENERAL_SEGMENT sgs
              INNER JOIN AWUNADM.INSP_ACT_TAB iat ON iat.SAD_SID = sgs.INSTANCEID
              INNER JOIN AWUNADM.INS_FRD_TAB ift ON ift.INSTANCE_ID = iat.INSTANCE_ID
              GROUP BY sgs.DEC_COD, CASE WHEN sgs.IDE_TYP_SAD = 'EX' THEN sgs.CMP_EXP_COD WHEN sgs.IDE_TYP_SAD = 'IM' THEN sgs.CMP_CON_COD END
            )
            GROUP BY DEC_COD, CMP_CODE
            ORDER BY NLSSORT(UPPER(RTRIM(DEC_COD)), 'NLS_SORT=BINARY'),
                     NLSSORT(UPPER(RTRIM(CMP_CODE)), 'NLS_SORT=BINARY'),
                     DEC_COD, CMP_CODE";

        var batcher = new PaymentSummaryBatcher(batchSize);

        await using var connection = new OracleConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = new OracleCommand(query, connection);
        command.CommandTimeout = PaymentSummaryCommandTimeoutSeconds;

        await using var reader = (OracleDataReader)await command.ExecuteReaderAsync(cancellationToken);

        var rowNumber = 0;
        while (await reader.ReadAsync(cancellationToken))
        {
            rowNumber++;

            CusDecPaymentSummarySyncRow row;
            try
            {
                row = new CusDecPaymentSummarySyncRow
                {
                    // TINs are passed through untouched (no trim, no truncation): the SQL
                    // function normalises them, and NULL becomes '' there.
                    DeclarantTinNumber = GetString(reader, "DEC_COD"),
                    ConsigneeTinNumber = GetString(reader, "CMP_CODE"),
                    // NVL in the query means these are never NULL.
                    TotalCif = reader.GetDecimal(reader.GetOrdinal("TOTAL_CIF")),
                    TotalTaxPaid = reader.GetDecimal(reader.GetOrdinal("TAX")),
                    InspectionRecoveries = reader.GetDecimal(reader.GetOrdinal("RECOV")),
                };
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    $"PaymentSummary row {rowNumber} from Oracle failed to map; the whole read is abandoned. " +
                    $"DEC_COD: {TryReadText(reader, "DEC_COD")}, CMP_CODE: {TryReadText(reader, "CMP_CODE")}",
                    ex);
            }

            var completed = batcher.Add(row);
            if (completed is not null)
            {
                yield return completed;
            }
        }

        var last = batcher.Flush();
        if (last is not null)
        {
            yield return last;
        }
    }

    // For the error message only: the column itself may be what failed, so never throw here.
    private static string TryReadText(OracleDataReader reader, string column)
    {
        try
        {
            return GetText(reader, column) ?? "(null)";
        }
        catch (Exception)
        {
            return "(unreadable)";
        }
    }
}
