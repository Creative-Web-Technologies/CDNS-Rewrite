-- =============================================================================
-- status-words-convert.sql
-- Dev data only. Changes the seeded number statuses (200-900) to words.
--
-- Updates only: no row is added or deleted. One transaction. Safe to run twice:
-- the second run finds nothing to change.
-- Touches only seeded rows (CusDec external number 900000001 - 960000070) and the
-- seeded mappings (description 'ASYCUDA status <number>').
-- Seed descriptions such as 'SEED-Registered step 1' are replaced by the words.
--
-- Run status-words-check.sql before and after. Run this file with:
--   psql -v ON_ERROR_STOP=1 -f status-words-convert.sql
-- If a seeded number is left at the end, it stops and nothing is changed.
-- =============================================================================

BEGIN;

-- 1. Document statuses.
UPDATE cus_dec_statuses s
SET status = w.word, description = w.word
FROM (VALUES
  ('200', 'Registered'),
  ('300', 'Assessed'),
  ('400', 'Released'),
  ('500', 'Under Query'),
  ('600', 'Internal check'),
  ('700', 'Totally exited'),
  ('900', 'Cancelled')
) AS w(code, word)
WHERE btrim(s.status) = w.code
  AND s.cus_dec_external_system_number BETWEEN 900000001 AND 960000070;

-- 2. One seeded row already has the word, but a number in its description.
UPDATE cus_dec_statuses
SET description = 'Totally exited'
WHERE status = 'Totally exited'
  AND description = 'ASYCUDA status 700'
  AND cus_dec_external_system_number BETWEEN 900000001 AND 960000070;

-- 3. Inspection statuses: the words the ASYCUDA sync writes for inspections.
UPDATE cus_dec_inspect_statuses s
SET status = w.word, description = w.description
FROM (VALUES
  ('200', 'Consignment Detained', 'Consignment Detained'),
  ('300', 'Appraised',            'CusDec Appraised'),
  ('400', 'Satisfied',            'CusDec Satisfied'),
  ('500', 'Under Query',          'Under Query'),
  ('600', 'Internal check',       'Internal check'),
  ('700', 'Totally exited',       'Totally exited'),
  ('900', 'Cancelled',            'Cancelled')
) AS w(code, word, description)
WHERE btrim(s.status) = w.code
  AND s.cus_dec_external_system_number BETWEEN 900000001 AND 960000070;

-- 4. Mappings: status and description now match the rows above. Both CDNS labels get the
--    real label if they are empty, a number or 'ASYCUDA status ...'. Other labels are kept.
UPDATE cus_dec_status_mappings m
SET asycuda_status      = w.word,
    asycuda_description = w.word,
    cdns_status         = CASE WHEN btrim(coalesce(m.cdns_status, '')) ~* '^([0-9]*|ASYCUDA status.*)$'
                               THEN w.word ELSE m.cdns_status END,
    cdns_description    = CASE WHEN btrim(coalesce(m.cdns_description, '')) ~* '^([0-9]*|ASYCUDA status.*)$'
                               THEN w.word ELSE m.cdns_description END
FROM (VALUES
  ('200', 'Registered'),
  ('300', 'Assessed'),
  ('400', 'Released'),
  ('500', 'Under Query'),
  ('600', 'Internal check'),
  ('700', 'Totally exited'),
  ('900', 'Cancelled')
) AS w(code, word)
WHERE btrim(m.asycuda_status) = w.code
  AND m.asycuda_description = 'ASYCUDA status ' || w.code;

-- 5. Containers: current_status is a destination, and DISC is not one.
UPDATE cus_dec_containers
SET current_status = 'RELEASE'
WHERE current_status = 'DISC'
  AND cus_dec_external_system_number BETWEEN 900000001 AND 960000070;

-- 6. Stop, and undo everything above, if a seeded number is left.
DO $$
DECLARE
  v_left bigint;
BEGIN
  SELECT (SELECT count(*) FROM cus_dec_statuses
          WHERE btrim(status) ~ '^[0-9]+$'
            AND cus_dec_external_system_number BETWEEN 900000001 AND 960000070)
       + (SELECT count(*) FROM cus_dec_inspect_statuses
          WHERE btrim(status) ~ '^[0-9]+$'
            AND cus_dec_external_system_number BETWEEN 900000001 AND 960000070)
       + (SELECT count(*) FROM cus_dec_status_mappings
          WHERE btrim(asycuda_status) ~ '^[0-9]+$'
            AND asycuda_description LIKE 'ASYCUDA status %')
  INTO v_left;

  IF v_left > 0 THEN
    RAISE EXCEPTION '% seeded number status(es) are not in the word list. Nothing was changed.', v_left;
  END IF;
END;
$$;

COMMIT;
