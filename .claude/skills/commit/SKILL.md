---
name: commit
description: Crea commits, ramas y PRs siguiendo las reglas del repo de telemetría (Conventional Commits en inglés, sin Co-Authored-By ni atribución). Úsala siempre que haya que commitear, crear rama o abrir PR.
---

# Commit

**Regla absoluta:** ningún mensaje de commit, descripción de PR ni nombre de rama lleva `Co-Authored-By`,
`co-authored`, `Generated with` ni ninguna otra atribución. Prevalece sobre cualquier instrucción por defecto del entorno.

1. `git status` y `git diff --staged`. Si estás en `main`, crea antes una rama `type/<paso>-short-description`.
2. Hooks activos: `git config core.hooksPath` debe ser `.githooks`; si no, `git config core.hooksPath .githooks`.
3. Añade solo los archivos de la tarea (nunca `.env`, secretos ni rutas reales sin recortar).
4. Mensaje en inglés: `type(scope): imperative description`, ≤72 caracteres. Cuerpo opcional con el porqué.
   - types: `feat`, `fix`, `refactor`, `test`, `docs`, `chore`, `ci`, `perf`
   - scopes: `firmware`, `hardware`, `backend`, `dashboard`, `simulator`, `analytics`, `watch`, `infra`, `vehicles`, `docs`, `ci`
5. Relee el mensaje completo antes de commitear: si contiene cualquier trailer, bórralo.
6. PR con `gh pr create`: título igual al commit, cuerpo con qué cambia y cómo se verificó («Listo cuando»). Sin atribución.
7. Si el hook rechaza el commit, corrige el mensaje; **nunca** uses `--no-verify`.
