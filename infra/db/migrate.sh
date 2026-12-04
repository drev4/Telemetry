#!/bin/sh
# Apply pending SQL migrations in lexical order, then the idempotent vehicle seeds.
# Connection comes from PGHOST/PGUSER/PGPASSWORD/PGDATABASE.
set -eu

MIGRATIONS_DIR="${MIGRATIONS_DIR:-/db/migrations}"
VEHICLES_DIR="${VEHICLES_DIR:-/vehicles}"

psql -v ON_ERROR_STOP=1 -q -c "CREATE TABLE IF NOT EXISTS schema_migrations (version text PRIMARY KEY, applied_at timestamptz NOT NULL DEFAULT now())"

for f in "$MIGRATIONS_DIR"/*.sql; do
  [ -e "$f" ] || continue
  version=$(basename "$f" .sql)
  case "$version" in *[!A-Za-z0-9_.-]*) echo "migrate: invalid file name: $f" >&2; exit 1 ;; esac
  applied=$(psql -v ON_ERROR_STOP=1 -tA -c "SELECT 1 FROM schema_migrations WHERE version = '$version'")
  if [ -n "$applied" ]; then
    echo "migrate: skip $version"
    continue
  fi
  echo "migrate: apply $version"
  insert="INSERT INTO schema_migrations (version) VALUES ('$version')"
  if [ "$(head -n 1 "$f" | tr -d '\r')" = "-- no-transaction" ]; then
    # e.g. CREATE INDEX CONCURRENTLY: cannot run inside a transaction
    psql -v ON_ERROR_STOP=1 -q -f "$f"
    psql -v ON_ERROR_STOP=1 -q -c "$insert"
  else
    # -1 wraps every -f/-c of this invocation in one transaction
    psql -v ON_ERROR_STOP=1 -q -1 -f "$f" -c "$insert"
  fi
done

for f in "$VEHICLES_DIR"/*.seed.sql; do
  [ -e "$f" ] || continue
  echo "migrate: seed $(basename "$f")"
  psql -v ON_ERROR_STOP=1 -q -f "$f"
done

echo "migrate: done"
