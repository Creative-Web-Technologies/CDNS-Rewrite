using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Cdns.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddCusDecContainerSyncSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // --- from AddCusDecCompletion ---
            migrationBuilder.DropIndex(
                name: "IX_CusDec_Consignee_Tabs",
                table: "cus_decs");

            migrationBuilder.DropIndex(
                name: "IX_CusDec_Declarant_Tabs",
                table: "cus_decs");

            migrationBuilder.AddColumn<long>(
                name: "consignee_completed_by_id",
                table: "cus_decs",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "consignee_completed_date_time",
                table: "cus_decs",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "declarant_completed_by_id",
                table: "cus_decs",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "declarant_completed_date_time",
                table: "cus_decs",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_cus_decs_consignee_company_id_consignee_completed_date_time",
                table: "cus_decs",
                columns: new[] { "consignee_company_id", "consignee_completed_date_time" },
                descending: new[] { false, true },
                filter: "consignee_claimed_by_id IS NOT NULL AND consignee_disclaimed_by_id IS NULL AND consignee_completed_date_time IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_cus_decs_consignee_company_id_consignee_disclaimed_date_time",
                table: "cus_decs",
                columns: new[] { "consignee_company_id", "consignee_disclaimed_date_time" },
                descending: new[] { false, true },
                filter: "consignee_disclaimed_by_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_cus_decs_consignee_company_id_cus_dec_date",
                table: "cus_decs",
                columns: new[] { "consignee_company_id", "cus_dec_date" },
                descending: new[] { false, true },
                filter: "consignee_claimed_by_id IS NOT NULL AND consignee_disclaimed_by_id IS NULL AND consignee_completed_date_time IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_cus_decs_consignee_company_id_cus_dec_date1",
                table: "cus_decs",
                columns: new[] { "consignee_company_id", "cus_dec_date" },
                descending: new[] { false, true },
                filter: "consignee_claimed_by_id IS NULL AND consignee_disclaimed_by_id IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_cus_decs_declarant_company_id_cus_dec_date",
                table: "cus_decs",
                columns: new[] { "declarant_company_id", "cus_dec_date" },
                descending: new[] { false, true },
                filter: "declarant_claimed_by_id IS NOT NULL AND declarant_disclaimed_by_id IS NULL AND declarant_completed_date_time IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_cus_decs_declarant_company_id_cus_dec_date1",
                table: "cus_decs",
                columns: new[] { "declarant_company_id", "cus_dec_date" },
                descending: new[] { false, true },
                filter: "declarant_claimed_by_id IS NULL AND declarant_disclaimed_by_id IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_cus_decs_declarant_company_id_declarant_completed_date_time",
                table: "cus_decs",
                columns: new[] { "declarant_company_id", "declarant_completed_date_time" },
                descending: new[] { false, true },
                filter: "declarant_claimed_by_id IS NOT NULL AND declarant_disclaimed_by_id IS NULL AND declarant_completed_date_time IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_cus_decs_declarant_company_id_declarant_disclaimed_date_time",
                table: "cus_decs",
                columns: new[] { "declarant_company_id", "declarant_disclaimed_date_time" },
                descending: new[] { false, true },
                filter: "declarant_disclaimed_by_id IS NOT NULL");

            // --- from AddContainerStatusMappings ---
            migrationBuilder.CreateTable(
                name: "container_status_mappings",
                columns: table => new
                {
                    container_status_mapping_id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    asycuda_status = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    asycuda_description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    cdns_status = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    cdns_description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    is_show = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    asycuda_status_key = table.Column<string>(type: "text", nullable: false, computedColumnSql: "lower(btrim(asycuda_status))", stored: true),
                    asycuda_description_key = table.Column<string>(type: "text", nullable: false, computedColumnSql: "lower(btrim(asycuda_description))", stored: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_container_status_mappings", x => x.container_status_mapping_id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_container_status_mappings_asycuda_status_key_asycuda_descri",
                table: "container_status_mappings",
                columns: new[] { "asycuda_status_key", "asycuda_description_key" },
                unique: true);

            // --- from ContainerStatusUniquePerContainer ---
            migrationBuilder.DropIndex(
                name: "ix_cus_dec_container_statuses_external_system_number_container",
                table: "cus_dec_container_statuses");

            migrationBuilder.CreateIndex(
                name: "ix_cus_dec_container_statuses_external_system_number_container",
                table: "cus_dec_container_statuses",
                columns: new[] { "external_system_number", "container_status_number", "container_number" },
                unique: true);

            // --- from AddCusDecSyncFunctions ---
            // Old databases may still have the pre-reset signature; remove it so only one version exists.
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS sync_cus_dec(jsonb, timestamp without time zone);");

            // Source of truth: Persistence/Sql/Functions/sync_cus_dec.sql
            migrationBuilder.Sql(@"
-- sync_cus_dec(p_rows jsonb, p_now timestamptz)
-- Upserts CusDec rows sent by CusDecSyncProcessor as a JSON array (one call per sync batch).
-- Dates are timestamptz: columns in cus_decs are timestamptz and the C# side sends UTC.
-- Also reconciles cus_dec_items / cus_dec_containers rows that arrived before their parent CusDec.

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
END;
$$;
");

            // Source of truth: Persistence/Sql/Functions/sync_cus_dec_item.sql
            migrationBuilder.Sql(@"
-- sync_cus_dec_item(p_rows jsonb, p_now timestamptz)
-- Upserts CusDecItem rows sent by CusDecItemSyncProcessor.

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

            // Source of truth: Persistence/Sql/Functions/sync_cus_dec_container.sql
            migrationBuilder.Sql(@"
-- sync_cus_dec_container(p_rows jsonb, p_now timestamptz)

CREATE OR REPLACE FUNCTION sync_cus_dec_container(p_rows jsonb, p_now timestamp with time zone)
RETURNS void
LANGUAGE plpgsql
AS $$
BEGIN
    WITH source AS (
        SELECT
            (elem->>'CusDecExternalSystemNumber')::bigint AS cus_dec_external_system_number,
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
        SELECT DISTINCT ON (cus_dec_external_system_number, container_key) *
        FROM source
        ORDER BY cus_dec_external_system_number, container_key, ord DESC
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
        cus_dec_external_system_number, container_key, container_pass_number,
        last_sync_date
    )
    SELECT
        r.cus_dec_id, r.cus_dec_global_identity, r.global_identity,
        r.container, r.location, r.current_status, r.type, r.vessel, r.arrival_date,
        r.cus_dec_external_system_number, r.container_key, r.container_pass_number,
        p_now
    FROM resolved r
    ON CONFLICT (cus_dec_external_system_number, container_key) DO UPDATE SET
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

            // Source of truth: Persistence/Sql/Functions/sync_cus_dec_container_status.sql
            migrationBuilder.Sql(@"
-- sync_cus_dec_container_status(p_rows jsonb, p_now timestamptz)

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
        LEFT JOIN cus_dec_containers cdc
            ON cdc.cus_dec_external_system_number = d.cus_dec_external_system_number
           AND cdc.container = d.container_number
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
        cus_dec_container_id         = COALESCE(cus_dec_container_statuses.cus_dec_container_id, EXCLUDED.cus_dec_container_id),
        last_sync_date               = EXCLUDED.last_sync_date;
END;
$$;
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // --- reverse of AddCusDecSyncFunctions ---
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS sync_cus_dec_container_status(jsonb, timestamp with time zone);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS sync_cus_dec_container(jsonb, timestamp with time zone);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS sync_cus_dec_item(jsonb, timestamp with time zone);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS sync_cus_dec(jsonb, timestamp with time zone);");

            // --- reverse of ContainerStatusUniquePerContainer ---
            migrationBuilder.DropIndex(
                name: "ix_cus_dec_container_statuses_external_system_number_container",
                table: "cus_dec_container_statuses");

            migrationBuilder.CreateIndex(
                name: "ix_cus_dec_container_statuses_external_system_number_container",
                table: "cus_dec_container_statuses",
                columns: new[] { "external_system_number", "container_status_number" },
                unique: true);

            // --- reverse of AddContainerStatusMappings ---
            migrationBuilder.DropTable(
                name: "container_status_mappings");

            // --- reverse of AddCusDecCompletion ---
            migrationBuilder.DropIndex(
                name: "ix_cus_decs_consignee_company_id_consignee_completed_date_time",
                table: "cus_decs");

            migrationBuilder.DropIndex(
                name: "ix_cus_decs_consignee_company_id_consignee_disclaimed_date_time",
                table: "cus_decs");

            migrationBuilder.DropIndex(
                name: "ix_cus_decs_consignee_company_id_cus_dec_date",
                table: "cus_decs");

            migrationBuilder.DropIndex(
                name: "ix_cus_decs_consignee_company_id_cus_dec_date1",
                table: "cus_decs");

            migrationBuilder.DropIndex(
                name: "ix_cus_decs_declarant_company_id_cus_dec_date",
                table: "cus_decs");

            migrationBuilder.DropIndex(
                name: "ix_cus_decs_declarant_company_id_cus_dec_date1",
                table: "cus_decs");

            migrationBuilder.DropIndex(
                name: "ix_cus_decs_declarant_company_id_declarant_completed_date_time",
                table: "cus_decs");

            migrationBuilder.DropIndex(
                name: "ix_cus_decs_declarant_company_id_declarant_disclaimed_date_time",
                table: "cus_decs");

            migrationBuilder.DropColumn(
                name: "consignee_completed_by_id",
                table: "cus_decs");

            migrationBuilder.DropColumn(
                name: "consignee_completed_date_time",
                table: "cus_decs");

            migrationBuilder.DropColumn(
                name: "declarant_completed_by_id",
                table: "cus_decs");

            migrationBuilder.DropColumn(
                name: "declarant_completed_date_time",
                table: "cus_decs");

            migrationBuilder.CreateIndex(
                name: "IX_CusDec_Consignee_Tabs",
                table: "cus_decs",
                columns: new[] { "consignee_company_id", "consignee_disclaimed_by_id", "consignee_claimed_by_id", "cus_dec_date" },
                descending: new[] { false, false, false, true });

            migrationBuilder.CreateIndex(
                name: "IX_CusDec_Declarant_Tabs",
                table: "cus_decs",
                columns: new[] { "declarant_company_id", "declarant_disclaimed_by_id", "declarant_claimed_by_id", "cus_dec_date" },
                descending: new[] { false, false, false, true });
        }
    }
}