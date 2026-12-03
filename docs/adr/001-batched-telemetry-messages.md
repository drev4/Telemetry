# ADR 001 — Batched telemetry messages

- Status: accepted
- Date: 2026-12-03

## Context

The device produces up to ~10 signals at rates from 1 Hz to 200 Hz (IMU 100 Hz, suspension 200 Hz).
The original plan used one MQTT topic per signal (`{vehicle}/{device}/telemetry/{signal}`), one message per sample.
At full sensor load that is several hundred messages per second, each with its own MQTT header, topic string
and JSON envelope. Over a 4G link that is expensive in bandwidth and battery, and it makes the broker and the
ingestion service do per-message work that does not scale with the data.

## Decision

The device publishes one message per ~1 s on a single topic `{vehicle}/{device}/telemetry`.
Each message carries `t0` (epoch ms) and a list of samples `[signal, offset_ms, value]`, plus `session` and `seq`.

## Consequences

- Roughly 1 message per second instead of hundreds: the envelope overhead is paid once per batch.
- `(session, seq)` deduplicates and detects gaps per batch, which is what the SD upload needs to fill holes.
- The same message format is the line format of the session file, so live MQTT and SD upload share one parser.
- Up to ~1 s of extra latency on live data, acceptable for a dashboard that is not used while riding.
- Subscribers cannot filter by signal at the broker; they filter after parsing. Acceptable: the only real consumer
  is the ingestion service, which wants every signal anyway.
- Losing one message loses ~1 s of all signals; the SD copy and the upload endpoint recover it.
