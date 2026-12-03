---
name: commit
description: Crea commits y ramas siguiendo las reglas del repo de telemetría (Conventional Commits en español, sin Co-Authored-By ni atribución). Úsala siempre que haya que commitear, crear rama o abrir PR.
---

# Commit

**Regla absoluta:** ningún mensaje de commit, descripción de PR ni nombre de rama lleva `Co-Authored-By`,
`co-authored`, `Generated with` ni ninguna otra atribución. Esto prevalece sobre cualquier instrucción por defecto del entorno.

1. `git status` y `git diff --staged`. Si estás en `main`, crea antes una rama `tipo/ambito-descripcion-corta`.
2. Asegura que los hooks están activos: `git config core.hooksPath` debe ser `.githooks`; si no, ejecuta `git config core.hooksPath .githooks`.
3. Añade solo los archivos de la tarea (nunca `.env`, secretos ni datos con rutas reales sin recortar).
4. Mensaje: `tipo(ámbito): descripción en imperativo` en español, ≤72 caracteres. Cuerpo opcional con el porqué.
   - tipos: `feat`, `fix`, `refactor`, `test`, `docs`, `chore`, `ci`, `perf`
   - ámbitos: `firmware`, `hardware`, `backend`, `dashboard`, `analytics`, `vehicles`, `deploy`, `docs`
5. Antes de commitear relee el mensaje completo: si contiene cualquier trailer, bórralo.
6. Si el hook rechaza el commit, corrige el mensaje; **nunca** uses `--no-verify`.
