# Contrato MQTT

Única fuente de verdad entre firmware y backend. Cualquier cambio aquí se aplica a la vez en `firmware/` y `backend/`.

## Topics (Unified Namespace)

| Topic | QoS | Retain | Contenido |
| --- | --- | --- | --- |
| `{vehicle}/{device}/telemetry/{signal}` | 0 | no | Lote de muestras de una señal |
| `{vehicle}/{device}/events` | 1 | no | Sobrecalentamiento, batería baja, impacto, anomalía |
| `{vehicle}/{device}/status` | 1 | sí | online/offline (LWT), versión de firmware, sesión activa |

`{vehicle}` = `id` del perfil en `vehicles/`. `{device}` = identificador único del ESP32 (MAC).

## Payload (JSON v1; Protobuf/CBOR cuando el volumen lo pida)

```json
{ "v": 1, "session_id": "uuid", "seq": 1234, "samples": [[1733234400123, 4520.0]] }
```

- `samples`: `[ts_epoch_ms, valor]`; señales multieje (imu, gps) usan `[ts, x, y, z...]` en el orden del perfil.
- `seq` crece por mensaje dentro de la sesión; el backend deduplica por (`device`, `session_id`, `seq`) y detecta huecos.
- `ts` viene del GPS cuando hay fix; si no, del reloj interno marcado con `"clock": "rtc"`.

## Eventos

```json
{ "v": 1, "session_id": "uuid", "seq": 12, "ts": 1733234400123, "type": "overheat|low_charge|impact|anomaly", "severity": "info|warn|crit", "value": 112.5 }
```

## Subida de sesiones desde la SD

`POST /api/sessions/{session_id}/upload` con el archivo de la SD. El backend lo procesa igual que si hubiera llegado por MQTT.
