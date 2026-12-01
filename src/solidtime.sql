BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY;
SET LOCAL statement_timeout = '10s';
SET LOCAL lock_timeout = '3s';
SET LOCAL timezone = 'UTC';
SELECT format($query$
  WITH fingerprints AS (
    SELECT encode(sha256(convert_to(to_jsonb(t)::text, 'UTF8')), 'hex') AS digest
    FROM hermes_personal.%I AS t
  )
  SELECT json_build_object(
    'Name', %L, 'Count', count(*),
    'Hash', encode(sha256(convert_to(coalesce(string_agg(digest, '' ORDER BY digest COLLATE "C"), ''), 'UTF8')), 'hex'),
    'Schema', (SELECT md5(string_agg(json_build_array(attname, format_type(atttypid,atttypmod), attnotnull)::text, ',' ORDER BY attnum))
               FROM pg_attribute WHERE attrelid=%L::regclass AND attnum>0 AND NOT attisdropped)
  ) FROM fingerprints
$query$, name, name, 'hermes_personal.' || name)
FROM (VALUES ('calendar_activity'), ('tasks'), ('projects'), ('task_history')) AS tables(name)
\gexec
COMMIT;