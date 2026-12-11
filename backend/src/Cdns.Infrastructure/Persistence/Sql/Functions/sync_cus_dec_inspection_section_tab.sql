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