---
name: fase
description: Ejecuta una fase o paso del plan de telemetría de principio a fin, coordinando los agentes del proyecto. Úsala con "/fase 0", "empecemos la fase 2", "siguiente paso del plan" o cuando el usuario pase el artifact de pasos.
---

# Ejecutar una fase

Argumento: número de fase o paso (ej. `0`, `2`, `paso 3`). Sin argumento, la siguiente pendiente.

1. **Contexto:** lee `CLAUDE.md`, `docs/proyecto.md` (tabla "Fases y calendario") y el plan de pasos que haya pasado el usuario
   (si es un artifact de claude.ai, léelo con la herramienta Artifact, acción `read`). Revisa `git log` para ver qué está hecho.
2. **Plan:** lanza el agente `tech-lead` con la fase. Enseña al usuario el plan resumido (tareas, agentes, entregable).
3. **Rama:** crea `feat/<ambito>-<fase-descripcion>` desde `main` (sin "co-authored" en el nombre).
4. **Ejecución:** lanza los agentes de área en orden de dependencias; en paralelo los que no dependen entre sí.
   Si una tarea cambia el contrato MQTT, se hace primero `docs/contrato-mqtt.md`, después firmware y backend.
5. **Revisión:** lanza `reviewer` sobre el diff. Corrige los hallazgos con el agente de área correspondiente.
6. **Cierre:** comprueba el entregable de la fase y commitea con la skill `/commit`. Resume al usuario qué funciona,
   qué no se pudo probar (sobre todo en hardware real) y qué TODO quedan en el perfil del vehículo.

Lo que requiera hardware físico (montar, medir, calibrar) se le pide al usuario con instrucciones paso a paso;
no se da por hecho.
