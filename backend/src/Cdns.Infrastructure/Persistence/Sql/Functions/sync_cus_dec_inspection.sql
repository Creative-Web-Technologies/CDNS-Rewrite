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