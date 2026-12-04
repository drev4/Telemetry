# ADR 004 — Ingest pipeline

- Status: accepted
- Date: 2026-12-04

## Context

The ingest service receives batched telemetry over MQTT (and, later, SD files over HTTP) and must not lose or
duplicate data across broker, process or database restarts, while keeping the database write rate low.

## Decision

- **Persistent MQTT session** (`CleanSession=false`, fixed client id, QoS 1): the broker queues messages while the
  service is down and redelivers them. Mosquitto runs with `max_queued_messages 0` (unlimited; the default of 1000
  would silently drop data after ~16 min of ingest downtime), so broker memory/disk is the limit. A reconnect loop with backoff re-subscribes.
- **Bounded channel in `Wait` mode** between reception and writing: when the database is slow the MQTT handler
  blocks and acks stop, so backpressure reaches the broker instead of growing memory. Queue depth is a metric.
- **Atomic flush**: every 500 ms or 5,000 rows, one transaction upserts devices and sessions, inserts the
  `(session, seq)` ledger with `ON CONFLICT DO NOTHING RETURNING`, binary-COPYs only the samples (and inserts only the
  events) of the returned seqs, and commits. A failed flush is retried whole; the ledger makes retries idempotent.
- **Stateless, DB-driven session close**: no in-memory session state. A periodic query closes sessions with
  `ended_at IS NULL` and no recent `received_at`; `status online:false` takes the same channel as data, so data is
  flushed before the summary runs. The summary is computed in SQL over raw telemetry and is idempotent.

## Consequences

- Messages inside the channel are lost if the process crashes (broker already got the ack); the SD upload recovers them.
- A batch the database permanently refuses (constraint or data error) is logged and dropped so it cannot block the queue.
- Restarting the service needs no state recovery; any instance can close any session.
- The file upload reuses the parser and the writer, so validation and deduplication are the same code.
