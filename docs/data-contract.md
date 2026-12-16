# Data contract (v1)

Single source of truth between the simulator, the ESP32, the watch and the backend.
Change it here first, then in `CLAUDE.md` if relevant, then in code.

The project is vehicle-agnostic: `{vehicle}` is the `id` of a profile in `vehicles/` (e.g. `ltz400`),
`{device}` is the device id (e.g. `ltz-01`).

## Topics

Each message batches ~1 s of samples instead of one topic per signal: at 100–200 Hz a message per sample
would saturate 4G and the broker (see `docs/adr/001-batched-telemetry-messages.md`).

| Topic | Content | QoS | Retained |
| --- | --- | --- | --- |
| `{vehicle}/{device}/telemetry` | Batch of ~1 s of samples | 1 | No |
| `{vehicle}/{device}/events` | Overheat, charging fault, impact, watch marker | 1 | No |
| `{vehicle}/{device}/status` | Online, firmware version, current session (last will `online:false`) | 1 | Yes |
| `{vehicle}/{device}/rider` | Rider heart rate from the watch (subscribed and counted as unhandled; format defined in block C) | 1 | No |

## Telemetry message

Each sample is `[signal, offset_ms, value]` relative to `t0`:

```json
{
  "v": 1,
  "device": "ltz-01",
  "session": "0193a7c2-5f1e-7b3a-9d10-2c4e8f6a1b00",
  "seq": 1842,
  "t0": 1767225600000,
  "samples": [
    ["rpm", 0, 4210],
    ["temp_engine_c", 0, 92.4],
    ["accel_z_g", 10, 1.02]
  ]
}
```

## Event message

```json
{
  "v": 1, "device": "ltz-01", "session": "0193a7c2-...", "seq": 1843,
  "ts": 1767225600450,
  "type": "charging_fault",
  "severity": "warning",
  "value": 12.4,
  "detail": { "rpm": 4500, "threshold_v": 13.5 }
}
```

## Status message

Retained, QoS 1. The last will is the same payload with `"online": false`; a clean shutdown publishes it explicitly too.

```json
{ "v": 1, "device": "ltz-01", "online": true, "fw": "0.1.0", "session": "0193a7c2-...", "ts": 1767225600000 }
```

## Signals and units

Valid range = measurement range of the sensor listed in `docs/proyecto.md` (datasheet) or the definition of the quantity; "provisional" = no source yet. Physical/sensor limits used by ingestion to drop glitches (`Ingest:SignalRanges` in
`backend/src/Ltz.Ingest.Core/ingestsettings.json`, shared by the ingest service and the API, mirrors this column). A signal without range would be accepted; every signal below has one.
The simulator glitch values `-999` and `99999` fall outside all of them.

| Signal | Unit | Valid range | Rate | Source |
| --- | --- | --- | --- | --- |
| `rpm` | rpm | 0 – 20000 (provisional, TODO: engine cut-off not in the service manual) | 20 Hz | Inductive clamp |
| `battery_v` | V | 0 – 17.2 (ESP32-S3 ADC max 3.1 V at 11 dB ÷ nominal divider 0.1803; recompute after `/calibrar`) | 1 Hz | Resistive divider |
| `temp_engine_c` | °C | -200 – 1350 (MAX31855K type K range) | 1–2 Hz | K thermocouple |
| `temp_oil_c` | °C | -50 – 400 (provisional, TODO: NTC not chosen) | 1 Hz | NTC |
| `temp_egt_c` | °C | -200 – 1350 (MAX31855K type K range) | 1–2 Hz | K thermocouple |
| `lat` | deg | -90 – 90 | 10 Hz | GPS |
| `lon` | deg | -180 – 180 | 10 Hz | GPS |
| `alt_m` | m | -500 – 80000 (NEO-M9N max altitude; min provisional, TODO) | 10 Hz | GPS |
| `speed_kmh` | km/h | 0 – 1800 (NEO-M9N max velocity 500 m/s) | 10 Hz | GPS |
| `wheel_speed_kmh` | km/h | 0 – 300 (provisional, TODO: Hall sensor not chosen) | 20 Hz | Hall sensor |
| `heading_deg` | deg | 0 – 360 | 10 Hz | GPS |
| `accel_x_g`, `accel_y_g`, `accel_z_g` | g | -16 – 16 (BNO085 full scale ±8 g, ×2 so saturation overshoot is kept; TODO bench check) | 100 Hz | IMU |
| `roll_deg` | deg | -180 – 180 | 100 Hz | IMU |
| `pitch_deg` | deg | -90 – 90 (ZYX Euler, `asin`; TODO confirm firmware convention) | 100 Hz | IMU |
| `throttle_pct` | % | 0 – 100 | 50 Hz | Throttle sensor |
| `susp_fl_mm`, `susp_fr_mm`, `susp_rl_mm`, `susp_rr_mm` | mm | -50 – 500 (provisional, TODO: 0 – travel of the chosen potentiometer) | 200 Hz | Linear potentiometers |
| `hr_bpm` | bpm | 20 – 250 (provisional, no published source) | ~1 Hz | Apple Watch |

## Ingestion rules

Implemented by `Ltz.Ingest.Core` (`docs/adr/004-ingest-pipeline.md`); MQTT and the file upload share it.

- **Rejected messages** (nothing stored, logged and counted in `ingest_messages_rejected_total{reason}`):
  `bad_topic` (not `{vehicle}/{device}/{kind}` or ids outside `[A-Za-z0-9_-]`), `bad_json` (also NUL characters in `type`, `severity` or `detail`), `version` (`v != 1`),
  `missing_field` (a required field is missing or has the wrong type, including `seq < 0` or a time outside the
  representable range), `bad_session` (`session` is not a UUID), `device_mismatch` (payload `device` differs from
  the topic), `bad_samples` (a sample is not `[string, integer offset_ms, finite number]`),
  `session_mismatch` (upload only: a line's `session` differs from the header or the URL).
- **Dropped samples**: a sample whose signal is unknown, or whose value is outside the valid range, is dropped
  and counted in `ingest_samples_filtered_total{signal}` (`unknown` for unknown signals); the rest of the message is kept.
  The message still consumes its `seq`.
- **Session lifecycle**: opened by the first `telemetry` or `events` message of a `session` (not by `status`).
  Closed by `status` with `online:false` for that session (a status for an unknown session is ignored), or when
  no message of the session arrived for `Ingest:SessionIdleTimeout` (default 2 min, server clock). Closing
  stores the summary and sets `ended_at` to the last sample time. Late data for a closed session reopens it
  and the next close recomputes the summary.
- **Gaps**: `seq` values missing when a session closes are logged as a warning.

## Rules

- `session` is a UUIDv7 created at ignition on; `seq` increases by one within the session.
  The server drops duplicates by `(session, seq)` and detects gaps.
  `seq` is a single counter per session shared by `telemetry` and `events`, so one `(session, seq)` key deduplicates both.
- **Session file** (ESP32 SD and simulator output): `{session}.ndjson.gz`. First line is a header
  `{"type":"header","v","vehicle","device","session","started_at","fw"}` (`started_at` in epoch ms UTC; `vehicle`
  is needed because the file has no topic); every following line is a message identical to MQTT.
  If the ESP32 cannot compress, `.ndjson` is accepted (the upload detects gzip by its magic bytes, not the name).
  A line's kind is inferred from its fields: `samples` → telemetry, `type` → event, otherwise rejected as
  `bad_json`. Status messages are not written to the file. A line longer than 1 MiB is rejected.
- **`sessions.source`**: `live` when created by MQTT, `upload` when created by an upload, `mixed` once the other
  source adds new messages to it.
- A device only sends the channels with `enabled: true` in its vehicle profile, each at the profile's `hz`.
- Values may arrive outside the physical range (sensor glitches); ingestion filters them, senders do not.
- Upload is `POST /api/sessions/{session}/upload` and is idempotent: uploading the same file twice, or a file whose
  messages already arrived over MQTT, duplicates nothing.
- `v` is the contract version. A breaking change bumps `v`, and ingestion accepts both versions while needed.
- Times are UTC: epoch milliseconds in messages, `timestamptz` in the database.

## HTTP API v1 (`Ltz.Api`)

OpenAPI at `/openapi/v1.json`, Scalar UI at `/scalar`. Times are epoch ms UTC in query strings and responses.
Write endpoints (`upload`, `ack`) need header `X-Api-Key` = `API_UPLOAD_KEY`; without a configured key they are refused.

| Endpoint | Response |
| --- | --- |
| `GET /api/devices` | `[{ id, vehicle, model, year }]` |
| `GET /api/devices/{id}/status` | Last retained status plus `vehicle`, open `session`, `lastSeenAt` (last message received by any route, including uploads); 404 if unknown |
| `GET /api/devices/{id}/alerts` | Unacknowledged events of the device, newest first, at most 50: `[event]` as in `/sessions/{id}/events` plus `session`; 404 if unknown |
| `GET /api/devices/{id}/maintenance` | `[{ name, intervalHours, lastDoneAt, lastDoneEngineHours }]` as stored, no computation (phase 4); 404 if unknown |
| `GET /api/sessions?device=&limit=50&offset=0` | `{ total, items: [session] }`, newest first, `limit` ≤ 200, `device` optional filter |
| `GET /api/sessions/{id}` | Session with its summary; 404 if unknown |
| `GET /api/sessions/{id}/telemetry?signals=rpm,speed_kmh&from=&to=&maxPoints=2000` | `[{ signal, resolution, t[], avg[], min[], max[] }]` |
| `GET /api/sessions/{id}/track?maxPoints=2000` | `{ t[], lat[], lon[], speed_kmh[] }` |
| `GET /api/sessions/{id}/events` | `[event]` with database `id` and `acknowledgedAt` |
| `POST /api/events/{id}/ack` | 204 (idempotent), 404 if unknown |
| `POST /api/sessions/{id}/upload` | Body `.ndjson` or `.ndjson.gz`; `{ received, fresh, duplicates, rejected }`; 400 bad header/gzip, 409 session or device exists with another device/vehicle, 413 decompressed size over `Api:MaxUploadDecompressedBytes` |

- **Resolution**: per signal, raw if the raw sample count in range is ≤ `maxPoints` (10–10000); otherwise buckets of
  `ceil(range / maxPoints)` (min 1 s) re-aggregated from `telemetry_1s` (bucket < 60 s) or `telemetry_1m`.
  `resolution` is `raw` or the bucket width (e.g. `5s`). In raw mode `min = max = avg`. Unknown signals → 400.
- `/track` follows the same rule over `lat`, `lon`, `speed_kmh`. TODO: trim the start/end radius before any public demo (privacy).

## Live hub

SignalR at `/hubs/live`. The client calls `Subscribe(deviceId)` / `Unsubscribe(deviceId)`; one group per device.
The API reads MQTT itself (`docs/adr/005-query-api-and-live-push.md`); live data is not deduplicated.

| Method | Payload |
| --- | --- |
| `telemetry` | `{ device, session, ts, values: { signal: last value in the batch } }`, one per MQTT message |
| `event` | The event message as in the contract (no database `id`: refetch `/events` to ack) |
| `status` | The status message |
