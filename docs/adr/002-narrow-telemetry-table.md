# ADR 002 — Narrow telemetry table

- Status: accepted
- Date: 2026-12-03

## Context

Samples must be stored in TimescaleDB. Two layouts are possible:

- **Wide:** one row per timestamp, one column per signal (`rpm`, `battery_v`, `accel_x_g`…).
- **Narrow:** one row per sample, `(time, session_id, signal, value)`.

Signals arrive at very different rates (1 Hz battery, 20 Hz rpm, 100 Hz IMU, 200 Hz suspension), and which
channels exist depends on the vehicle profile (`enabled: true` in `vehicles/<id>.yaml`).

## Decision

Use a narrow hypertable `telemetry (time timestamptz, session_id uuid, signal text, value double precision)`,
indexed by `(session_id, signal, time)` and compressed segmented by `(session_id, signal)`.

## Consequences

- A wide row at 200 Hz would be almost all `NULL`: only suspension has a value at most timestamps.
  Narrow rows store only samples that exist.
- Adding a sensor or a vehicle with other channels needs no migration: a new signal is a new `signal` value.
  This keeps the schema vehicle-agnostic, as `CLAUDE.md` requires.
- The ingestion is one generic `COPY` of `[signal, offset_ms, value]` samples, no per-signal mapping.
- The dashboard query "signals X of session Y between t1 and t2" is an index range scan.
- With compression segmented by `(session_id, signal)`, each segment is one signal's time series, so compression
  behaves almost like a columnar store; the repeated `signal` text costs almost nothing once compressed.
- Continuous aggregates are one `GROUP BY session_id, signal, time_bucket(...)` for every signal.
- Cost: many more rows and a larger index than a wide table, and reading several signals at the same instant
  needs a pivot (done in the API or the client).
- Cost: every value is `double precision`; non-numeric data (markers, text) goes to `events`, not `telemetry`.
