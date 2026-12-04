# ADR 005 — Query API and live push

- Status: accepted
- Date: 2026-12-04

## Context

The dashboard needs session history, telemetry at a resolution that fits the screen, SD uploads and live values.
The ingest worker owns a persistent MQTT session with a fixed client id (ADR 004).

## Decision

- **Live push from the API's own MQTT subscription** (clean session, random client id suffix), forwarded to a SignalR
  group per device. No Redis backplane: each API instance only pushes to its own clients. Rejected: Postgres
  `LISTEN/NOTIFY` (code in the hot write transaction, a reconnecting listener) and hosting the worker in the API
  (two instances would fight over the fixed client id).
- **Device status** comes from the retained `status` topic kept in memory (the broker resends it on subscribe) plus
  the database; no new table.
- **Resolution** is chosen per signal from the raw count in `telemetry_1s`: raw, or a `time_bucket` re-aggregation
  of `telemetry_1s`/`telemetry_1m` so the response never exceeds `maxPoints`.
- **Upload is synchronous**: lines go through `MessageParser` and straight to `BatchWriter.FlushAsync` (not the
  channel), so the response can count fresh and duplicate messages. Then the session summary is recomputed.
- **API key** (`X-Api-Key`) protects only the write endpoints.

## Consequences

- Live values are not deduplicated and live events lack the database id; the dashboard refetches `/events` to ack.
- After a late upload, `1s`/`1m` aggregates show old values until their next refresh (10 s / 1 min).
- The API and the worker load the same `ingestsettings.json`, so the upload filters exactly like MQTT.
