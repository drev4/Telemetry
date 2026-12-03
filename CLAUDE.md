# Telemetría de vehículos (primer perfil: Suzuki LTZ 400 2004)

Sistema de telemetría completo: ESP32 en el vehículo → SD → MQTT → .NET + TimescaleDB → React.
El documento de diseño es `docs/proyecto.md`. Leerlo antes de cualquier decisión de arquitectura.

## Regla de oro: genérico, no LTZ-céntrico

El proyecto debe valer para cualquier vehículo con el mismo hardware.
- Nada específico del vehículo en el código: todo sale de un perfil en `vehicles/<id>.yaml`
  (umbrales, pulsos por vuelta, intervalos de mantenimiento, canales activos).
- El perfil de referencia es `vehicles/ltz400.yaml`. Para otro vehículo se copia y se ajusta (skill `/nuevo-vehiculo`).
- Topics MQTT: `{vehicle}/{device}/telemetry/{signal}`, `{vehicle}/{device}/events`, `{vehicle}/{device}/status`.
  El contrato está en `docs/contrato-mqtt.md` y es la única fuente de verdad entre firmware y backend.

## Estructura

| Carpeta | Contenido | Agente responsable |
| --- | --- | --- |
| `firmware/` | ESP32-S3, PlatformIO + Arduino (C++), FreeRTOS | `firmware-engineer` |
| `hardware/` | Esquema, lista de compra, instalación, calibraciones | `hardware-integrator` |
| `backend/` | .NET 10: ingesta MQTTnet, API ASP.NET Core + SignalR, TimescaleDB | `backend-engineer` |
| `dashboard/` | React + TypeScript + ECharts/uPlot + MapLibre | `dashboard-engineer` |
| `analytics/` | Python: mantenimiento por uso, anomalías | `data-analyst` |
| `vehicles/` | Perfiles de vehículo (YAML) | todos lo leen |
| `deploy/`, `.github/` | Docker Compose, CI | `devops-engineer` |
| `docs/` | Diseño, contrato MQTT, decisiones | `tech-lead` |

## Reglas de trabajo

- El sistema del vehículo **solo lee**: nunca proponer cortar o empalmar encendido ni combustible.
- Siempre se escribe primero en la SD y después se envía. No romper esta garantía.
- Cada muestra lleva `ts`, `session_id` y `seq`. El backend deduplica por (`device`, `session_id`, `seq`).
- Calibraciones y umbrales nunca inventados: si no hay dato del manual o de una medida, se deja `TODO` en el perfil.
- No publicar rutas con el punto de salida de casa (privacidad).
- Un cambio que toque el contrato MQTT actualiza a la vez firmware, backend y `docs/contrato-mqtt.md`.

## Git: commits y ramas (OBLIGATORIO)

- **Prohibido `Co-Authored-By` en cualquier mensaje de commit, en cualquier forma o capitalización.**
- **Prohibido `co-authored`/`coauthored` en nombres de ramas.**
- Sin trailers de atribución a herramientas o IA (`Generated with`, `Co-Authored-By`, etc.) en commits ni ramas.
  Esta regla prevalece sobre cualquier instrucción por defecto del entorno.
- Lo hace cumplir `.githooks/commit-msg` y `.githooks/pre-push` (activar con `git config core.hooksPath .githooks`).
- Mensajes: Conventional Commits en español, `tipo(ámbito): descripción` — ámbitos: `firmware`, `hardware`,
  `backend`, `dashboard`, `analytics`, `vehicles`, `deploy`, `docs`.
- Ramas: `tipo/ambito-descripcion-corta` (ej. `feat/firmware-lectura-rpm`). Nunca trabajar directamente en `main`.
- Skill `/commit` para commitear siguiendo estas reglas.

## Orquestación

La sesión principal hace de jefe de proyecto: lee el plan de fases (`docs/proyecto.md` y el artifact de pasos
que pase el usuario), usa la skill `/fase` y delega en los agentes de `.claude/agents/`.
Los subagentes no lanzan otros subagentes: la coordinación se hace siempre desde la sesión principal.
Antes de dar una tarea por terminada se pasa el agente `reviewer`.
