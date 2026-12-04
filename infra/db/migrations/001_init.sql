-- 001_init: schema, hypertable, compression and continuous aggregates. Vehicle-agnostic.
CREATE EXTENSION IF NOT EXISTS timescaledb;

CREATE TABLE devices (
    id                   text PRIMARY KEY,
    vehicle_id           text NOT NULL,            -- id of vehicles/<id>.yaml (topics {vehicle}/{device})
    model                text,
    year                 int,
    initial_engine_hours double precision,
    created_at           timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE sessions (
    id                uuid PRIMARY KEY,
    device_id         text NOT NULL REFERENCES devices (id),
    started_at        timestamptz NOT NULL,
    ended_at          timestamptz,
    distance_km       double precision,
    engine_hours      double precision,
    max_temp_engine_c double precision,
    max_temp_egt_c    double precision,
    impacts           int NOT NULL DEFAULT 0,
    source            text NOT NULL CHECK (source IN ('live', 'upload', 'mixed'))
);
CREATE INDEX sessions_device_started_idx ON sessions (device_id, started_at DESC);

-- Dedup ledger: seq is one counter per session shared by telemetry and events.
CREATE TABLE received_messages (
    session_id  uuid   NOT NULL REFERENCES sessions (id),
    seq         bigint NOT NULL,
    received_at timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (session_id, seq)
);

-- No FK to sessions: a per-row check on every COPY row costs ingestion throughput; the ingester creates the session first.
CREATE TABLE telemetry (
    time       timestamptz      NOT NULL,
    session_id uuid             NOT NULL,
    signal     text             NOT NULL,
    value      double precision NOT NULL
);
SELECT create_hypertable('telemetry', 'time', chunk_time_interval => INTERVAL '1 day');
-- time DESC: serves both session+signal range reads and "latest value" lookups (btree scans either way).
CREATE INDEX telemetry_session_signal_time_idx ON telemetry (session_id, signal, time DESC);

ALTER TABLE telemetry SET (
    timescaledb.compress,
    timescaledb.compress_segmentby = 'session_id, signal',
    timescaledb.compress_orderby = 'time'
);
SELECT add_compression_policy('telemetry', INTERVAL '7 days');

-- severity is not a closed set in docs/data-contract.md, so no CHECK.
CREATE TABLE events (
    id              bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    time            timestamptz NOT NULL,
    session_id      uuid REFERENCES sessions (id),
    device_id       text NOT NULL REFERENCES devices (id),
    type            text NOT NULL,
    severity        text NOT NULL,
    value           double precision,
    detail          jsonb,
    acknowledged_at timestamptz
);
CREATE INDEX events_session_time_idx ON events (session_id, time);
CREATE INDEX events_unacked_idx ON events (device_id, time) WHERE acknowledged_at IS NULL;

CREATE TABLE maintenance_items (
    id                    bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    device_id             text NOT NULL REFERENCES devices (id),
    name                  text NOT NULL,
    interval_hours        double precision,
    interval_weighted     boolean NOT NULL DEFAULT true,
    last_done_engine_hours double precision,
    last_done_at          timestamptz,
    UNIQUE (device_id, name)
);

CREATE TABLE maintenance_log (
    id           bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    item_id      bigint NOT NULL REFERENCES maintenance_items (id),
    done_at      timestamptz NOT NULL,
    engine_hours double precision,
    notes        text
);

-- Both aggregates read raw telemetry (not hierarchical): avg of avgs is wrong without weights.
-- start_offset NULL: also refresh invalidated old ranges (SD uploads arrive late).
CREATE MATERIALIZED VIEW telemetry_1s
WITH (timescaledb.continuous, timescaledb.materialized_only = false) AS
SELECT time_bucket(INTERVAL '1 second', time) AS bucket, session_id, signal,
       avg(value) AS avg, min(value) AS min, max(value) AS max, count(*) AS n
FROM telemetry
GROUP BY bucket, session_id, signal
WITH NO DATA;
CREATE INDEX telemetry_1s_session_signal_bucket_idx ON telemetry_1s (session_id, signal, bucket);
SELECT add_continuous_aggregate_policy('telemetry_1s',
    start_offset => NULL, end_offset => INTERVAL '10 seconds', schedule_interval => INTERVAL '10 seconds');

CREATE MATERIALIZED VIEW telemetry_1m
WITH (timescaledb.continuous, timescaledb.materialized_only = false) AS
SELECT time_bucket(INTERVAL '1 minute', time) AS bucket, session_id, signal,
       avg(value) AS avg, min(value) AS min, max(value) AS max, count(*) AS n
FROM telemetry
GROUP BY bucket, session_id, signal
WITH NO DATA;
CREATE INDEX telemetry_1m_session_signal_bucket_idx ON telemetry_1m (session_id, signal, bucket);
SELECT add_continuous_aggregate_policy('telemetry_1m',
    start_offset => NULL, end_offset => INTERVAL '1 minute', schedule_interval => INTERVAL '1 minute');
