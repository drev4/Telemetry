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
| `{vehicle}/{device}/rider` | Rider heart rate from the watch | 1 | No |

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

| Signal | Unit | Rate | Source |
| --- | --- | --- | --- |
| `rpm` | rpm | 20 Hz | Inductive clamp |
| `battery_v` | V | 1 Hz | Resistive divider |
| `temp_engine_c`, `temp_egt_c` | °C | 1–2 Hz | K thermocouples |
| `lat`, `lon`, `alt_m`, `speed_kmh`, `heading_deg` | deg, m, km/h | 10 Hz | GPS |
| `accel_x_g`, `accel_y_g`, `accel_z_g`, `roll_deg`, `pitch_deg` | g, deg | 100 Hz | IMU |
| `throttle_pct` | % | 50 Hz | Throttle sensor |
| `wheel_speed_kmh` | km/h | 20 Hz | Hall sensor |
| `susp_fl_mm`, `susp_fr_mm`, `susp_rl_mm`, `susp_rr_mm` | mm | 200 Hz | Linear potentiometers |
| `temp_oil_c` | °C | 1 Hz | NTC |
| `hr_bpm` | bpm | ~1 Hz | Apple Watch |

## Rules

- `session` is a UUIDv7 created at ignition on; `seq` increases by one within the session.
  The server drops duplicates by `(session, seq)` and detects gaps.
  `seq` is a single counter per session shared by `telemetry` and `events`, so one `(session, seq)` key deduplicates both.
- **Session file** (ESP32 SD and simulator output): `{session}.ndjson.gz`. First line is a header
  `{"type":"header","v","vehicle","device","session","started_at","fw"}` (`started_at` in epoch ms UTC; `vehicle`
  is needed because the file has no topic); every following line is a message identical to MQTT.
  If the ESP32 cannot compress, `.ndjson` is accepted.
- A device only sends the channels with `enabled: true` in its vehicle profile, each at the profile's `hz`.
- Values may arrive outside the physical range (sensor glitches); ingestion filters them, senders do not.
- Upload is `POST /api/sessions/{session}/upload` and is idempotent: uploading the same file twice, or a file whose
  messages already arrived over MQTT, duplicates nothing.
- `v` is the contract version. A breaking change bumps `v`, and ingestion accepts both versions while needed.
- Times are UTC: epoch milliseconds in messages, `timestamptz` in the database.
