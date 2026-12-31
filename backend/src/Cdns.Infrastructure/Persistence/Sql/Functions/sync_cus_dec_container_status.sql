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