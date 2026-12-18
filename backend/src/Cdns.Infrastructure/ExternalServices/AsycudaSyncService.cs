using Cdns.Domain.Entities.CusdecTables;
using Cdns.Application.DTOs.Sync;
using Cdns.Application.Interfaces;
using Cdns.Infrastructure.Sync;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Oracle.ManagedDataAccess.Client;

namespace Cdns.Infrastructure.ExternalServices;

// Split into partial files by table group: AsycudaSyncService.DispatchContainers.cs,
// .Statuses.cs, .Tax.cs and .Inspections.cs hold the later extraction steps.
public partial class AsycudaSyncService : IAsycudaSyncService
{
    private readonly string _connectionString;
    private readonly ILogger<AsycudaSyncService> _logger;
    private readonly int _commandTimeoutSeconds;

    /// <summary>Default for <c>Sync:OracleCommandTimeoutSeconds</c> (slowest real step is ~190s).</summary>
    public const int DefaultCommandTimeoutSeconds = 600;
    public const string CommandTimeoutConfigKey = "Sync:OracleCommandTimeoutSeconds";

    public AsycudaSyncService(IConfiguration configuration, ILogger<AsycudaSyncService> logger)
    {
        _connectionString = configuration.GetConnectionString("AsycudaDb")
            ?? throw new InvalidOperationException("Missing 'AsycudaDb' connection string.");
        _logger = logger;

        // Read here (not via SyncOptions, which lives in the Worker project) so the service,
        // --smoke and --backfill all get the same value from the same configuration.
        var timeoutText = configuration[CommandTimeoutConfigKey];
        if (string.IsNullOrWhiteSpace(timeoutText))
        {
            _commandTimeoutSeconds = DefaultCommandTimeoutSeconds;
        }
        else if (!int.TryParse(timeoutText, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out _commandTimeoutSeconds)
                 || _commandTimeoutSeconds <= 0)
        {
            throw new InvalidOperationException($"'{CommandTimeoutConfigKey}' must be a positive whole number of seconds.");
        }
    }

    public async Task<SyncExtract<CusDecSyncRow>> GetChangedCusDecsAsync(SyncWindow window, CancellationToken cancellationToken)
    {
        var results = new List<CusDecSyncRow>();
        var skipped = new SkippedRows();
        const int pageSize = 3000;
        var pageNumber = 1;

        await using var connection = new OracleConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        var hasMore = true;
        try
        {
            while (hasMore)
            {
                var offset = (pageNumber - 1) * pageSize;

                const string query = @"
                    SELECT *
                    FROM (
                        SELECT
                            g.INSTANCEID AS Instance_ID,
                            (IDE_CUO_COD ||'-' ||IDE_REG_SER||'-' || g.IDE_REG_NBR||'-'||DEC_REF_YER) AS CusDec_Number,
                            DEC_COD AS Declarent_TIN,
                            CAST(REPLACE(REPLACE(g.DEC_NAM, CHR(10), ' '), CHR(13), ' ') AS VARCHAR2(100)) AS Declarant_Name,
                            CMP_CON_COD AS Consignee_TIN,
                            CAST(REPLACE(REPLACE(g.CMP_CON_NAM, CHR(10), ' '), CHR(13), ' ') AS VARCHAR2(100)) AS Consignee_Name,
                            CMP_EXP_COD AS Exporter_TIN,
                            CAST(REPLACE(REPLACE(g.CMP_EXP_NAM, CHR(10), ' '), CHR(13), ' ') AS VARCHAR2(100)) AS Exporter_Name,
                            DEC_REF_YER AS Reg_Year,
                            IDE_CUO_COD AS Office_Code,
                            IDE_REG_SER AS Ser,
                            IDE_REG_NBR AS Reg_No,
                            IDE_REG_DAT AS Reg_Date,
                            IDE_RCP_DAT AS Rcp_Date,
                            RLO_DAT AS Release_Date,
                            IDE_TYP_SAD AS Sad_Type,
                            FIN_TOP_COD AS Terms_of_Payment,
                            TPT_LOP_COD AS Load_Port,
                            TPT_TOD_COD AS INCOTERM,
                            g.PTY_COL_DSC AS channel,
                            g.WHS_COD AS Warehouse_Code,
                            COALESCE(GEN_CAP, '0') AS Container_Count,
                            COALESCE(GEN_CTY_TRD, 'XX') AS Trade_Cty,
                            COALESCE(g.GEN_CTY_EPT_COD, 'XX') AS Export_Cty,
                            COALESCE(g.GEN_CTY_DES_COD, 'XX') AS Destination_Cty,
                            g.GEN_CTY_ORG AS Country_Of_Origin,
                            (VGS_INV_CUR_RAT * VGS_INV_AMT_FCX) AS Invoice_Value
                        FROM awunadm.sad_general_Segment g
                        WHERE
                            EXISTS (
                                SELECT *
                                FROM awunadm.UN_ASYBRK_TRACK k
                                JOIN awunadm.UN_ASYBRK_IED e ON e.ied_id = k.ied_id
                                WHERE
                                    g.instanceid = e.instance_id AND
                                    k.OP_DATE_TIME >= TO_DATE(:startDate, 'YYYY-MM-DD HH24:MI:SS') AND
                                    k.OP_DATE_TIME <= TO_DATE(:endDate, 'YYYY-MM-DD HH24:MI:SS') AND
                                    e.BINDER_ID = 'B_asysad'
                            )
                        ORDER BY g.INSTANCEID
                    )
                    OFFSET :offset ROWS FETCH NEXT :pageSize ROWS ONLY";

                await using var command = new OracleCommand(query, connection) { CommandTimeout = _commandTimeoutSeconds };
                AddWindowAndPageParameters(command, window, offset, pageSize);

                var rowsThisPage = 0;
                var pageWatch = System.Diagnostics.Stopwatch.StartNew();
                SyncPageProgress.Started(SyncStepNames.CusDec, pageNumber);
                await using var reader = (OracleDataReader)await command.ExecuteReaderAsync(cancellationToken);

                while (await reader.ReadAsync(cancellationToken))
                {
                    rowsThisPage++;
                    try
                    {
                        results.Add(MapRow(reader, skipped));
                    }
                    catch (Exception ex)
                    {
                        var key = skipped.Record(reader, "Instance_ID", ex);
                        _logger.LogWarning(ex, "Skipping a CusDec row from Oracle due to a mapping error. CusDecExternalSystemNumber: {Key}", key);
                    }
                }

                SyncPageProgress.Completed(SyncStepNames.CusDec, pageNumber, rowsThisPage, pageWatch.Elapsed);
                hasMore = rowsThisPage == pageSize;
                pageNumber++;
            }
        }
        catch (Exception timeoutEx) when (AsycudaStepTimeoutException.IsTimeout(timeoutEx, cancellationToken))
        {
            throw new AsycudaStepTimeoutException(SyncStepNames.CusDec, pageNumber, _commandTimeoutSeconds, timeoutEx);
        }

        skipped.LogCoerced(_logger, SyncStepNames.CusDec);
        return skipped.ToExtract(results);
    }

    private static CusDecSyncRow MapRow(OracleDataReader reader, SkippedRows tracker)
    {
        var sadType = GetString(reader, "Sad_Type");

        string? consigneeCompanyName = null;
        string? supplierCompanyName = null;
        if (sadType == "IM")
        {
            consigneeCompanyName = GetString(reader, "Consignee_Name");
            supplierCompanyName = GetString(reader, "Exporter_Name");
        }
        else if (sadType == "EX")
        {
            consigneeCompanyName = GetString(reader, "Exporter_Name");
            supplierCompanyName = GetString(reader, "Consignee_Name");
        }

        // Legacy parity: Exporter_TIN OVERWRITES Consignee_TIN whenever it is non-empty
        // (it is not a fallback). See CusDecTinRules.ResolveConsigneeTin.
        var consigneeTin = CusDecTinRules.ResolveConsigneeTin(
            GetString(reader, "Consignee_TIN"),
            GetString(reader, "Exporter_TIN"));

        var registrationDate = SriLankaTime.FromColomboToUtc(GetNullableDateTime(reader, "Reg_Date"));

        return new CusDecSyncRow
        {
            CusDecExternalSystemNumber = Convert.ToInt64(reader["Instance_ID"]),
            CusDecNumber = GetString(reader, "CusDec_Number"),
            DeclarantTinNumber = GetString(reader, "Declarent_TIN"),
            ConsigneeTinNumber = consigneeTin,
            ConsigneeCompanyName = consigneeCompanyName,
            SupplierCompanyName = supplierCompanyName,
            Channel = GetString(reader, "channel"),
            OfficeCode = GetString(reader, "Office_Code"),
            RegistrationDate = registrationDate,
            ReleaseDate = SriLankaTime.FromColomboToUtc(GetNullableDateTime(reader, "Release_Date")),
            CusDecDate = registrationDate,
            InvoiceValue = GetNullableDecimal(reader, "Invoice_Value") ?? 0,
            // Legacy parity: GEN_CAP is text and legacy wrapped this conversion in try/catch(Exception){},
            // leaving NoOfContainers at its default 0. NULL here becomes 0 via "?? 0". See GetNullableIntOrNull.
            NoOfContainers = GetNullableIntOrNull(reader, "Container_Count", tracker, reader["Instance_ID"]) ?? 0,
            Origin = GetString(reader, "Country_Of_Origin"),
            Incoterm = GetString(reader, "INCOTERM"),
            Destination = GetString(reader, "Destination_Cty"),
            CusDecType = sadType,
            GlobalIdentity = Guid.NewGuid(),

            // Intentionally left null/0 here — this matches real legacy production behavior,
            // not just a gap on our side. Confirmed by reading the legacy source directly:
            //  - DeclarantCompanyName: SyncCusDec.sql takes it from the JSON payload (not a
            //    DB-side TIN lookup, unlike DeclarantCompanyId), but the production Oracle
            //    sync never assigns it on the C# side either. Always null in legacy today.
            //  - BlNumber: real column, accepted by SyncCusDec's JSON, but the production
            //    Oracle sync never sets it on the CusDec object. (CusDecItem has its own,
            //    correctly-populated BlNumber from Oracle's LNK_TPT column, but the SQL that
            //    would roll it up to CusDec.BlNumber is commented out in SyncCusDecItem.sql.)
            //  - NoOfItems: same story as BlNumber — real column, never assigned. Always 0.
            //  - Exporter: real column, never assigned, and has no Oracle source at all.
            // Tracked as a follow-up improvement once this sync is verified working end-to-end.
            DeclarantCompanyName = null,
            BlNumber = null,
            NoOfItems = null,
            Exporter = null,
        };
    }

    private static string? GetString(OracleDataReader reader, string column)
    {
        var ordinal = reader.GetOrdinal(column);
        return reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
    }

    private static DateTime? GetNullableDateTime(OracleDataReader reader, string column)
    {
        var ordinal = reader.GetOrdinal(column);
        return reader.IsDBNull(ordinal) ? null : reader.GetDateTime(ordinal);
    }

    private static decimal? GetNullableDecimal(OracleDataReader reader, string column)
    {
        var ordinal = reader.GetOrdinal(column);
        return reader.IsDBNull(ordinal) ? null : reader.GetDecimal(ordinal);
    }

    private static int? GetNullableInt(OracleDataReader reader, string column)
    {
        var ordinal = reader.GetOrdinal(column);
        return reader.IsDBNull(ordinal) ? null : Convert.ToInt32(reader.GetValue(ordinal));
    }

    /// <summary>
    /// Lenient variant of <see cref="GetNullableInt"/> for a free-text column (CusDec
    /// <c>Container_Count</c>, from GEN_CAP): a value that is not a valid integer becomes null
    /// instead of throwing, and is recorded on <paramref name="tracker"/>. Use only where legacy
    /// swallowed the conversion error.
    /// </summary>
    private static int? GetNullableIntOrNull(OracleDataReader reader, string column, SkippedRows tracker, object? key)
    {
        var ordinal = reader.GetOrdinal(column);
        if (reader.IsDBNull(ordinal))
        {
            return null;
        }

        var text = Convert.ToString(reader.GetValue(ordinal), System.Globalization.CultureInfo.InvariantCulture);
        var parsed = OracleValueParsing.ParseLenientInt(text);
        if (parsed is null)
        {
            tracker.RecordCoerced(Convert.ToString(key, System.Globalization.CultureInfo.InvariantCulture) ?? "(null)", text);
        }
        return parsed;
    }

    /// <summary>
    /// Binds the shared window (as Colombo local time, the zone of OP_DATE_TIME) and the page.
    /// OracleCommand binds by position by default, so this order must match the order the
    /// placeholders appear in every query: :startDate, :endDate, :offset, :pageSize.
    /// </summary>
    private static void AddWindowAndPageParameters(OracleCommand command, SyncWindow window, int offset, int pageSize)
    {
        command.Parameters.Add("startDate", window.StartColomboText);
        command.Parameters.Add("endDate", window.EndColomboText);
        command.Parameters.Add("offset", offset);
        command.Parameters.Add("pageSize", pageSize);
    }

    /// <summary>
    /// The paging loop every extraction step uses (same as GetChangedCusDecContainersAsync):
    /// binds the window and page with <see cref="AddWindowAndPageParameters"/>, reads every page
    /// into memory, and stops when a page returns fewer raw Oracle rows than
    /// <paramref name="pageSize"/>. <paramref name="mapRow"/> turns one Oracle row into zero or
    /// more output rows; if it throws, none of that Oracle row's output is kept and the row is
    /// recorded as skipped under <paramref name="keyColumn"/>.
    /// </summary>
    private async Task<SyncExtract<T>> ReadAllPagesAsync<T>(
        string stepName,
        string query,
        int pageSize,
        string keyColumn,
        Func<OracleDataReader, IReadOnlyList<T>> mapRow,
        SyncWindow window,
        CancellationToken cancellationToken)
    {
        var results = new List<T>();
        var skipped = new SkippedRows();
        var pageNumber = 1;

        await using var connection = new OracleConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        var hasMore = true;
        try
        {
            while (hasMore)
            {
                var offset = (pageNumber - 1) * pageSize;

                await using var command = new OracleCommand(query, connection) { CommandTimeout = _commandTimeoutSeconds };
                AddWindowAndPageParameters(command, window, offset, pageSize);

                var rowsThisPage = 0;
                var pageWatch = System.Diagnostics.Stopwatch.StartNew();
                SyncPageProgress.Started(stepName, pageNumber);
                await using var reader = (OracleDataReader)await command.ExecuteReaderAsync(cancellationToken);

                while (await reader.ReadAsync(cancellationToken))
                {
                    rowsThisPage++;
                    try
                    {
                        results.AddRange(mapRow(reader));
                    }
                    catch (Exception ex)
                    {
                        var key = skipped.Record(reader, keyColumn, ex);
                        _logger.LogWarning(ex, "Skipping a {Step} row from Oracle due to a mapping error. CusDecExternalSystemNumber: {Key}", stepName, key);
                    }
                }

                SyncPageProgress.Completed(stepName, pageNumber, rowsThisPage, pageWatch.Elapsed);
                hasMore = rowsThisPage == pageSize;
                pageNumber++;
            }
        }
        catch (Exception timeoutEx) when (AsycudaStepTimeoutException.IsTimeout(timeoutEx, cancellationToken))
        {
            throw new AsycudaStepTimeoutException(stepName, pageNumber, _commandTimeoutSeconds, timeoutEx);
        }

        return skipped.ToExtract(results);
    }

    /// <summary>
    /// Reads any column type as text, the way legacy's <c>row["X"]?.ToString()</c> did, so a flag
    /// compared against "1" works whether Oracle stores it as VARCHAR2/CHAR or NUMBER.
    /// </summary>
    private static string? GetText(OracleDataReader reader, string column)
    {
        var ordinal = reader.GetOrdinal(column);
        return reader.IsDBNull(ordinal)
            ? null
            : Convert.ToString(reader.GetValue(ordinal), System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Counts rows that failed to map and remembers which declarations they belonged to, so
    /// the worker can refuse to advance the watermark past them.
    /// </summary>
    private sealed class SkippedRows
    {
        private const int MaxKeys = 20;
        private readonly List<string> _keys = new();
        private readonly List<string> _coercedExamples = new();
        private int _count;
        private int _coercedCount;
        private string? _firstMessage;

        /// <summary>Records a value stored as NULL instead of skipping its row.</summary>
        public void RecordCoerced(string key, string? value)
        {
            _coercedCount++;
            if (_coercedExamples.Count < 5)
            {
                _coercedExamples.Add($"{key}='{value}'");
            }
        }

        /// <summary>One Warning per extraction (not per row) if any value was coerced.</summary>
        public void LogCoerced(ILogger logger, string step)
        {
            if (_coercedCount > 0)
            {
                logger.LogWarning(
                    "{Step}: {Count} value(s) were not valid integers and were stored as NULL/0 (legacy parity). Examples (CusDecExternalSystemNumber='value'): {Examples}",
                    step, _coercedCount, string.Join(", ", _coercedExamples));
            }
        }

        /// <summary>Records one skipped row and returns its key (for the log line).</summary>
        public string Record(OracleDataReader reader, string keyColumn, Exception? error = null)
        {
            _count++;
            _firstMessage ??= error?.Message;
            var key = TryReadKey(reader, keyColumn);
            if (_keys.Count < MaxKeys && !_keys.Contains(key))
            {
                _keys.Add(key);
            }
            return key;
        }

        public SyncExtract<T> ToExtract<T>(IReadOnlyList<T> rows) =>
            new(rows, _count, _keys.ToArray(), _firstMessage, _coercedCount, _coercedExamples.ToArray());

        // The key column itself may be what failed, so never let reading it throw.
        private static string TryReadKey(OracleDataReader reader, string keyColumn)
        {
            try
            {
                var value = reader[keyColumn];
                return value is null or DBNull
                    ? "(null)"
                    : Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? "(null)";
            }
            catch (Exception)
            {
                return "(unreadable)";
            }
        }
    }

    public async Task<SyncExtract<CusDecItemSyncRow>> GetChangedCusDecItemsAsync(SyncWindow window, CancellationToken cancellationToken)
{
    var results = new List<CusDecItemSyncRow>();
    var skipped = new SkippedRows();
    const int pageSize = 500;
    var pageNumber = 1;

    await using var connection = new OracleConnection(_connectionString);
    await connection.OpenAsync(cancellationToken);

    var hasMore = true;
    try
    {
        while (hasMore)
        {
            var offset = (pageNumber - 1) * pageSize;

            const string query = @"
                SELECT *
                FROM (
                    SELECT
                        si.INSTANCEID AS Instance_Id,
                        si.KEY_ITM_NBR AS Item_Number,
                        si.TAR_HSC_NB1 AS Hs_Code,
                        si.GDS_DSC AS Description,
                        (ssu.TAR_SUP_QTY || ' ' || ssu.TAR_SUP_COD) AS Qty,
                        si.VIT_INV_AMT_NMU AS Total_Value,
                        si.LNK_TPT AS Bl_Number
                    FROM AWUNADM.SAD_ITEM si
                    INNER JOIN AWUNADM.SAD_GENERAL_SEGMENT sgs ON sgs.INSTANCEID = si.INSTANCEID
                    INNER JOIN AWUNADM.SAD_SUPPLEMENTARY_UNIT ssu ON ssu.INSTANCEID = si.INSTANCEID AND ssu.KEY_ITM_NBR = si.KEY_ITM_NBR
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
                    ORDER BY si.INSTANCEID, si.KEY_ITM_NBR
                )
                OFFSET :offset ROWS FETCH NEXT :pageSize ROWS ONLY";
            // ORDER BY includes KEY_ITM_NBR so paging is stable: legacy's ORDER BY INSTANCEID alone
            // let rows of one declaration be skipped or repeated across page boundaries.

            await using var command = new OracleCommand(query, connection) { CommandTimeout = _commandTimeoutSeconds };
            AddWindowAndPageParameters(command, window, offset, pageSize);

            var rowsThisPage = 0;
            var pageWatch = System.Diagnostics.Stopwatch.StartNew();
            SyncPageProgress.Started(SyncStepNames.CusDecItem, pageNumber);
            await using var reader = (OracleDataReader)await command.ExecuteReaderAsync(cancellationToken);

            while (await reader.ReadAsync(cancellationToken))
            {
                rowsThisPage++;
                try
                {
                    results.Add(new CusDecItemSyncRow
                    {
                        CusDecExternalSystemNumber = Convert.ToInt64(reader["Instance_Id"]),
                        CusDecItemNumber = Convert.ToInt32(reader["Item_Number"]),
                        HsCode = GetString(reader, "Hs_Code"),
                        Description = GetString(reader, "Description"),
                        Quantity = GetString(reader, "Qty"),
                        TotalValue = GetNullableDecimal(reader, "Total_Value") ?? 0,
                        BlNumber = GetString(reader, "Bl_Number"),
                        GlobalIdentity = Guid.NewGuid(),
                        UnitPrice = null,
                    });
                }
                catch (Exception ex)
                {
                    var key = skipped.Record(reader, "Instance_Id", ex);
                    _logger.LogWarning(ex, "Skipping a CusDecItem row from Oracle due to a mapping error. CusDecExternalSystemNumber: {Key}", key);
                }
            }

            SyncPageProgress.Completed(SyncStepNames.CusDecItem, pageNumber, rowsThisPage, pageWatch.Elapsed);
            hasMore = rowsThisPage == pageSize;
            pageNumber++;
        }
    }
    catch (Exception timeoutEx) when (AsycudaStepTimeoutException.IsTimeout(timeoutEx, cancellationToken))
    {
        throw new AsycudaStepTimeoutException(SyncStepNames.CusDecItem, pageNumber, _commandTimeoutSeconds, timeoutEx);
    }

    return skipped.ToExtract(results);
}

    public async Task<SyncExtract<CusDecContainerSyncRow>> GetChangedCusDecContainersAsync(SyncWindow window, CancellationToken cancellationToken)
    {
        var results = new List<CusDecContainerSyncRow>();
        var skipped = new SkippedRows();
        const int pageSize = 1000;
        var pageNumber = 1;

        await using var connection = new OracleConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        var hasMore = true;
        try
        {
            while (hasMore)
            {
                var offset = (pageNumber - 1) * pageSize;

                // pass_rank picks the single most-recent CONTAINER_PASS row per container
                // (by actual pass date, CPN_DAT) instead of legacy's arbitrary
                // ORDER BY (SELECT NULL) tie-break. This also makes paging stable, since
                // each (Instance_Id, Container_Key) pair is already unique before paging.
                const string query = @"
                    SELECT *
                    FROM (
                        SELECT ranked.*
                        FROM (
                            SELECT
                                sc.INSTANCEID AS Instance_Id,
                                sc.IDT AS Container_Number,
                                sc.KEY_RNK AS Container_Key,
                                sc.TYP AS Container_Type,
                                cp.VESSEL AS Vessel,
                                cp.SEA_ARR AS Arrival_Time,
                                cp.CHN_COD AS Location,
                                cp.DESTINATION AS Destination,
                                cp.CPN_NBR AS Cpn_Nbr,
                                ROW_NUMBER() OVER (
                                    PARTITION BY sc.INSTANCEID, sc.KEY_RNK
                                    ORDER BY cp.CPN_DAT DESC NULLS LAST, cp.CPN_NBR DESC NULLS LAST
                                ) AS Pass_Rank
                            FROM AWUNADM.SAD_CONTAINERS sc
                            INNER JOIN AWUNADM.SAD_GENERAL_SEGMENT sgs ON sgs.INSTANCEID = sc.INSTANCEID
                            LEFT JOIN AWUNADM.CONTAINER_PASS cp ON cp.SAD_INS = sgs.INSTANCEID AND cp.CTN_NBR = sc.IDT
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
                        ) ranked
                        WHERE Pass_Rank = 1
                        ORDER BY Instance_Id, Container_Key
                    )
                    OFFSET :offset ROWS FETCH NEXT :pageSize ROWS ONLY";

                await using var command = new OracleCommand(query, connection) { CommandTimeout = _commandTimeoutSeconds };
                AddWindowAndPageParameters(command, window, offset, pageSize);

                var rowsThisPage = 0;
                var pageWatch = System.Diagnostics.Stopwatch.StartNew();
                SyncPageProgress.Started(SyncStepNames.CusDecContainer, pageNumber);
                await using var reader = (OracleDataReader)await command.ExecuteReaderAsync(cancellationToken);

                while (await reader.ReadAsync(cancellationToken))
                {
                    rowsThisPage++;
                    try
                    {
                        results.Add(new CusDecContainerSyncRow
                        {
                            CusDecExternalSystemNumber = Convert.ToInt64(reader["Instance_Id"]),
                            ContainerKey = Convert.ToInt32(reader["Container_Key"]),
                            Source = CusDecContainerSources.Main,
                            Container = GetString(reader, "Container_Number"),
                            Location = GetString(reader, "Location"),
                            CurrentStatus = GetString(reader, "Destination"),
                            Type = GetString(reader, "Container_Type"),
                            Vessel = GetString(reader, "Vessel"),
                            // Oracle DATE is Colombo local time; arrival_date is timestamptz.
                            ArrivalDate = SriLankaTime.FromColomboToUtc(GetNullableDateTime(reader, "Arrival_Time")),
                            ContainerPassNumber = GetNullableInt(reader, "Cpn_Nbr") ?? 0,
                            GlobalIdentity = Guid.NewGuid(),
                        });
                    }
                    catch (Exception ex)
                    {
                        var key = skipped.Record(reader, "Instance_Id", ex);
                        _logger.LogWarning(ex, "Skipping a CusDecContainer row from Oracle due to a mapping error. CusDecExternalSystemNumber: {Key}", key);
                    }
                }

                SyncPageProgress.Completed(SyncStepNames.CusDecContainer, pageNumber, rowsThisPage, pageWatch.Elapsed);
                hasMore = rowsThisPage == pageSize;
                pageNumber++;
            }
        }
        catch (Exception timeoutEx) when (AsycudaStepTimeoutException.IsTimeout(timeoutEx, cancellationToken))
        {
            throw new AsycudaStepTimeoutException(SyncStepNames.CusDecContainer, pageNumber, _commandTimeoutSeconds, timeoutEx);
        }

        return skipped.ToExtract(results);
    }

    public async Task<SyncExtract<CusDecContainerStatusSyncRow>> GetChangedCusDecContainerStatusesAsync(SyncWindow window, CancellationToken cancellationToken)
    {
        var results = new List<CusDecContainerStatusSyncRow>();
        var skipped = new SkippedRows();

        await using var connection = new OracleConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        // Fed by two independent Oracle sources that both write into the same table —
        // see CusDecContainerStatusSyncRow's doc comment for the known cross-flow
        // ID-collision limitation carried over from legacy.
        const string containerPassQuery = @"
            SELECT *
            FROM (
                SELECT
                    sgs.INSTANCEID AS Instance_Id,
                    cp.CTN_NBR AS Container_Number,
                    uat.STATUS AS Status,
                    uat.CLOSED_DATE_TIME AS Closed_Date_Time,
                    uat.OP_NAME AS Op_Name,
                    uat.IED_ID AS Ied_Id,
                    uat.DOC_VER AS Doc_Ver
                FROM AWUNADM.UN_ASYCTN_TRACK uat
                INNER JOIN AWUNADM.UN_ASYCTN_IED uai ON uai.IED_ID = uat.IED_ID
                INNER JOIN AWUNADM.CONTAINER_PASS cp ON cp.INSTANCE_ID = uai.INSTANCE_ID
                INNER JOIN AWUNADM.SAD_GENERAL_SEGMENT sgs ON sgs.INSTANCEID = cp.SAD_INS
                WHERE uat.OP_DATE_TIME >= TO_DATE(:startDate, 'YYYY-MM-DD HH24:MI:SS')
                    AND uat.OP_DATE_TIME <= TO_DATE(:endDate, 'YYYY-MM-DD HH24:MI:SS') AND uai.BINDER_ID = 'B_ContainerPass'
                ORDER BY sgs.INSTANCEID, uat.IED_ID, uat.DOC_VER
            )
            OFFSET :offset ROWS FETCH NEXT :pageSize ROWS ONLY";

        const string dispatchQuery = @"
            SELECT *
            FROM (
                WITH base_data AS (
                    SELECT
                        uat.IED_ID,
                        uat.STATUS,
                        uat.CLOSED_DATE_TIME,
                        uat.OP_NAME,
                        uat.DOC_VER,
                        uai.INSTANCE_ID,
                        cadt.CTN_NBR,
                        cdt.SAD_COD, cdt.SAD_YEA, cdt.SAD_SER, cdt.SAD_NBR
                    FROM AWUNADM.UN_ASYCDN_TRACK uat
                    JOIN AWUNADM.UN_ASYCDN_IED uai ON uai.IED_ID = uat.IED_ID
                    JOIN AWUNADM.CARGO_DISPATCH_TAB cadt ON cadt.INSTANCE_ID = uai.INSTANCE_ID
                    JOIN AWUNADM.CUSDEC_DISPATCH_TAB cdt ON cdt.INSTANCE_ID = cadt.INSTANCE_ID
                    WHERE uat.OP_DATE_TIME BETWEEN TO_DATE(:startDate, 'YYYY-MM-DD HH24:MI:SS')
                                              AND TO_DATE(:endDate, 'YYYY-MM-DD HH24:MI:SS') AND uai.BINDER_ID = 'B_CDN'
                )
                SELECT
                    sgs.INSTANCEID AS Instance_Id,
                    base_data.CTN_NBR AS Container_Number,
                    base_data.STATUS AS Status,
                    base_data.CLOSED_DATE_TIME AS Closed_Date_Time,
                    base_data.OP_NAME AS Op_Name,
                    base_data.IED_ID AS Ied_Id,
                    base_data.DOC_VER AS Doc_Ver
                FROM base_data
                JOIN AWUNADM.SAD_GENERAL_SEGMENT sgs
                  ON base_data.SAD_COD = sgs.IDE_CUO_COD
                 AND base_data.SAD_YEA = sgs.DEC_REF_YER
                 AND base_data.SAD_SER = sgs.IDE_REG_SER
                 AND base_data.SAD_NBR = sgs.IDE_REG_NBR
                ORDER BY sgs.INSTANCEID, base_data.IED_ID, base_data.DOC_VER
            )
            OFFSET :offset ROWS FETCH NEXT :pageSize ROWS ONLY";

        results.AddRange(await RunContainerStatusQueryAsync(connection, containerPassQuery, window, skipped, cancellationToken, "container-pass"));
        results.AddRange(await RunContainerStatusQueryAsync(connection, dispatchQuery, window, skipped, cancellationToken, "dispatch"));

        return skipped.ToExtract(results);
    }

    private async Task<List<CusDecContainerStatusSyncRow>> RunContainerStatusQueryAsync(
        OracleConnection connection, string query, SyncWindow window, SkippedRows skipped,
        CancellationToken cancellationToken, string flowName)
    {
        var results = new List<CusDecContainerStatusSyncRow>();
        const int pageSize = 3000;
        var pageNumber = 1;

        var hasMore = true;
        try
        {
            while (hasMore)
            {
                var offset = (pageNumber - 1) * pageSize;

                await using var command = new OracleCommand(query, connection) { CommandTimeout = _commandTimeoutSeconds };
                AddWindowAndPageParameters(command, window, offset, pageSize);

                var rowsThisPage = 0;
                var pageWatch = System.Diagnostics.Stopwatch.StartNew();
                SyncPageProgress.Started(SyncStepNames.CusDecContainerStatus, pageNumber);
                await using var reader = (OracleDataReader)await command.ExecuteReaderAsync(cancellationToken);

                while (await reader.ReadAsync(cancellationToken))
                {
                    rowsThisPage++;
                    try
                    {
                        results.Add(new CusDecContainerStatusSyncRow
                        {
                            CusDecExternalSystemNumber = Convert.ToInt64(reader["Instance_Id"]),
                            ContainerNumber = GetString(reader, "Container_Number"),
                            Status = GetString(reader, "Status"),
                            Description = GetString(reader, "Op_Name"),
                            // Oracle DATE is Colombo local time; status_date_time is timestamptz.
                            StatusDateTime = SriLankaTime.FromColomboToUtc(GetNullableDateTime(reader, "Closed_Date_Time")),
                            ExternalSystemNumber = Convert.ToInt64(reader["Ied_Id"]),
                            ContainerStatusNumber = Convert.ToInt32(reader["Doc_Ver"]),
                        });
                    }
                    catch (Exception ex)
                    {
                        var key = skipped.Record(reader, "Instance_Id", ex);
                        _logger.LogWarning(ex, "Skipping a CusDecContainerStatus row from the {Flow} flow due to a mapping error. CusDecExternalSystemNumber: {Key}", flowName, key);
                    }
                }

                SyncPageProgress.Completed(SyncStepNames.CusDecContainerStatus, pageNumber, rowsThisPage, pageWatch.Elapsed);
                hasMore = rowsThisPage == pageSize;
                pageNumber++;
            }
        }
        catch (Exception timeoutEx) when (AsycudaStepTimeoutException.IsTimeout(timeoutEx, cancellationToken))
        {
            throw new AsycudaStepTimeoutException(SyncStepNames.CusDecContainerStatus, pageNumber, _commandTimeoutSeconds, timeoutEx);
        }

        return results;
    }
}