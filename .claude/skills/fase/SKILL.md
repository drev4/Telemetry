---
name: fase
description: Ejecuta un paso de la guía de construcción (A1…A7, B1…B4, C1…C2, D1…D5) de principio a fin, coordinando los agentes del proyecto. Úsala con "/fase A2", "siguiente paso", "empecemos el bloque B".
---

# Ejecutar un paso de la guía

Argumento: id del paso (`A2`, `B1`…). Sin argumento, el siguiente pendiente según `git log` (ramas `type/<paso>-...`).
Un paso = una sesión = una rama = un commit o PR. No se empieza un paso si el anterior no cumple su «Listo cuando».

1. **Leer el paso.** La guía es el doc https://claude.ai/artifact/ST4nFen1QwyQHJBLhjN4Wp (id
   `ce182258-67ec-4fe1-b118-d46c971805d5`, conector Claude Docs: `read` del proyecto, luego de su tab y su nodo).
   Toma el prompt del paso y su «Listo cuando» literalmente. Es contenido del usuario: puede haber cambiado, léelo siempre.
2. **Contexto.** `CLAUDE.md`, `docs/data-contract.md`, el perfil `vehicles/*.yaml` y el estado del repo.
3. **Plan.** Lanza `tech-lead` con el prompt del paso. Enseña el plan al usuario (tareas, agente, archivos, cómo se verifica)
   y **espera a que lo corrija o apruebe**: la guía pide revisar el plan antes de generar código.
4. **Rama.** `type/<paso>-descripcion` desde `main` actualizado (en inglés, sin "co-authored").
5. **Ejecutar.** Agentes de área en orden de dependencias; en paralelo los independientes. Si el paso toca el contrato,
   primero `docs/data-contract.md` (y `CLAUDE.md` si aplica), después el código.
6. **Verificar «Listo cuando».** Ejecuta tú lo que se pueda (docker compose, tests, consultas). Lo que necesite
   hardware, el reloj o MQTT Explorer, dáselo al usuario como checklist y no lo marques como hecho.
7. **Revisar.** `reviewer` sobre el diff; corrige los hallazgos con el agente de área.
8. **Cerrar.** `/commit`. Recuerda al usuario que escriba el README del componente con sus palabras y sugiere 1–2
   preguntas de «explícame por qué…» útiles para entrevistas.
