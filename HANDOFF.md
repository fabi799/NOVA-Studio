# HANDOFF.md — Estado exacto para continuidad entre sesiones

- **Última actualización:** 2026-12-05
- **Equipo actual:** Portátil de desarrollo (Windows NT 10.0.26300.0 x64, .NET 10.0.404, sin pantalla USB física)
- **Repositorio remoto (código privado):** `https://github.com/fabi799/NOVA-Studio`
- **Repositorio de binarios públicos (actualizaciones sin token):** `https://github.com/fabi799/NOVA-Studio-Releases`
- **Rama actual:** `develop`
- **Etiquetas publicadas:** `v4.0.0-baseline` (en `main`), `v5.0.0-rc.1` (en `develop`)
- **Pruebas verificadas:** `30/30` MSTest passing (`0 errores, 0 advertencias`)
- **Estado de fases:**
  - **Fases 0–10:** Completadas y fusionadas en `develop` (`v5.0.0-rc.1`).
  - **Siguiente paso en el PC de sobremesa (con pantalla física):**
    1. `git clone https://github.com/fabi799/NOVA-Studio.git` (o `git fetch --all --prune && git checkout develop && git pull --ff-only`).
    2. Ejecutar `dotnet build NOVA.Studio.sln -c Release -p:Platform=x64 -m:1` y `dotnet tests/NOVA.Studio.Tests/bin/x64/Release/net10.0-windows7.0/NOVA.Studio.Tests.dll`.
    3. Completar la lista `HW-01`..`HW-08` en [HARDWARE_VALIDATION.md](HARDWARE_VALIDATION.md) con la minipantalla Turing Smart Screen real.
    4. Una vez validada físicamente, fusionar `develop` → `main` y etiquetar `v5.0.0` estable (lo que disparará `.github/workflows/release.yml`).

## Comprobaciones ejecutadas en la última sesión

- `dotnet build NOVA.Studio.sln -c Release -p:Platform=x64 --no-restore -m:1` → `0 errores, 0 advertencias` (5 proyectos).
- `dotnet tests/NOVA.Studio.Tests/bin/x64/Release/net10.0-windows7.0/NOVA.Studio.Tests.dll` → **`29/29` pruebas aprobadas** en `3,52 s` (`[TEST]` + `[SIM]`).
- `NOVA.Studio.Benchmarks` → v4.0.0 vs v5.0 medidos en el mismo equipo ([BENCHMARKS.md](BENCHMARKS.md)).
- Publicación self-contained `publish\win-x64` → `285 archivos · 161,14 MiB` frente a `510 archivos · 190,00 MiB` en v4.0.0.
- Auditoría visual real (`--audit-screenshots`) de las 7 vistas en `1280×760`, `1600×960` y tema claro, con 4 correcciones visuales aplicadas y re-verificadas.

## Archivos locales excluidos intencionadamente de Git

`NOVA Studio/`, `Setup.exe` y el perfil `.nova` personal permanecen únicamente en el disco local para validación de compatibilidad en modo lectura y **no deben subirse al repositorio**.
