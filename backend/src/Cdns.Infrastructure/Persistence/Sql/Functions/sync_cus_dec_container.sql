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