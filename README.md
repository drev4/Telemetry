# LTZ 400 Telemetry

[![CI](https://github.com/drev4/Telemetry/actions/workflows/ci.yml/badge.svg)](https://github.com/drev4/Telemetry/actions/workflows/ci.yml)

> Provisional README — the real one (dashboard GIF, architecture diagram) comes in step D5.

End-to-end IIoT telemetry for vehicles without an ECU: an ESP32 reads sensors, stores everything on SD and sends it
over MQTT; a .NET + TimescaleDB + React platform turns it into usage-based maintenance, alerts and ride analysis.
Built on a 2004 Suzuki LT-Z400, but vehicle-agnostic: everything vehicle-specific lives in `vehicles/<id>.yaml`.

| Folder | Content |
| --- | --- |
| `docs/` | Design (`proyecto.md`), data contract, ADRs |
| `infra/` | Mosquitto config, SQL migrations |
| `simulator/` | Synthetic rides (Python) |
| `backend/` | .NET 10: MQTT ingestion, API + SignalR |
| `dashboard/` | React + TypeScript |
| `firmware/` | ESP32-S3 (PlatformIO) |
| `hardware/` | Pinout, wiring, shopping list, installation |
| `watch/` | Apple Watch app (Swift) |
| `analytics/` | Maintenance and anomaly detection (Python) |
| `vehicles/` | Vehicle profiles |

## Getting started

```sh
git config core.hooksPath .githooks   # required: enforces commit and branch rules
cp .env.example .env                  # then change the passwords
docker compose up -d                  # Mosquitto + TimescaleDB
```

License: MIT.
