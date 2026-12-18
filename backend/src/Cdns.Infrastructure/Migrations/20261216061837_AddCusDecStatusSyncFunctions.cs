using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cdns.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddCusDecStatusSyncFunctions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
        CREATE OR REPLACE FUNCTION sync_cus_dec_status(p_rows jsonb, p_now timestamp with time zone)
        RETURNS void
        LANGUAGE plpgsql
        AS $$
        BEGIN
            WITH source AS (
                SELECT
                    (elem->>'ExternalSystemNumber')::bigint          AS external_system_number,
                    (elem->>'CusDecStatusNumber')::int               AS cus_dec_status_number,
                    (elem->>'CusDecExternalSystemNumber')::bigint    AS cus_dec_external_system_number,
                    elem->>'TableName'                               AS table_name,
                    elem->>'Status'                                  AS status,
                    elem->>'Description'                             AS description,
                    (elem->>'StatusDateTime')::timestamptz           AS status_date_time,
                    ord
                FROM jsonb_array_elements(p_rows) WITH ORDINALITY AS t(elem, ord)
            ),
            deduped AS (
                SELECT DISTINCT ON (external_system_number, cus_dec_status_number, cus_dec_external_system_number, table_name) *
                FROM source
                ORDER BY external_system_number, cus_dec_status_number, cus_dec_external_system_number, table_name, ord DESC
            ),
            resolved AS (
                SELECT
                    d.*,
                    cd.cus_dec_id        AS cus_dec_id,
                    cd.global_identity   AS cus_dec_global_identity
                FROM deduped d
                LEFT JOIN cus_decs cd
                    ON cd.cus_dec_external_system_number = d.cus_dec_external_system_number
            )
            INSERT INTO cus_dec_statuses (
                external_system_number, cus_dec_status_number, cus_dec_external_system_number, table_name,
                status, description, status_date_time,
                cus_dec_id, cus_dec_global_identity, last_sync_date_time
            )
            SELECT
                r.external_system_number, r.cus_dec_status_number, r.cus_dec_external_system_number, r.table_name,
                r.status, r.description, r.status_date_time,
                r.cus_dec_id, r.cus_dec_global_identity, p_now
            FROM resolved r
            ON CONFLICT (external_system_number, cus_dec_status_number, cus_dec_external_system_number, table_name)
            DO UPDATE SET
                status                  = EXCLUDED.status,
                description             = EXCLUDED.description,
                status_date_time        = EXCLUDED.status_date_time,
                cus_dec_id              = COALESCE(cus_dec_statuses.cus_dec_id, EXCLUDED.cus_dec_id),
                cus_dec_global_identity = COALESCE(cus_dec_statuses.cus_dec_global_identity, EXCLUDED.cus_dec_global_identity),
                last_sync_date_time     = EXCLUDED.last_sync_date_time;
        END;
        $$;
        ");

            migrationBuilder.Sql(@"
        CREATE OR REPLACE FUNCTION sync_cus_dec_inspect_status(p_rows jsonb, p_now timestamp with time zone)
        RETURNS void
        LANGUAGE plpgsql
        AS $$
        BEGIN
            WITH source AS (
                SELECT
                    (elem->>'ExternalSystemNumber')::bigint          AS external_system_number,
                    (elem->>'CusDecExternalSystemNumber')::bigint    AS cus_dec_external_system_number,
                    elem->>'TableName'                               AS table_name,
                    elem->>'Status'                                  AS status,
                    (elem->>'CusDecStatusNumber')::int               AS cus_dec_status_number,
                    elem->>'Description'                             AS description,
                    (elem->>'StatusDateTime')::timestamptz           AS status_date_time,
                    ord
                FROM jsonb_array_elements(p_rows) WITH ORDINALITY AS t(elem, ord)
            ),
            deduped AS (
                SELECT DISTINCT ON (external_system_number, cus_dec_external_system_number, table_name, status) *
                FROM source
                ORDER BY external_system_number, cus_dec_external_system_number, table_name, status, ord DESC
            ),
            resolved AS (
                SELECT
                    d.*,
                    cd.cus_dec_id        AS cus_dec_id,
                    cd.global_identity   AS cus_dec_global_identity
                FROM deduped d
                LEFT JOIN cus_decs cd
                    ON cd.cus_dec_external_system_number = d.cus_dec_external_system_number
            )
            INSERT INTO cus_dec_inspect_statuses (
                external_system_number, cus_dec_external_system_number, table_name, status,
                cus_dec_status_number, description, status_date_time,
                cus_dec_id, cus_dec_global_identity, last_sync_date_time
            )
            SELECT
                r.external_system_number, r.cus_dec_external_system_number, r.table_name, r.status,
                r.cus_dec_status_number, r.description, r.status_date_time,
                r.cus_dec_id, r.cus_dec_global_identity, p_now
            FROM resolved r
            ON CONFLICT (external_system_number, cus_dec_external_system_number, table_name, status)
            DO UPDATE SET
                description             = EXCLUDED.description,
                status_date_time        = EXCLUDED.status_date_time,
                cus_dec_id              = COALESCE(cus_dec_inspect_statuses.cus_dec_id, EXCLUDED.cus_dec_id),
                cus_dec_global_identity = COALESCE(cus_dec_inspect_statuses.cus_dec_global_identity, EXCLUDED.cus_dec_global_identity),
                last_sync_date_time     = EXCLUDED.last_sync_date_time;
        END;
        $$;
        ");

            // sync_cus_dec: same as before, plus the two status reconciliation blocks at the end.
            migrationBuilder.Sql(@"
        CREATE OR REPLACE FUNCTION sync_cus_dec(p_rows jsonb, p_now timestamp with time zone)
        RETURNS void
        LANGUAGE plpgsql
        AS $$
        BEGIN
            WITH source AS (
                SELECT
                    (elem->>'CusDecNumber')                            AS cus_dec_number,
                    (elem->>'DeclarantTinNumber')                      AS declarant_tin_number,
                    (elem->>'ConsigneeTinNumber')                      AS consignee_tin_number,
                    (elem->>'InvoiceValue')::numeric                   AS invoice_value,
                    TRUNC((elem->>'NoOfItems')::numeric)::int          AS no_of_items,
                    (elem->>'BlNumber')                                AS bl_number,
                    (elem->>'GlobalIdentity')::uuid                    AS global_identity,
                    (elem->>'CusDecExternalSystemNumber')::bigint      AS cus_dec_external_system_number,
                    (elem->>'CusDecDate')::timestamptz                 AS cus_dec_date,
                    (elem->>'Origin')                                  AS origin,
                    (elem->>'OfficeCode')                              AS office_code,
                    (elem->>'ReleaseDate')::timestamptz                AS release_date,
                    (elem->>'RegistrationDate')::timestamptz           AS registration_date,
                    (elem->>'Exporter')                                AS exporter,
                    (elem->>'Incoterm')                                AS incoterm,
                    (elem->>'Destination')                             AS destination,
                    (elem->>'Channel')                                 AS channel,
                    COALESCE((elem->>'NoOfContainers')::int, 0)        AS no_of_containers,
                    (elem->>'CusDecType')                              AS cus_dec_type,
                    (elem->>'DeclarantCompanyName')                    AS declarant_company_name,
                    (elem->>'ConsigneeCompanyName')                    AS consignee_company_name,
                    (elem->>'SupplierCompanyName')                     AS supplier_company_name,
                    ord
                FROM jsonb_array_elements(p_rows) WITH ORDINALITY AS t(elem, ord)
            ),
            deduped AS (
                SELECT DISTINCT ON (cus_dec_external_system_number) *
                FROM source
                ORDER BY cus_dec_external_system_number, ord DESC
            ),
            resolved AS (
                SELECT
                    d.*,
                    dc.company_id AS declarant_company_id,
                    cc.company_id AS consignee_company_id
                FROM deduped d
                LEFT JOIN LATERAL (
                    SELECT c.company_id FROM companies c
                    WHERE d.declarant_tin_number IS NOT NULL
                    AND c.tin_number = LEFT(d.declarant_tin_number, 9)
                    ORDER BY c.company_id LIMIT 1
                ) dc ON TRUE
                LEFT JOIN LATERAL (
                    SELECT c.company_id FROM companies c
                    WHERE d.consignee_tin_number IS NOT NULL
                    AND c.tin_number = LEFT(d.consignee_tin_number, 9)
                    ORDER BY c.company_id LIMIT 1
                ) cc ON TRUE
            )
            INSERT INTO cus_decs (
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
                r.invoice_value, r.no_of_items, r.bl_number, r.global_identity,
                r.cus_dec_external_system_number, r.cus_dec_date, r.origin, r.office_code,
                r.release_date, r.registration_date, r.exporter, r.incoterm, r.destination,
                r.channel, r.no_of_containers, r.declarant_company_id, r.consignee_company_id,
                r.cus_dec_type, r.declarant_company_name, r.consignee_company_name,
                r.supplier_company_name, p_now
            FROM resolved r
            ON CONFLICT (cus_dec_external_system_number) DO UPDATE SET
                release_date           = EXCLUDED.release_date,
                declarant_company_id   = EXCLUDED.declarant_company_id,
                consignee_company_id   = EXCLUDED.consignee_company_id,
                declarant_company_name = EXCLUDED.declarant_company_name,
                consignee_company_name = EXCLUDED.consignee_company_name,
                supplier_company_name  = EXCLUDED.supplier_company_name,
                last_sync_date_time    = EXCLUDED.last_sync_date_time;

            UPDATE cus_dec_items ci
            SET cus_dec_id = cd.cus_dec_id,
                cus_dec_global_identity = cd.global_identity
            FROM cus_decs cd
            WHERE ci.cus_dec_id IS NULL
            AND ci.cus_dec_external_system_number = cd.cus_dec_external_system_number;

            UPDATE cus_dec_containers cdc
            SET cus_dec_id = cd.cus_dec_id,
                cus_dec_global_identity = cd.global_identity
            FROM cus_decs cd
            WHERE cdc.cus_dec_id IS NULL
            AND cdc.cus_dec_external_system_number = cd.cus_dec_external_system_number;

            UPDATE cus_dec_inspections cdi
            SET cus_dec_id = cd.cus_dec_id
            FROM cus_decs cd
            WHERE cdi.cus_dec_id IS NULL
            AND cdi.cus_dec_external_system_number = cd.cus_dec_external_system_number;

            UPDATE cus_dec_taxes cdt
            SET cus_dec_id = cd.cus_dec_id
            FROM cus_decs cd
            WHERE cdt.cus_dec_id IS NULL
            AND cdt.cus_dec_external_system_number = cd.cus_dec_external_system_number;

            UPDATE cus_dec_inspection_section_tab cst
            SET cus_dec_id = cd.cus_dec_id
            FROM cus_decs cd
            WHERE cst.cus_dec_id IS NULL
            AND cst.cus_dec_external_system_number = cd.cus_dec_external_system_number;

            UPDATE cus_dec_statuses cs
            SET cus_dec_id = cd.cus_dec_id,
                cus_dec_global_identity = cd.global_identity
            FROM cus_decs cd
            WHERE cs.cus_dec_id IS NULL
            AND cs.cus_dec_external_system_number = cd.cus_dec_external_system_number;

            UPDATE cus_dec_inspect_statuses cis
            SET cus_dec_id = cd.cus_dec_id,
                cus_dec_global_identity = cd.global_identity
            FROM cus_decs cd
            WHERE cis.cus_dec_id IS NULL
            AND cis.cus_dec_external_system_number = cd.cus_dec_external_system_number;
        END;
        $$;
        ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
                    migrationBuilder.Sql("DROP FUNCTION IF EXISTS sync_cus_dec_status(jsonb, timestamp with time zone);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS sync_cus_dec_inspect_status(jsonb, timestamp with time zone);");

            // Restore sync_cus_dec to its previous definition (without the two status reconciliation blocks).
            migrationBuilder.Sql(@"
        CREATE OR REPLACE FUNCTION sync_cus_dec(p_rows jsonb, p_now timestamp with time zone)
        RETURNS void
        LANGUAGE plpgsql
        AS $$
        BEGIN
            WITH source AS (
                SELECT
                    (elem->>'CusDecNumber')                            AS cus_dec_number,
                    (elem->>'DeclarantTinNumber')                      AS declarant_tin_number,
                    (elem->>'ConsigneeTinNumber')                      AS consignee_tin_number,
                    (elem->>'InvoiceValue')::numeric                   AS invoice_value,
                    TRUNC((elem->>'NoOfItems')::numeric)::int          AS no_of_items,
                    (elem->>'BlNumber')                                AS bl_number,
                    (elem->>'GlobalIdentity')::uuid                    AS global_identity,
                    (elem->>'CusDecExternalSystemNumber')::bigint      AS cus_dec_external_system_number,
                    (elem->>'CusDecDate')::timestamptz                 AS cus_dec_date,
                    (elem->>'Origin')                                  AS origin,
                    (elem->>'OfficeCode')                              AS office_code,
                    (elem->>'ReleaseDate')::timestamptz                AS release_date,
                    (elem->>'RegistrationDate')::timestamptz           AS registration_date,
                    (elem->>'Exporter')                                AS exporter,
                    (elem->>'Incoterm')                                AS incoterm,
                    (elem->>'Destination')                             AS destination,
                    (elem->>'Channel')                                 AS channel,
                    COALESCE((elem->>'NoOfContainers')::int, 0)        AS no_of_containers,
                    (elem->>'CusDecType')                              AS cus_dec_type,
                    (elem->>'DeclarantCompanyName')                    AS declarant_company_name,
                    (elem->>'ConsigneeCompanyName')                    AS consignee_company_name,
                    (elem->>'SupplierCompanyName')                     AS supplier_company_name,
                    ord
                FROM jsonb_array_elements(p_rows) WITH ORDINALITY AS t(elem, ord)
            ),
            deduped AS (
                SELECT DISTINCT ON (cus_dec_external_system_number) *
                FROM source
                ORDER BY cus_dec_external_system_number, ord DESC
            ),
            resolved AS (
                SELECT
                    d.*,
                    dc.company_id AS declarant_company_id,
                    cc.company_id AS consignee_company_id
                FROM deduped d
                LEFT JOIN LATERAL (
                    SELECT c.company_id FROM companies c
                    WHERE d.declarant_tin_number IS NOT NULL
                    AND c.tin_number = LEFT(d.declarant_tin_number, 9)
                    ORDER BY c.company_id LIMIT 1
                ) dc ON TRUE
                LEFT JOIN LATERAL (
                    SELECT c.company_id FROM companies c
                    WHERE d.consignee_tin_number IS NOT NULL
                    AND c.tin_number = LEFT(d.consignee_tin_number, 9)
                    ORDER BY c.company_id LIMIT 1
                ) cc ON TRUE
            )
            INSERT INTO cus_decs (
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
                r.invoice_value, r.no_of_items, r.bl_number, r.global_identity,
                r.cus_dec_external_system_number, r.cus_dec_date, r.origin, r.office_code,
                r.release_date, r.registration_date, r.exporter, r.incoterm, r.destination,
                r.channel, r.no_of_containers, r.declarant_company_id, r.consignee_company_id,
                r.cus_dec_type, r.declarant_company_name, r.consignee_company_name,
                r.supplier_company_name, p_now
            FROM resolved r
            ON CONFLICT (cus_dec_external_system_number) DO UPDATE SET
                release_date           = EXCLUDED.release_date,
                declarant_company_id   = EXCLUDED.declarant_company_id,
                consignee_company_id   = EXCLUDED.consignee_company_id,
                declarant_company_name = EXCLUDED.declarant_company_name,
                consignee_company_name = EXCLUDED.consignee_company_name,
                supplier_company_name  = EXCLUDED.supplier_company_name,
                last_sync_date_time    = EXCLUDED.last_sync_date_time;

            UPDATE cus_dec_items ci
            SET cus_dec_id = cd.cus_dec_id,
                cus_dec_global_identity = cd.global_identity
            FROM cus_decs cd
            WHERE ci.cus_dec_id IS NULL
            AND ci.cus_dec_external_system_number = cd.cus_dec_external_system_number;

            UPDATE cus_dec_containers cdc
            SET cus_dec_id = cd.cus_dec_id,
                cus_dec_global_identity = cd.global_identity
            FROM cus_decs cd
            WHERE cdc.cus_dec_id IS NULL
            AND cdc.cus_dec_external_system_number = cd.cus_dec_external_system_number;

            UPDATE cus_dec_inspections cdi
            SET cus_dec_id = cd.cus_dec_id
            FROM cus_decs cd
            WHERE cdi.cus_dec_id IS NULL
            AND cdi.cus_dec_external_system_number = cd.cus_dec_external_system_number;

            UPDATE cus_dec_taxes cdt
            SET cus_dec_id = cd.cus_dec_id
            FROM cus_decs cd
            WHERE cdt.cus_dec_id IS NULL
            AND cdt.cus_dec_external_system_number = cd.cus_dec_external_system_number;

            UPDATE cus_dec_inspection_section_tab cst
            SET cus_dec_id = cd.cus_dec_id
            FROM cus_decs cd
            WHERE cst.cus_dec_id IS NULL
            AND cst.cus_dec_external_system_number = cd.cus_dec_external_system_number;
        END;
        $$;
        ");

        }
    }
}
