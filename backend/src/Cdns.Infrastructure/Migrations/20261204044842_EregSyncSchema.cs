using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cdns.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class EregSyncSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "password_salt",
                table: "member_users",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "text");

            migrationBuilder.AlterColumn<string>(
                name: "password",
                table: "member_users",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "text");

            migrationBuilder.AddColumn<string>(
                name: "tin_raw",
                table: "companies",
                type: "character varying(45)",
                maxLength: 45,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_companies_e_reg_system_reference_number",
                table: "companies",
                column: "e_reg_system_reference_number",
                unique: true);

            migrationBuilder.Sql("""

            CREATE OR REPLACE FUNCTION sync_ereg_master_members(p_rows jsonb, p_now timestamptz)
            RETURNS TABLE (
                companies_inserted        integer,
                companies_updated         integer,
                members_inserted          integer,
                member_users_inserted     integer,
                mappings_inserted         integer,
                existing_members_skipped  integer,
                companies_not_in_ereg     integer)
            LANGUAGE plpgsql
            AS $$
            BEGIN
                -- 1. Incoming rows, one per eReg id.
                DROP TABLE IF EXISTS pg_temp.ereg_rows;
                CREATE TEMP TABLE ereg_rows ON COMMIT DROP AS
                SELECT DISTINCT ON ((e->>'EregId')::bigint)
                    (e->>'EregId')::bigint::text AS ereg_ref,
                    e->>'Email'                  AS email,
                    e->>'CompanyName'            AS company_name,
                    e->>'TinKey'                 AS tin_key,
                    e->>'TinRaw'                 AS tin_raw
                FROM jsonb_array_elements(p_rows) AS e
                ORDER BY (e->>'EregId')::bigint;

                CREATE INDEX ON ereg_rows (email);
                CREATE INDEX ON ereg_rows (ereg_ref);

                -- 2. Companies (A3). Status only set on INSERT, never on update (D2).
                --    Unchanged rows are not rewritten.
                WITH upserted AS (
                    INSERT INTO companies AS c
                        (company_name, tin_number, tin_raw, e_reg_system_reference_number,
                            company_status_enum, is_deleted)
                    SELECT r.company_name, r.tin_key, r.tin_raw, r.ereg_ref, 1 /* Active */, false
                    FROM ereg_rows r
                    ON CONFLICT (e_reg_system_reference_number) DO UPDATE
                        SET company_name = EXCLUDED.company_name,
                            tin_number   = EXCLUDED.tin_number,
                            tin_raw      = EXCLUDED.tin_raw
                        WHERE (c.company_name, c.tin_number, c.tin_raw)
                            IS DISTINCT FROM (EXCLUDED.company_name, EXCLUDED.tin_number, EXCLUDED.tin_raw)
                    RETURNING (xmax = 0) AS was_inserted
                )
                SELECT count(*) FILTER (WHERE was_inserted),
                    count(*) FILTER (WHERE NOT was_inserted)
                INTO companies_inserted, companies_updated
                FROM upserted;

                -- 3. Existing NORMAL members whose email is in eReg: skip and flag (D3).
                --    Never the legacy "half-promoted" state.
                SELECT count(DISTINCT r.email)
                INTO existing_members_skipped
                FROM ereg_rows r
                JOIN members m ON m.email = r.email AND m.is_deleted = false
                WHERE m.member_type <> 2;

                -- 4. New master members: one per email (A5, A11).
                WITH inserted AS (
                    INSERT INTO members
                        (first_name, email, notification_email, member_type,
                            default_subscription_type, is_deleted)
                    SELECT DISTINCT ON (r.email)
                        '', r.email, r.email, 2 /* CompanyMasterMember */, 1 /* legacy default */, false
                    FROM ereg_rows r
                    WHERE NOT EXISTS (SELECT 1 FROM members m
                                    WHERE m.email = r.email AND m.is_deleted = false)
                    ORDER BY r.email
                    ON CONFLICT (email) WHERE is_deleted = false DO NOTHING
                    RETURNING member_id
                )
                SELECT count(*) INTO members_inserted FROM inserted;

                -- 5. Logins for masters that don't have one yet (B1, C8).
                --    No password, no activation code, NotActive until eReg activation.
                WITH inserted AS (
                    INSERT INTO member_users
                        (member_id, user_name, password, password_salt, created_date_time,
                            activation_code, global_identity, last_otp_generated_date_time,
                            user_status_type, is_active_otp, member_type,
                            required_ereg_verification, is_wrong_attempt)
                    SELECT m.member_id, m.email, NULL, NULL, p_now,
                        0, gen_random_uuid(), p_now,
                        0 /* NotActive */, false, 2 /* CompanyMasterMember */,
                        true, false
                    FROM members m
                    WHERE m.is_deleted = false
                    AND m.member_type = 2
                    AND EXISTS (SELECT 1 FROM ereg_rows r WHERE r.email = m.email)
                    AND NOT EXISTS (SELECT 1 FROM member_users mu WHERE mu.member_id = m.member_id)
                    ON CONFLICT DO NOTHING
                    RETURNING member_id
                )
                SELECT count(*) INTO member_users_inserted FROM inserted;

                -- 6. Company <-> master links. Insert-only; existing (incl. soft-deleted)
                --    links are never changed (A6, D6).
                WITH inserted AS (
                    INSERT INTO company_member_mappings (company_id, member_id, is_deleted)
                    SELECT DISTINCT c.company_id, m.member_id, false
                    FROM ereg_rows r
                    JOIN companies c ON c.e_reg_system_reference_number = r.ereg_ref
                    JOIN members   m ON m.email = r.email
                                    AND m.is_deleted = false
                                    AND m.member_type = 2
                    ON CONFLICT (company_id, member_id) DO NOTHING
                    RETURNING 1
                )
                SELECT count(*) INTO mappings_inserted FROM inserted;

                -- 7. Companies whose eReg user is no longer active: report only (D1).
                SELECT count(*)
                INTO companies_not_in_ereg
                FROM companies c
                WHERE c.e_reg_system_reference_number IS NOT NULL
                AND NOT EXISTS (SELECT 1 FROM ereg_rows r
                                WHERE r.ereg_ref = c.e_reg_system_reference_number);

                -- 8. One result row with all the counts (B4).
                RETURN NEXT;
            END;
            $$;
            """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS sync_ereg_master_members(jsonb, timestamptz);");

            migrationBuilder.DropIndex(
                name: "ix_companies_e_reg_system_reference_number",
                table: "companies");

            migrationBuilder.DropColumn(
                name: "tin_raw",
                table: "companies");

            migrationBuilder.AlterColumn<string>(
                name: "password_salt",
                table: "member_users",
                type: "text",
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "password",
                table: "member_users",
                type: "text",
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);
        }
    }
}
