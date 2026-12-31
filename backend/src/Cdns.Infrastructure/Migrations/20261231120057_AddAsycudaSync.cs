using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cdns.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddAsycudaSync : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_cus_dec_containers_cus_dec_external_system_number_container",
                table: "cus_dec_containers");

            migrationBuilder.DropIndex(
                name: "ix_cus_dec_container_statuses_external_system_number_container",
                table: "cus_dec_container_statuses");

            // A missing inspection value counts as 0, as in the legacy system.
            migrationBuilder.Sql("UPDATE cus_dec_inspections SET value = 0 WHERE value IS NULL;");

            migrationBuilder.AlterColumn<decimal>(
                name: "value",
                table: "cus_dec_inspections",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,2)",
                oldPrecision: 18,
                oldScale: 2,
                oldNullable: true);

            migrationBuilder.AddColumn<string>(
                name: "source",
                table: "cus_dec_containers",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "main");

            // Existing rows: the key size tells the source. KEY_RNK (main) is a small rank, at most
            // 300 in production data; INSTANCE_ID (dispatch) is an Oracle row id, 1,000,000 and up.
            migrationBuilder.Sql("UPDATE cus_dec_containers SET source = 'dispatch' WHERE container_key >= 1000;");

            // The 'main' default was only for existing rows. Without it, a sync batch with no
            // Source fails instead of silently becoming 'main'.
            migrationBuilder.Sql("ALTER TABLE cus_dec_containers ALTER COLUMN source DROP DEFAULT;");

            migrationBuilder.CreateIndex(
                name: "ix_cus_dec_containers_cus_dec_external_system_number_source_co",
                table: "cus_dec_containers",
                columns: new[] { "cus_dec_external_system_number", "source", "container_key" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_cus_dec_containers_source",
                table: "cus_dec_containers",
                sql: "source IN ('main', 'dispatch')");

            migrationBuilder.CreateIndex(
                name: "ix_cus_dec_container_statuses_external_system_number_container",
                table: "cus_dec_container_statuses",
                columns: new[] { "external_system_number", "container_status_number", "container_number" },
                unique: true);

            // The 10 sync functions, copied from Persistence/Sql/Functions/*.sql. EF does not
            // generate these. To change one, update its .sql file and add a new migration.

            // Old databases may still have this earlier signature; keep only one version.
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS sync_cus_dec(jsonb, timestamp without time zone);");

            migrationBuilder.Sql(@"
CREATE OR REPLACE FUNCTION sync_cus_dec_item(p_rows jsonb, p_now timestamp with time zone)
RETURNS void
LANGUAGE plpgsql
AS $$
BEGIN
    WITH source AS (
        SELECT
            (elem->>'CusDecExternalSystemNumber')::bigint AS cus_dec_external_system_number,
            (elem->>'CusDecItemNumber')::int               AS cus_dec_item_number,
            (elem->>'HsCode')                               AS hs_code,
            (elem->>'Description')                          AS description,
            (elem->>'Quantity')                             AS quantity,
            (elem->>'TotalValue')::numeric                  AS total_value,
            (elem->>'UnitPrice')::numeric                   AS unit_price,
            (elem->>'BlNumber')                              AS bl_number,
            (elem->>'GlobalIdentity')::uuid                 AS global_identity,
            ord
        FROM jsonb_array_elements(p_rows) WITH ORDINALITY AS t(elem, ord)
    ),
    deduped AS (
        SELECT DISTINCT ON (cus_dec_external_system_number, cus_dec_item_number) *
        FROM source
        ORDER BY cus_dec_external_system_number, cus_dec_item_number, ord ASC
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
    INSERT INTO cus_dec_items (
        cus_dec_id, cus_dec_global_identity, global_identity,
        hs_code, description, quantity, total_value, unit_price,
        cus_dec_external_system_number, cus_dec_item_number, bl_number,
        last_sync_date
    )
    SELECT
        r.cus_dec_id, r.cus_dec_global_identity, r.global_identity,
        r.hs_code, r.description, r.quantity, r.total_value, r.unit_price,
        r.cus_dec_external_system_number, r.cus_dec_item_number, r.bl_number,
        p_now
    FROM resolved r
    ON CONFLICT (cus_dec_external_system_number, cus_dec_item_number) DO UPDATE SET
        unit_price              = EXCLUDED.unit_price,
        bl_number               = EXCLUDED.bl_number,
        cus_dec_id               = COALESCE(cus_dec_items.cus_dec_id, EXCLUDED.cus_dec_id),
        cus_dec_global_identity  = COALESCE(cus_dec_items.cus_dec_global_identity, EXCLUDED.cus_dec_global_identity),
        last_sync_date           = EXCLUDED.last_sync_date;
END;
$$;
");

            migrationBuilder.Sql(@"
CREATE OR REPLACE FUNCTION sync_cus_dec_container(p_rows jsonb, p_now timestamp with time zone)
RETURNS void
LANGUAGE plpgsql
AS $$
BEGIN
    WITH source AS (
        SELECT
            (elem->>'CusDecExternalSystemNumber')::bigint AS cus_dec_external_system_number,
            (elem->>'Source')                               AS source,
            (elem->>'ContainerKey')::int                  AS container_key,
            (elem->>'Container')                            AS container,
            (elem->>'Location')                             AS location,
            (elem->>'CurrentStatus')                        AS current_status,
            (elem->>'Type')                                 AS type,
            (elem->>'Vessel')                                AS vessel,
            (elem->>'ArrivalDate')::timestamptz             AS arrival_date,
            COALESCE((elem->>'ContainerPassNumber')::int, 0) AS container_pass_number,
            (elem->>'GlobalIdentity')::uuid                 AS global_identity,
            ord
        FROM jsonb_array_elements(p_rows) WITH ORDINALITY AS t(elem, ord)
    ),
    deduped AS (
        SELECT DISTINCT ON (cus_dec_external_system_number, source, container_key) *
        FROM source
        ORDER BY cus_dec_external_system_number, source, container_key, ord DESC
    ),
    resolved AS (
        SELECT
            d.*,
            cd.cus_dec_id      AS cus_dec_id,
            cd.global_identity AS cus_dec_global_identity
        FROM deduped d
        LEFT JOIN cus_decs cd
            ON cd.cus_dec_external_system_number = d.cus_dec_external_system_number
    )
    -- Note: size and voyage are deliberately never referenced here, on insert or
    -- update. Legacy always set them to NULL (no Oracle source exists for either),
    -- and on update legacy's MERGE overwrote voyage with NULL every time — harmless
    -- only by coincidence, since nothing ever populated it. We simply don't touch
    -- either column, so a value set by any other means can never be clobbered here.
    INSERT INTO cus_dec_containers (
        cus_dec_id, cus_dec_global_identity, global_identity,
        container, location, current_status, type, vessel, arrival_date,
        cus_dec_external_system_number, source, container_key, container_pass_number,
        last_sync_date
    )
    SELECT
        r.cus_dec_id, r.cus_dec_global_identity, r.global_identity,
        r.container, r.location, r.current_status, r.type, r.vessel, r.arrival_date,
        r.cus_dec_external_system_number, r.source, r.container_key, r.container_pass_number,
        p_now
    FROM resolved r
    ON CONFLICT (cus_dec_external_system_number, source, container_key) DO UPDATE SET
        location               = EXCLUDED.location,
        current_status          = EXCLUDED.current_status,
        arrival_date             = EXCLUDED.arrival_date,
        vessel                   = EXCLUDED.vessel,
        container_pass_number    = EXCLUDED.container_pass_number,
        cus_dec_id               = COALESCE(cus_dec_containers.cus_dec_id, EXCLUDED.cus_dec_id),
        cus_dec_global_identity  = COALESCE(cus_dec_containers.cus_dec_global_identity, EXCLUDED.cus_dec_global_identity),
        last_sync_date           = EXCLUDED.last_sync_date;

    -- Reconciliation: fix up any previously-orphaned CusDecContainerStatus rows
    -- whose parent container just got synced (a status event can arrive from
    -- Oracle before its container row does, same race as CusDec/CusDecItem).
    UPDATE cus_dec_container_statuses ccs
    SET cus_dec_container_id = cdc.cus_dec_container_id
    FROM cus_dec_containers cdc
    WHERE ccs.cus_dec_container_id IS NULL
      AND ccs.cus_dec_external_system_number = cdc.cus_dec_external_system_number
      AND ccs.container_number = cdc.container;
END;
$$;
");

            migrationBuilder.Sql(@"
CREATE OR REPLACE FUNCTION sync_cus_dec_container_status(p_rows jsonb, p_now timestamp with time zone)
RETURNS void
LANGUAGE plpgsql
AS $$
BEGIN
    -- Key is widened to (external_system_number, container_status_number,
    -- container_number) — legacy keyed only on the first two, which meant one
    -- dispatch event covering several containers silently kept just one of them
    -- (ROW_NUMBER() ... ORDER BY (SELECT NULL)). Adding container_number keeps
    -- every genuinely distinct container's status event instead of discarding it.
    --
    -- KNOWN LIMITATION (carried over from legacy, not introduced here): rows can
    -- come from two different Oracle sources (container-pass vs dispatch flows),
    -- each with their own IED_ID/DOC_VER numbering. If those ranges ever overlap
    -- across flows, this key alone won't prevent a cross-flow collision. No
    -- discriminator column exists to fully close this, same as legacy.
    WITH source AS (
        SELECT
            (elem->>'CusDecExternalSystemNumber')::bigint AS cus_dec_external_system_number,
            (elem->>'ContainerNumber')                      AS container_number,
            (elem->>'Status')                                AS status,
            (elem->>'Description')                           AS description,
            (elem->>'StatusDateTime')::timestamptz          AS status_date_time,
            (elem->>'ExternalSystemNumber')::bigint         AS external_system_number,
            (elem->>'ContainerStatusNumber')::int           AS container_status_number,
            ord
        FROM jsonb_array_elements(p_rows) WITH ORDINALITY AS t(elem, ord)
    ),
    deduped AS (
        SELECT DISTINCT ON (external_system_number, container_status_number, container_number) *
        FROM source
        ORDER BY external_system_number, container_status_number, container_number, ord DESC
    ),
    resolved AS (
        SELECT
            d.*,
            cdc.cus_dec_container_id AS cus_dec_container_id
        FROM deduped d
        -- One container can have several rows (one per source, and one per repeat dispatch).
        -- Pick exactly one: the 'main' row, otherwise the oldest row. A plain join would
        -- return the status twice, and ON CONFLICT rejects the whole batch (error 21000).
        LEFT JOIN LATERAL (
            SELECT c.cus_dec_container_id
            FROM cus_dec_containers c
            WHERE c.cus_dec_external_system_number = d.cus_dec_external_system_number
              AND c.container = d.container_number
            ORDER BY (c.source = 'main') DESC, c.cus_dec_container_id
            LIMIT 1
        ) cdc ON true
    )
    INSERT INTO cus_dec_container_statuses (
        cus_dec_container_id, status, description, status_date_time,
        cus_dec_external_system_number, container_number,
        external_system_number, container_status_number, last_sync_date
    )
    SELECT
        r.cus_dec_container_id, r.status, r.description, r.status_date_time,
        r.cus_dec_external_system_number, r.container_number,
        r.external_system_number, r.container_status_number, p_now
    FROM resolved r
    ON CONFLICT (external_system_number, container_status_number, container_number) DO UPDATE SET
        status                       = EXCLUDED.status,
        description                  = EXCLUDED.description,
        status_date_time             = EXCLUDED.status_date_time,
        cus_dec_external_system_number = EXCLUDED.cus_dec_external_system_number,
        -- The row picked above wins, so a status first linked to a dispatch row moves to the
        -- 'main' row once that exists. An existing link is never cleared.
        cus_dec_container_id         = COALESCE(EXCLUDED.cus_dec_container_id, cus_dec_container_statuses.cus_dec_container_id),
        last_sync_date               = EXCLUDED.last_sync_date;
END;
$$;
");

            migrationBuilder.Sql(@"
CREATE OR REPLACE FUNCTION sync_cus_dec_inspection(p_rows jsonb, p_now timestamp with time zone)
RETURNS void
LANGUAGE plpgsql
AS $$
BEGIN
    WITH source AS (
        SELECT
            (elem->>'CusDecExternalSystemNumber')::bigint    AS cus_dec_external_system_number,
            (elem->>'InspectionInstanceId')::bigint           AS inspection_instance_id,
            TRUNC((elem->>'KeyFrdNumber')::numeric)::int      AS key_frd_number,
            elem->>'IssueCode'                                AS issue_code,
            elem->>'Description'                              AS description,
            COALESCE((elem->>'Value')::numeric(18,2), 0)      AS value,
            elem->>'FrdNfr'                                   AS frd_nfr,
            elem->>'FrdUni'                                   AS frd_uni,
            elem->>'FrdUbr'                                   AS frd_ubr,
            ord
        FROM jsonb_array_elements(p_rows) WITH ORDINALITY AS t(elem, ord)
    ),
    deduped AS (
        SELECT DISTINCT ON (cus_dec_external_system_number, inspection_instance_id, key_frd_number) *
        FROM source
        ORDER BY cus_dec_external_system_number, inspection_instance_id, key_frd_number, ord DESC
    ),
    resolved AS (
        SELECT
            d.*,
            cd.cus_dec_id AS cus_dec_id
        FROM deduped d
        LEFT JOIN cus_decs cd
            ON cd.cus_dec_external_system_number = d.cus_dec_external_system_number
    )
    INSERT INTO cus_dec_inspections (
        cus_dec_external_system_number, inspection_instance_id, key_frd_number,
        issue_code, description, value, frd_nfr, frd_uni, frd_ubr,
        cus_dec_id, last_sync_date_time
    )
    SELECT
        r.cus_dec_external_system_number, r.inspection_instance_id, r.key_frd_number,
        r.issue_code, r.description, r.value, r.frd_nfr, r.frd_uni, r.frd_ubr,
        r.cus_dec_id, p_now
    FROM resolved r
    ON CONFLICT (cus_dec_external_system_number, inspection_instance_id, key_frd_number)
    DO UPDATE SET
        issue_code           = EXCLUDED.issue_code,
        description          = EXCLUDED.description,
        value                = EXCLUDED.value,
        frd_nfr              = EXCLUDED.frd_nfr,
        frd_uni              = EXCLUDED.frd_uni,
        frd_ubr              = EXCLUDED.frd_ubr,
        cus_dec_id           = COALESCE(cus_dec_inspections.cus_dec_id, EXCLUDED.cus_dec_id),
        last_sync_date_time  = EXCLUDED.last_sync_date_time;
END;
$$;
");

            migrationBuilder.Sql(@"
CREATE OR REPLACE FUNCTION sync_cus_dec_tax(p_rows jsonb, p_now timestamp with time zone)
RETURNS void
LANGUAGE plpgsql
AS $$
BEGIN
    WITH source AS (
        SELECT
            (elem->>'CusDecExternalSystemNumber')::bigint     AS cus_dec_external_system_number,
            (elem->>'ItemNumber')::int                          AS item_number,
            (elem->>'TaxRank')::int                             AS tax_rank,
            elem->>'TaxCode'                                   AS tax_code,
            COALESCE((elem->>'TaxAmount')::numeric(18,2), 0)   AS tax_amount,
            ord
        FROM jsonb_array_elements(p_rows) WITH ORDINALITY AS t(elem, ord)
    ),
    deduped AS (
        SELECT DISTINCT ON (cus_dec_external_system_number, item_number, tax_rank) *
        FROM source
        ORDER BY cus_dec_external_system_number, item_number, tax_rank, ord DESC
    ),
    resolved AS (
        SELECT
            d.*,
            cd.cus_dec_id AS cus_dec_id
        FROM deduped d
        LEFT JOIN cus_decs cd
            ON cd.cus_dec_external_system_number = d.cus_dec_external_system_number
    )
    INSERT INTO cus_dec_taxes (
        cus_dec_external_system_number, item_number, tax_rank,
        tax_code, tax_amount, cus_dec_id, last_sync_date
    )
    SELECT
        r.cus_dec_external_system_number, r.item_number, r.tax_rank,
        r.tax_code, r.tax_amount, r.cus_dec_id, p_now
    FROM resolved r
    ON CONFLICT (cus_dec_external_system_number, item_number, tax_rank)
    DO UPDATE SET
        tax_code       = EXCLUDED.tax_code,
        tax_amount     = EXCLUDED.tax_amount,
        cus_dec_id     = COALESCE(cus_dec_taxes.cus_dec_id, EXCLUDED.cus_dec_id),
        last_sync_date = EXCLUDED.last_sync_date;
END;
$$;
");

            migrationBuilder.Sql(@"
CREATE OR REPLACE FUNCTION sync_cus_dec_inspection_section_tab(p_rows jsonb, p_now timestamp with time zone)
RETURNS void
LANGUAGE plpgsql
AS $$
BEGIN
    WITH source AS (
        SELECT
            (elem->>'CusDecExternalSystemNumber')::bigint   AS cus_dec_external_system_number,
            (elem->>'InsTabExternalSystemNumber')::bigint   AS ins_tab_external_system_number,
            (elem->>'KeySecNumber')::int                    AS key_sec_number,
            elem->>'SectionName'                            AS section_name,
            (elem->>'SectionDate')::timestamptz             AS section_date,
            ord
        FROM jsonb_array_elements(p_rows) WITH ORDINALITY AS t(elem, ord)
    ),
    deduped AS (
        SELECT DISTINCT ON (cus_dec_external_system_number, ins_tab_external_system_number, key_sec_number) *
        FROM source
        ORDER BY cus_dec_external_system_number, ins_tab_external_system_number, key_sec_number, ord DESC
    ),
    resolved AS (
        SELECT
            d.*,
            cd.cus_dec_id AS cus_dec_id
        FROM deduped d
        LEFT JOIN cus_decs cd
            ON cd.cus_dec_external_system_number = d.cus_dec_external_system_number
    )
    INSERT INTO cus_dec_inspection_section_tab (
        cus_dec_external_system_number, ins_tab_external_system_number, key_sec_number,
        section_name, section_date, cus_dec_id, last_sync_date_time
    )
    SELECT
        r.cus_dec_external_system_number, r.ins_tab_external_system_number, r.key_sec_number,
        r.section_name, r.section_date, r.cus_dec_id, p_now
    FROM resolved r
    ON CONFLICT (cus_dec_external_system_number, ins_tab_external_system_number, key_sec_number)
    DO UPDATE SET
        section_name        = EXCLUDED.section_name,
        section_date         = EXCLUDED.section_date,
        cus_dec_id           = COALESCE(cus_dec_inspection_section_tab.cus_dec_id, EXCLUDED.cus_dec_id),
        last_sync_date_time  = EXCLUDED.last_sync_date_time;
END;
$$;
");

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
        -- status is in the key, so it is never updated; cus_dec_status_number is set on insert only (legacy parity).
        description             = EXCLUDED.description,
        status_date_time        = EXCLUDED.status_date_time,
        cus_dec_id              = COALESCE(cus_dec_inspect_statuses.cus_dec_id, EXCLUDED.cus_dec_id),
        cus_dec_global_identity = COALESCE(cus_dec_inspect_statuses.cus_dec_global_identity, EXCLUDED.cus_dec_global_identity),
        last_sync_date_time     = EXCLUDED.last_sync_date_time;
END;
$$;
");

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
            (elem->>'CusDecDate')::timestamptz                   AS cus_dec_date,
            (elem->>'Origin')                                  AS origin,
            (elem->>'OfficeCode')                              AS office_code,
            (elem->>'ReleaseDate')::timestamptz                  AS release_date,
            (elem->>'RegistrationDate')::timestamptz             AS registration_date,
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

    -- Reconciliation: fix up any previously-orphaned CusDecItem rows whose
    -- parent CusDec just got synced (parent may arrive after a child, since
    -- each table syncs independently on its own schedule/window).
    UPDATE cus_dec_items ci
    SET cus_dec_id = cd.cus_dec_id,
        cus_dec_global_identity = cd.global_identity
    FROM cus_decs cd
    WHERE ci.cus_dec_id IS NULL
      AND ci.cus_dec_external_system_number = cd.cus_dec_external_system_number;

    -- Reconciliation: same idea, for CusDecContainer rows that arrived before
    -- their parent CusDec did.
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

        -- Reconciliation: same idea, for CusDecTax rows that arrived before
    -- their parent CusDec did.
    UPDATE cus_dec_taxes cdt
    SET cus_dec_id = cd.cus_dec_id
    FROM cus_decs cd
    WHERE cdt.cus_dec_id IS NULL
      AND cdt.cus_dec_external_system_number = cd.cus_dec_external_system_number;

    -- Reconciliation: same idea, for CusDecInspectionSectionTab rows that
    -- arrived before their parent CusDec did.
    UPDATE cus_dec_inspection_section_tab cst
    SET cus_dec_id = cd.cus_dec_id
    FROM cus_decs cd
    WHERE cst.cus_dec_id IS NULL
      AND cst.cus_dec_external_system_number = cd.cus_dec_external_system_number;


        -- Reconciliation: same idea, for CusDecStatus rows that arrived before
    -- their parent CusDec did.
    UPDATE cus_dec_statuses cs
    SET cus_dec_id = cd.cus_dec_id,
        cus_dec_global_identity = cd.global_identity
    FROM cus_decs cd
    WHERE cs.cus_dec_id IS NULL
      AND cs.cus_dec_external_system_number = cd.cus_dec_external_system_number;

    -- Reconciliation: same idea, for CusDecInspectStatus rows that arrived
    -- before their parent CusDec did.
    UPDATE cus_dec_inspect_statuses cis
    SET cus_dec_id = cd.cus_dec_id,
        cus_dec_global_identity = cd.global_identity
    FROM cus_decs cd
    WHERE cis.cus_dec_id IS NULL
      AND cis.cus_dec_external_system_number = cd.cus_dec_external_system_number;
    
END;
$$;
");

            migrationBuilder.Sql(@"
CREATE OR REPLACE FUNCTION sync_cus_dec_payment_summary(p_rows jsonb, p_now timestamp with time zone)
RETURNS void
LANGUAGE plpgsql
AS $$
BEGIN
    WITH source AS (
        SELECT
            COALESCE(elem->>'DeclarantTinNumber', '')              AS raw_declarant,
            COALESCE(elem->>'ConsigneeTinNumber', '')              AS raw_consignee,
            COALESCE((elem->>'TotalCif')::numeric(28,2), 0)        AS total_cif,
            COALESCE((elem->>'TotalTaxPaid')::numeric(28,2), 0)    AS total_tax_paid,
            COALESCE((elem->>'InspectionRecoveries')::numeric(28,2), 0) AS inspection_recoveries,
            ord
        FROM jsonb_array_elements(p_rows) WITH ORDINALITY AS t(elem, ord)
    ),
    -- Exact repeats of the same raw pair (e.g. a repeated page): last one wins.
    deduped AS (
        SELECT DISTINCT ON (raw_declarant, raw_consignee) *
        FROM source
        ORDER BY raw_declarant, raw_consignee, ord DESC
    ),
    -- Pairs that differ only by case or trailing spaces are one trader: add them up.
    grouped AS (
        SELECT
            upper(rtrim(raw_declarant))  AS declarant_tin_number,
            upper(rtrim(raw_consignee))  AS consignee_tin_number,
            SUM(total_cif)               AS total_cif,
            SUM(total_tax_paid)          AS total_tax_paid,
            SUM(inspection_recoveries)   AS inspection_recoveries
        FROM deduped
        GROUP BY upper(rtrim(raw_declarant)), upper(rtrim(raw_consignee))
    )
    INSERT INTO cus_dec_payment_summaries (
        declarant_tin_number, consignee_tin_number,
        total_cif, total_tax_paid, inspection_recoveries,
        last_sync_date_time
    )
    SELECT
        g.declarant_tin_number, g.consignee_tin_number,
        g.total_cif, g.total_tax_paid, g.inspection_recoveries,
        p_now
    FROM grouped g
    ON CONFLICT (declarant_tin_number, consignee_tin_number)
    DO UPDATE SET
        total_cif             = EXCLUDED.total_cif,
        total_tax_paid        = EXCLUDED.total_tax_paid,
        inspection_recoveries = EXCLUDED.inspection_recoveries,
        last_sync_date_time   = EXCLUDED.last_sync_date_time;
END;
$$;
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Functions first: they read and write the columns changed below.
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS sync_cus_dec_payment_summary(jsonb, timestamp with time zone);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS sync_cus_dec(jsonb, timestamp with time zone);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS sync_cus_dec_inspect_status(jsonb, timestamp with time zone);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS sync_cus_dec_status(jsonb, timestamp with time zone);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS sync_cus_dec_inspection_section_tab(jsonb, timestamp with time zone);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS sync_cus_dec_tax(jsonb, timestamp with time zone);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS sync_cus_dec_inspection(jsonb, timestamp with time zone);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS sync_cus_dec_container_status(jsonb, timestamp with time zone);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS sync_cus_dec_container(jsonb, timestamp with time zone);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS sync_cus_dec_item(jsonb, timestamp with time zone);");

            // The two old unique indexes are narrower. If the sync has since stored rows that only
            // the new ones allow, creating them fails and the whole Down is rolled back; no row is
            // deleted. Inspection values that Up set to 0 stay 0.
            migrationBuilder.DropIndex(
                name: "ix_cus_dec_containers_cus_dec_external_system_number_source_co",
                table: "cus_dec_containers");

            migrationBuilder.DropCheckConstraint(
                name: "ck_cus_dec_containers_source",
                table: "cus_dec_containers");

            migrationBuilder.DropIndex(
                name: "ix_cus_dec_container_statuses_external_system_number_container",
                table: "cus_dec_container_statuses");

            migrationBuilder.DropColumn(
                name: "source",
                table: "cus_dec_containers");

            migrationBuilder.AlterColumn<decimal>(
                name: "value",
                table: "cus_dec_inspections",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,2)",
                oldPrecision: 18,
                oldScale: 2,
                oldDefaultValue: 0m);

            migrationBuilder.CreateIndex(
                name: "ix_cus_dec_containers_cus_dec_external_system_number_container",
                table: "cus_dec_containers",
                columns: new[] { "cus_dec_external_system_number", "container_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_cus_dec_container_statuses_external_system_number_container",
                table: "cus_dec_container_statuses",
                columns: new[] { "external_system_number", "container_status_number" },
                unique: true);
        }
    }
}
