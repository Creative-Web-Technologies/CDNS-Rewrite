using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cdns.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddSyncCusDecProcedure : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Source of truth: Persistence/Sql/Functions/sync_cus_dec.sql
            migrationBuilder.Sql(@"
-- dbo.sync_cus_dec(@p_rows, @p_now)
-- Upserts CusDec rows sent by CusDecSyncProcessor as a JSON array (one call per batch),
-- then links child rows that arrived before their parent CusDec.
-- Dates are stored as UTC in datetime2 columns.

CREATE OR ALTER PROCEDURE dbo.sync_cus_dec
    @p_rows nvarchar(max),
    @p_now  datetimeoffset
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @now datetime2 = CAST(SWITCHOFFSET(@p_now, '+00:00') AS datetime2);

    -- 1. Read the JSON, keep the last row per declaration, look up the companies.
    WITH parsed AS (
        SELECT j.*, CAST(a.[key] AS int) AS ord
        FROM OPENJSON(@p_rows) AS a
        CROSS APPLY OPENJSON(a.[value]) WITH (
            cus_dec_number                 nvarchar(max)    '$.CusDecNumber',
            declarant_tin_number           nvarchar(max)    '$.DeclarantTinNumber',
            consignee_tin_number           nvarchar(max)    '$.ConsigneeTinNumber',
            invoice_value                  decimal(18,2)    '$.InvoiceValue',
            no_of_items                    decimal(18,4)    '$.NoOfItems',
            bl_number                      nvarchar(max)    '$.BlNumber',
            global_identity                uniqueidentifier '$.GlobalIdentity',
            cus_dec_external_system_number bigint           '$.CusDecExternalSystemNumber',
            cus_dec_date                   datetimeoffset   '$.CusDecDate',
            origin                         nvarchar(max)    '$.Origin',
            office_code                    nvarchar(max)    '$.OfficeCode',
            release_date                   datetimeoffset   '$.ReleaseDate',
            registration_date              datetimeoffset   '$.RegistrationDate',
            exporter                       nvarchar(max)    '$.Exporter',
            incoterm                       nvarchar(max)    '$.Incoterm',
            destination                    nvarchar(max)    '$.Destination',
            channel                        nvarchar(max)    '$.Channel',
            no_of_containers               int              '$.NoOfContainers',
            cus_dec_type                   nvarchar(max)    '$.CusDecType',
            declarant_company_name         nvarchar(max)    '$.DeclarantCompanyName',
            consignee_company_name         nvarchar(max)    '$.ConsigneeCompanyName',
            supplier_company_name          nvarchar(max)    '$.SupplierCompanyName'
        ) AS j
    ),
    ranked AS (
        SELECT *,
               ROW_NUMBER() OVER (PARTITION BY cus_dec_external_system_number
                                  ORDER BY ord DESC) AS rn
        FROM parsed
    )
    SELECT r.*,
           dc.company_id AS declarant_company_id,
           cc.company_id AS consignee_company_id
    INTO #rows
    FROM ranked AS r
    OUTER APPLY (SELECT TOP (1) c.company_id FROM dbo.companies AS c
                 WHERE c.tin_number = LEFT(r.declarant_tin_number, 9)
                 ORDER BY c.company_id) AS dc
    OUTER APPLY (SELECT TOP (1) c.company_id FROM dbo.companies AS c
                 WHERE c.tin_number = LEFT(r.consignee_tin_number, 9)
                 ORDER BY c.company_id) AS cc
    WHERE r.rn = 1;

    BEGIN TRANSACTION;

    -- 2. Update declarations that already exist.
    UPDATE t SET
        release_date           = CAST(SWITCHOFFSET(r.release_date, '+00:00') AS datetime2),
        declarant_company_id   = r.declarant_company_id,
        consignee_company_id   = r.consignee_company_id,
        declarant_company_name = r.declarant_company_name,
        consignee_company_name = r.consignee_company_name,
        supplier_company_name  = r.supplier_company_name,
        last_sync_date_time    = @now
    FROM dbo.cus_decs AS t WITH (UPDLOCK, HOLDLOCK)
    JOIN #rows AS r
        ON r.cus_dec_external_system_number = t.cus_dec_external_system_number;

    -- 3. Insert the new ones.
    INSERT INTO dbo.cus_decs (
        cus_dec_number, declarant_tin_number, consignee_tin_number,
        invoice_value, no_of_items, bl_number, global_identity,
        cus_dec_external_system_number, cus_dec_date, origin, office_code,
        release_date, registration_date, exporter, incoterm, destination,
        channel, no_of_containers, declarant_company_id, consignee_company_id,
        cus_dec_type, declarant_company_name, consignee_company_name,
        supplier_company_name, last_sync_date_time
    )
    SELECT
        r.cus_dec_number, r.declarant_tin_number, r.consignee_tin_number,
        r.invoice_value, CAST(ROUND(r.no_of_items, 0, 1) AS int), r.bl_number, r.global_identity,
        r.cus_dec_external_system_number,
        CAST(SWITCHOFFSET(r.cus_dec_date, '+00:00') AS datetime2),
        r.origin, r.office_code,
        CAST(SWITCHOFFSET(r.release_date, '+00:00') AS datetime2),
        CAST(SWITCHOFFSET(r.registration_date, '+00:00') AS datetime2),
        r.exporter, r.incoterm, r.destination,
        r.channel, COALESCE(r.no_of_containers, 0), r.declarant_company_id, r.consignee_company_id,
        r.cus_dec_type, r.declarant_company_name, r.consignee_company_name,
        r.supplier_company_name, @now
    FROM #rows AS r
    WHERE NOT EXISTS (SELECT 1 FROM dbo.cus_decs AS t WITH (UPDLOCK, HOLDLOCK)
                      WHERE t.cus_dec_external_system_number = r.cus_dec_external_system_number);

    -- 4. Link child rows that arrived before their parent.
    UPDATE c SET cus_dec_id = d.cus_dec_id, cus_dec_global_identity = d.global_identity
    FROM dbo.cus_dec_items AS c
    JOIN dbo.cus_decs AS d ON d.cus_dec_external_system_number = c.cus_dec_external_system_number
    WHERE c.cus_dec_id IS NULL;

    UPDATE c SET cus_dec_id = d.cus_dec_id, cus_dec_global_identity = d.global_identity
    FROM dbo.cus_dec_containers AS c
    JOIN dbo.cus_decs AS d ON d.cus_dec_external_system_number = c.cus_dec_external_system_number
    WHERE c.cus_dec_id IS NULL;

    UPDATE c SET cus_dec_id = d.cus_dec_id
    FROM dbo.cus_dec_inspections AS c
    JOIN dbo.cus_decs AS d ON d.cus_dec_external_system_number = c.cus_dec_external_system_number
    WHERE c.cus_dec_id IS NULL;

    UPDATE c SET cus_dec_id = d.cus_dec_id
    FROM dbo.cus_dec_taxes AS c
    JOIN dbo.cus_decs AS d ON d.cus_dec_external_system_number = c.cus_dec_external_system_number
    WHERE c.cus_dec_id IS NULL;

    UPDATE c SET cus_dec_id = d.cus_dec_id
    FROM dbo.cus_dec_inspection_section_tab AS c
    JOIN dbo.cus_decs AS d ON d.cus_dec_external_system_number = c.cus_dec_external_system_number
    WHERE c.cus_dec_id IS NULL;

    COMMIT TRANSACTION;
END;
        ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP PROCEDURE IF EXISTS dbo.sync_cus_dec;");
        }
    }
}
