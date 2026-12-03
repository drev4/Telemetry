# ADR 003 — Database migrations runner

- Status: accepted
- Date: 2026-12-03

## Context

SQL migrations live in `infra/db/migrations/` and must reach the database with `docker compose up`.
The simplest option, mounting them in `/docker-entrypoint-initdb.d`, only runs when the data volume is empty:
migration `002` would never reach a database that already exists.

## Decision

A one-shot `db-migrate` service runs `infra/db/migrate.sh` after the database is healthy. It uses the same
TimescaleDB image (it already has `psql`), records applied files in `schema_migrations`, and applies each pending
file together with its record in one transaction. Then it applies the idempotent vehicle seeds
`vehicles/*.seed.sql`.

## Consequences

- Every `docker compose up` brings the schema up to date, on an empty or an existing volume.
- No new tool or dependency (no Flyway, no EF migrations); migrations stay plain SQL.
- A migration that fails leaves nothing applied and is retried on the next `up`. Exception: a file whose first line
  is `-- no-transaction` runs outside a transaction, so it must be idempotent (e.g. `CREATE INDEX CONCURRENTLY IF NOT EXISTS`).
- Seeds upsert profile values (a resolved `TODO` reaches existing databases) and never touch usage data.
  `vehicles/<id>.seed.sql` is kept in sync with `vehicles/<id>.yaml` by hand.
- Services that need the schema (the ingestion service, the API) depend on `db-migrate` with
  `condition: service_completed_successfully`.
- Migrations are forward-only: there are no down scripts. To start over, `docker compose down -v`.
- Vehicle data (devices, maintenance tasks) stays in `vehicles/`, so `infra/` holds nothing vehicle-specific.
