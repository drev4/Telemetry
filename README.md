# Telemetría para vehículos off-road

Sistema de telemetría de extremo a extremo: un ESP32 en el vehículo lee sensores, guarda todo en una SD y lo envía por MQTT;
una plataforma propia (.NET + TimescaleDB + React) lo convierte en mantenimiento por uso real, alertas y análisis de cada salida.

Desarrollado sobre una Suzuki LT-Z400 (2004), pero vale para cualquier vehículo con el mismo hardware:
todo lo específico del vehículo vive en un perfil `vehicles/<id>.yaml`.

| Carpeta | Contenido |
| --- | --- |
| `firmware/` | ESP32-S3 (PlatformIO, C++, FreeRTOS) |
| `hardware/` | Esquema, lista de compra, instalación, calibración |
| `backend/` | .NET 10: ingesta MQTT, API + SignalR, TimescaleDB |
| `dashboard/` | React + TypeScript |
| `analytics/` | Mantenimiento por condición y detección de anomalías (Python) |
| `vehicles/` | Perfiles de vehículo |
| `deploy/` | Docker Compose |
| `docs/` | Diseño (`proyecto.md`) y contrato MQTT |

## Puesta en marcha

```sh
git config core.hooksPath .githooks   # obligatorio: activa las reglas de commits y ramas
```

Diseño completo en [docs/proyecto.md](docs/proyecto.md).
