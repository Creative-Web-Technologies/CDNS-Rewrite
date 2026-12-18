using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cdns.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddCusDecPaymentSummarySyncFunction : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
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
            deduped AS (
                SELECT DISTINCT ON (raw_declarant, raw_consignee) *
                FROM source
                ORDER BY raw_declarant, raw_consignee, ord DESC
            ),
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
        migrationBuilder.Sql("DROP FUNCTION IF EXISTS sync_cus_dec_payment_summary(jsonb, timestamp with time zone);");
        }
    }
}
