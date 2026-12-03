---
name: calibrar
description: Guía al usuario para calibrar un sensor en el vehículo real (batería, RPM, termopares, rueda, acelerador, suspensión, IMU) y guarda el resultado en el perfil. Úsala con "calibrar", "/calibrar <sensor>", o cuando el perfil tenga TODO de calibración.
---

# Calibrar un sensor

Las calibraciones salen de medidas reales, nunca de supuestos.

1. Lee `vehicles/<id>.yaml` y localiza los `TODO` de `calibration:` (o el sensor pedido).
2. Da al usuario el procedimiento paso a paso, con la herramienta necesaria y la seguridad (motor parado, escape frío, etc.):
   - **battery_v:** multímetro en bornes y lectura cruda del ADC a 2–3 tensiones (contacto, ralentí, 4.000 RPM) → ratio y offset.
   - **rpm (sparks_per_rev):** comparar la lectura con un tacómetro inductivo de referencia o ralentí del manual.
   - **termopares:** agua hirviendo (~100 °C) y ambiente como dos puntos de control.
   - **wheel:** pulsos por vuelta contando a mano; circunferencia midiendo una vuelta de rueda en el suelo, con el piloto encima.
   - **throttle / suspensión:** lectura cruda en los dos topes.
   - **IMU:** quieto en suelo plano para offsets; orientación de ejes respecto al chasis.
3. Pide las lecturas al usuario (o léelas de una sesión en la SD/backend si ya existen).
4. Calcula el valor, enséñale el cálculo y escríbelo en el perfil con un comentario de fecha y método.
5. Si una lectura es incoherente (ruido, valores imposibles), no la guardes: diagnostica con `hardware-integrator`.
6. `/commit` (`chore(vehicles): calibra <sensor> en <id>`).
