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