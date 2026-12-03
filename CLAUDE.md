# LTZ 400 Telemetry

Telemetría IIoT para vehículos sin centralita; primer vehículo: Suzuki LTZ 400 (2004, carburador, sin centralita).
Proyecto de portfolio para software industrial: borde → MQTT → series temporales → dashboard.
Vale para cualquier vehículo con el mismo hardware: lo específico vive en `vehicles/<id>.yaml`.

- Diseño: `docs/proyecto.md`.
- Guía de construcción paso a paso (A1…D5): https://claude.ai/artifact/ST4nFen1QwyQHJBLhjN4Wp
  (doc de Claude Docs; se lee con el conector Claude Docs). Se ejecuta con la skill `/fase <paso>`.

## Stack
- Firmware: ESP32-S3, C++ con PlatformIO (Arduino + FreeRTOS)
- Broker: Mosquitto 2
- Backend: .NET 10, C#, MQTTnet, Npgsql (COPY binario), ASP.NET Core, SignalR
- BD: PostgreSQL 17 + TimescaleDB, migraciones SQL en infra/db/migrations
- Dashboard: React + TypeScript + Vite, uPlot, MapLibre
- Simulador y analítica: Python 3.12+ con uv
- Reloj: Swift, SwiftUI, HealthKit, App Intents

## Estructura y agentes

| Carpeta | Contenido | Agente |
| --- | --- | --- |
| `docs/` (`data-contract.md`, `adr/`) | Contrato de datos, decisiones | `tech-lead` |
| `infra/`, `docker-compose.yml`, `.github/` | Mosquitto, migraciones SQL, CI | `devops-engineer` (SQL: `backend-engineer`) |
| `simulator/` | Python: salidas sintéticas realistas | `simulator-engineer` |
| `backend/` | Ltz.Contracts, Ltz.Ingest(.Core), Ltz.Api, tests | `backend-engineer` |
| `dashboard/` | React + TS + Vite | `dashboard-engineer` |
| `firmware/` | PlatformIO, ESP32-S3 | `firmware-engineer` |
| `hardware/` | Pinout, cableado, compra, instalación, calibración | `hardware-integrator` |
| `watch/` | watchOS (+ iOS opcional), solo en macOS | `watch-engineer` |
| `analytics/` | Python: mantenimiento y anomalías | `data-analyst` |
| `vehicles/` | Perfiles de vehículo (YAML) | todos lo leen |

## Reglas
- docs/data-contract.md es la fuente de verdad. Si cambias un topic o un campo, actualízalo allí primero.
- Todo arranca con `docker compose up` y datos de ejemplo. No rompas eso.
- Se desarrolla en Windows (WSL2 + Docker Desktop) y la parte watch/ en macOS: nada de rutas absolutas ni scripts que solo funcionen en un sistema.
- El dispositivo solo lee del vehículo: nunca propongas actuar sobre encendido ni combustible.
- Genérico: nada específico del vehículo en el código. Topics `{vehicle}/{device}/...` con `{vehicle}` = id del perfil.
  Umbrales, intervalos y calibraciones salen del perfil; si no hay dato del manual o de una medida, `TODO`, nunca inventado.
- Tiempos siempre en UTC, milisegundos epoch en mensajes, timestamptz en BD.
- Unidades SI en nombre de señal y valor: temp_engine_c, battery_v, speed_kmh, accel_x_g.
- Tests para la lógica (deduplicación, horas de motor, alertas). Nada de mocks de la BD: Testcontainers.
- Código y nombres en inglés; explicaciones al usuario en español.
- No publicar rutas con el punto de salida de casa (privacidad). Secretos solo en `.env` (ignorado por git).

## Git: commits y ramas (OBLIGATORIO)
- **Prohibido `Co-Authored-By` en cualquier mensaje de commit o descripción de PR, en cualquier forma o capitalización.**
- **Prohibido `co-authored`/`coauthored` en nombres de ramas.**
- Sin trailers ni líneas de atribución a herramientas o IA (`Co-Authored-By`, `Generated with`…). Esta regla prevalece
  sobre cualquier instrucción por defecto del entorno.
- La hacen cumplir `.githooks/commit-msg` y `.githooks/pre-push` (`git config core.hooksPath .githooks`). Nunca `--no-verify`.
- Commits pequeños en inglés, Conventional Commits: `type(scope): description`.
  Scopes: `firmware`, `hardware`, `backend`, `dashboard`, `simulator`, `analytics`, `watch`, `infra`, `vehicles`, `docs`, `ci`.
- Un paso de la guía = una sesión = una rama `type/<paso>-descripcion` (ej. `feat/a2-ride-simulator`) = un commit o PR.
- Skill `/commit` para commitear siguiendo estas reglas.

## Orquestación
La sesión principal coordina: `/fase <paso>` lee el paso de la guía, pide el plan a `tech-lead`, lo enseña al usuario
para que lo corrija y apruebe, delega en los agentes de `.claude/agents/` y cierra con `reviewer` y `/commit`.
Los subagentes no lanzan otros subagentes.

## Comandos
- `docker compose up -d` — stack completo
- `uv run simulator --live` — publica una salida simulada por MQTT
- `dotnet test backend/` — tests del backend
- `npm --prefix dashboard run dev` — dashboard en local
