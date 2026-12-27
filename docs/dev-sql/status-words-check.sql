-- =============================================================================
-- status-words-check.sql
-- Read-only. Run before and after status-words-convert.sql and compare.
--
-- Must stay the same : cusdecs, containers, doc_rows, insp_rows, container_rows,
--                      mapping_rows, exited_cusdecs, cancelled_cusdecs
-- Must be 0 after    : doc_numbers, insp_numbers, mapping_numbers,
--                      mapping_bad_labels, disc_destinations, duplicate_mappings
-- =============================================================================

SELECT
  current_database()                                AS db,
  (SELECT count(*) FROM cus_decs)                   AS cusdecs,
  (SELECT count(*) FROM cus_dec_containers)         AS containers,
  (SELECT count(*) FROM cus_dec_statuses)           AS doc_rows,
  (SELECT count(*) FROM cus_dec_inspect_statuses)   AS insp_rows,
  (SELECT count(*) FROM cus_dec_container_statuses) AS container_rows,
  (SELECT count(*) FROM cus_dec_status_mappings)    AS mapping_rows,
  (SELECT count(DISTINCT cus_dec_id) FROM (
     SELECT cus_dec_id, status FROM cus_dec_statuses
     UNION ALL SELECT cus_dec_id, status FROM cus_dec_inspect_statuses) a
   WHERE lower(btrim(status)) IN ('700', 'totally exited')) AS exited_cusdecs,
  (SELECT count(DISTINCT cus_dec_id) FROM (
     SELECT cus_dec_id, status FROM cus_dec_statuses
     UNION ALL SELECT cus_dec_id, status FROM cus_dec_inspect_statuses) b
   WHERE lower(btrim(status)) IN ('900', 'cancelled')) AS cancelled_cusdecs;

SELECT
  (SELECT count(*) FROM cus_dec_statuses         WHERE btrim(status) ~ '^[0-9]+$') AS doc_numbers,
  (SELECT count(*) FROM cus_dec_inspect_statuses WHERE btrim(status) ~ '^[0-9]+$') AS insp_numbers,
  (SELECT count(*) FROM cus_dec_status_mappings  WHERE btrim(asycuda_status) ~ '^[0-9]+$') AS mapping_numbers,
  (SELECT count(*) FROM cus_dec_status_mappings
   WHERE btrim(coalesce(cdns_status, ''))      ~* '^([0-9]*|ASYCUDA status.*)$'
      OR btrim(coalesce(cdns_description, '')) ~* '^([0-9]*|ASYCUDA status.*)$') AS mapping_bad_labels,
  (SELECT count(*) FROM cus_dec_containers WHERE current_status = 'DISC') AS disc_destinations,
  (SELECT count(*) FROM (
     SELECT 1 FROM cus_dec_status_mappings
     GROUP BY lower(btrim(coalesce(asycuda_status, ''))), lower(btrim(coalesce(asycuda_description, ''))),
              lower(btrim(coalesce(office_code, '')))
     HAVING count(*) > 1) d) AS duplicate_mappings;

-- The mappings, with the labels the screens will use.
SELECT asycuda_status, asycuda_description, cdns_status, cdns_description, is_show, office_code
FROM cus_dec_status_mappings
ORDER BY cus_dec_status_mapping_id;

-- Number statuses still there. in_seed_range = false means the convert script leaves them alone.
SELECT 'document' AS kind, status, description, table_name,
       cus_dec_external_system_number BETWEEN 900000001 AND 960000070 AS in_seed_range, count(*)
FROM cus_dec_statuses WHERE btrim(status) ~ '^[0-9]+$' GROUP BY 1, 2, 3, 4, 5
UNION ALL
SELECT 'inspection', status, description, table_name,
       cus_dec_external_system_number BETWEEN 900000001 AND 960000070, count(*)
FROM cus_dec_inspect_statuses WHERE btrim(status) ~ '^[0-9]+$' GROUP BY 1, 2, 3, 4, 5
ORDER BY 1, 2, 3;
