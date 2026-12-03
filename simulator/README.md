# Simulator

Generates synthetic rides that follow `docs/data-contract.md`, so the backend, dashboard and analytics can be built
and tested before the real hardware is on the vehicle.

## Usage

Run from the repo root (it reads `vehicles/`, `.env` and writes `./out` relative to the current directory):

```sh
uv run simulator --file --duration-min 10 --seed 1     # write out/{session}.ndjson.gz, no MQTT, full speed
uv run simulator --live --speed 10                     # publish to MQTT at 10x (also writes the file)
uv run simulator --live --dropout 30-90                # no publishing between simulated seconds 30 and 90
uv run simulator --file --fault stator --fault cooling # inject faults (repeatable)
docker compose --profile sim up simulator              # same as --live, inside the compose network
```

| Option | Default | Meaning |
| --- | --- | --- |
| `--live` / `--file` | — | MQTT + file, or file only (at least one) |
| `--vehicle` | the only profile | Profile id in `vehicles/` |
| `--device` | `sim-01` | Device id in topics and messages |
| `--seed` | `0` | Track and ride are reproducible per seed |
| `--duration-min` | `5` | Simulated ride length |
| `--speed` | `1` | Time acceleration in `--live` |
| `--fault` | — | `stator` (charging capped at 12.4 V), `air-filter` (+40 °C EGT), `cooling` (engine heats faster) |
| `--dropout START-END` | — | `--live` only: simulated coverage loss; the file still gets every message |

MQTT host, port and credentials come from `MQTT_HOST`, `MQTT_PORT`, `MQTT_USER`, `MQTT_PASSWORD` (environment or `.env`).

## Output

- `{vehicle}/{device}/telemetry`: one message per simulated second with ~1 s of samples (`seq` +1 each).
- `{vehicle}/{device}/status`: retained `online:true`; `online:false` on clean exit and as last will.
- `out/{session}.ndjson.gz`: header line, then messages identical to MQTT — the same file the ESP32 writes to SD.

Only channels with `enabled: true` in the profile are sent, at the profile's `hz`.

## Model

- Closed ~3 km track from the seed around (0°, 0°) — fictitious coordinates, never a real location — with jumps.
- Speed from curvature, gearbox RPM with upshifts, first-order thermals (EGT fast, engine medium, oil slow),
  battery 12.6 V at rest / 14.2 V when charging, 100 Hz IMU with cornering, braking, 3–5 g landings and
  RPM-proportional vibration.
- Gaussian noise on every signal plus occasional impossible values, to exercise ingestion filtering.

Profile fields still `TODO` (idle, redline, gear ratios, wheel circumference) fall back to `defaults.yaml`, which is
**synthetic, not from the manual**, and the simulator warns on stderr for each one. Fill the profile and the warnings go.

## Tests

```sh
uv run pytest
```

Contract format, continuous `seq` (also with dropout), physical ranges, faults (stator stays ≤ 12.4 V), UUIDv7 sessions.
Tests use their own profile in `tests/fixtures/vehicles/`, not the real vehicle.
