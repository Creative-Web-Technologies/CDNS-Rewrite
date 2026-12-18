using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cdns.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddCusDecContainerSource : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_cus_dec_containers_cus_dec_external_system_number_container",
                table: "cus_dec_containers");

            migrationBuilder.AddColumn<string>(
                name: "source",
                table: "cus_dec_containers",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "main");

            migrationBuilder.CreateIndex(
                name: "ix_cus_dec_containers_cus_dec_external_system_number_source_co",
                table: "cus_dec_containers",
                columns: new[] { "cus_dec_external_system_number", "source", "container_key" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_cus_dec_containers_source",
                table: "cus_dec_containers",
                sql: "source IN ('main', 'dispatch')");
        
            // Back-fill existing rows from the key size: KEY_RNK (main) is a small rank (max 300 in
    // production data), INSTANCE_ID (dispatch) is an Oracle row id (1,000,000+ in production).
    // A no-op on an empty table.
    migrationBuilder.Sql("UPDATE cus_dec_containers SET source = 'dispatch' WHERE container_key >= 1000;");

    // The 'main' default above was only for back-filling. Drop it so a missing Source in a
    // sync batch fails loudly instead of silently becoming 'main'.
    migrationBuilder.Sql("ALTER TABLE cus_dec_containers ALTER COLUMN source DROP DEFAULT;");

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

        UPDATE cus_dec_container_statuses ccs
        SET cus_dec_container_id = cdc.cus_dec_container_id
        FROM cus_dec_containers cdc
        WHERE ccs.cus_dec_container_id IS NULL
        AND ccs.cus_dec_external_system_number = cdc.cus_dec_external_system_number
        AND ccs.container_number = cdc.container;
    END;
    $$;
    ");
        
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
                migrationBuilder.Sql(@"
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

            UPDATE cus_dec_container_statuses ccs
            SET cus_dec_container_id = cdc.cus_dec_container_id
            FROM cus_dec_containers cdc
            WHERE ccs.cus_dec_container_id IS NULL
            AND ccs.cus_dec_external_system_number = cdc.cus_dec_external_system_number
            AND ccs.container_number = cdc.container;
        END;
        $$;
        ");

            migrationBuilder.DropIndex(
                name: "ix_cus_dec_containers_cus_dec_external_system_number_source_co",
                table: "cus_dec_containers");

            migrationBuilder.DropCheckConstraint(
                name: "ck_cus_dec_containers_source",
                table: "cus_dec_containers");

            migrationBuilder.DropColumn(
                name: "source",
                table: "cus_dec_containers");

            migrationBuilder.CreateIndex(
                name: "ix_cus_dec_containers_cus_dec_external_system_number_container",
                table: "cus_dec_containers",
                columns: new[] { "cus_dec_external_system_number", "container_key" },
                unique: true);
        }
    }
}
