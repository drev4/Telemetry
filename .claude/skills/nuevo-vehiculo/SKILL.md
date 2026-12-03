---
name: nuevo-vehiculo
description: Da de alta un vehículo nuevo (quad, moto, kart...) para usar el mismo hardware de telemetría, creando su perfil en vehicles/. Úsala con "añadir otro vehículo", "quiero usarlo en mi moto", "/nuevo-vehiculo".
---

# Nuevo vehículo

1. Pregunta (si no lo sabes): marca, modelo, año, tipo de motor (tiempos, cilindros, refrigeración, carburador o inyección, encendido)
   y qué sensores del kit va a montar.
2. Copia `vehicles/ltz400.yaml` a `vehicles/<id>.yaml` (`id` corto, minúsculas, sin espacios: será el prefijo MQTT).
3. Rellena lo que sepas con fuente. Lo que no, `TODO` con una nota de dónde sacarlo (manual de taller, medida).
   **Nunca inventes** intervalos de mantenimiento, umbrales ni calibraciones.
4. Desactiva (`enabled: false`) los canales sin hardware.
5. Si el vehículo tiene centralita con datos (OBD/K-line/CAN), anótalo: puede sustituir sensores, y es trabajo del
   `hardware-integrator` y `firmware-engineer` decidir cómo leerla sin escribir nada en ella.
6. Lanza `hardware-integrator` para una nota de instalación `hardware/instalacion-<id>.md` si el montaje difiere.
7. Commit con `/commit` (`feat(vehicles): añade perfil <id>`).
