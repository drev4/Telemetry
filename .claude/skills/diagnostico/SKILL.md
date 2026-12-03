---
name: diagnostico
description: Diagnostica lecturas raras o fallos del sistema de telemetría (ruido del encendido, reinicios del ESP32, huecos de secuencia, SD corrupta, GPS sin fix, MQTT que no llega). Úsala con "las lecturas salen mal", "se reinicia", "faltan datos", "/diagnostico".
---

# Diagnóstico

1. Acota dónde se pierde o corrompe el dato, de origen a destino: sensor → ESP32 → SD → MQTT/subida → ingesta → BD → dashboard.
   Pide o busca la evidencia de cada salto (log serie, archivo de la SD, `mosquitto_sub`, logs de ingesta, consulta SQL).
2. Causas típicas según el síntoma:
   - **Picos o valores imposibles con el motor en marcha:** ruido del CDI → apantallado, masa en estrella, 100 nF, optoacoplador, filtro de mediana.
   - **Reinicios al arrancar o acelerar:** picos de alimentación → convertidor de automoción, condensador, watchdog, motivo de reset (`esp_reset_reason`).
   - **Archivo de SD corrupto o truncado:** cierre no limpio al quitar contacto → reserva de energía y detección de caída de 12 V.
   - **Huecos de `seq` en el backend:** pérdida en MQTT (QoS 0) → la subida desde la SD debe rellenarlos; si no, bug en deduplicación.
   - **GPS sin fix o saltos:** antena tapada o pegada a la caja (≥10 cm), configuración de 10 Hz/constelaciones.
   - **IMU mide vibración:** IMU no está rígida al chasis.
3. Propón la prueba mínima que confirme la causa antes de cambiar código o cableado.
4. Corrige con el agente del área y deja anotado en `hardware/` o `docs/` lo aprendido (material para el artículo técnico).
