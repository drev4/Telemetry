---
name: nueva-senal
description: Añade una señal o sensor nuevo de extremo a extremo (hardware, firmware, contrato MQTT, base de datos, dashboard, perfil). Úsala con "añadir sensor de X", "medir X", "/nueva-senal".
---

# Nueva señal de punta a punta

Una señal no está terminada hasta que llega del sensor al dashboard. Pasos, en orden:

1. **Hardware** (`hardware-integrator`): sensor, conexión al ESP32 (pin, bus), protección contra ruido, montaje y cómo calibrarlo.
   Actualiza `hardware/pinout.md` y `hardware/bom.md`.
2. **Perfil:** canal nuevo en `channels:` de cada perfil en `vehicles/` (`enabled: false` donde no esté montado) y su calibración como `TODO`.
3. **Contrato:** nombre de la señal (snake_case con unidad SI: `temp_oil_c`, `battery_v`) y su fila en la tabla de señales de `docs/data-contract.md`. Añádela también al simulador (`simulator-engineer`).
4. **Firmware** (`firmware-engineer`): lectura en la tarea de la frecuencia que toque, filtrado, SD y publicación.
5. **Backend** (`backend-engineer`): aceptar la señal en la ingesta y agregados; test de ingesta.
6. **Dashboard** (`dashboard-engineer`): mostrarla en la vista de salida (y en vivo si aplica).
7. **Alertas/analytics** (`data-analyst`) si la señal alimenta alguna alerta o el mantenimiento.
8. `reviewer` y `/commit`.
