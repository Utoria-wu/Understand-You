set -eu
export PGCONNECT_TIMEOUT=5
exec psql -XAtq -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" -d "$POSTGRES_DB" <<'SQL'
BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY;
SET LOCAL statement_timeout = '20s';
SET LOCAL lock_timeout = '3s';
SET LOCAL timezone = 'UTC';
SELECT format($query$
  WITH fingerprints AS (
    SELECT encode(sha256(convert_to(to_jsonb(t)::text, 'UTF8')), 'hex') AS digest
    FROM public.%I AS t
  )
  SELECT json_build_object(
    'Name', %L, 'Count', count(*),
    'Hash', encode(sha256(convert_to(coalesce(string_agg(digest, '' ORDER BY digest COLLATE "C"), ''), 'UTF8')), 'hex'),
    'Schema', (SELECT md5(string_agg(json_build_array(attname, format_type(atttypid,atttypmod), attnotnull)::text, ',' ORDER BY attnum))
               FROM pg_attribute WHERE attrelid=%L::regclass AND attnum>0 AND NOT attisdropped)
  ) FROM fingerprints
$query$, name, name, 'public.' || name)
FROM (VALUES ('transactions'), ('entries'), ('accounts'), ('categories')) AS tables(name)
\gexec
COMMIT;
SQL
