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