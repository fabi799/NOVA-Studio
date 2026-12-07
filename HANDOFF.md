# HANDOFF.md — Traspaso entre sesiones, equipos y agentes

- **Última actualización:** 2026-12-07
- **Entorno de esta sesión:** Windows NT 10.0.26300.0 x64 (20 núcleos), `.NET SDK 10.0.404` (`Microsoft.NETCore.App 10.0.15`), sin Inno Setup local (`ISCC.exe` validado en GitHub Actions `windows-latest`) y sin pantalla USB física conectada.
- **Repositorio privado (fuente):** `https://github.com/fabi799/NOVA-Studio`
- **Repositorio público (binarios/actualizaciones sin token):** `https://github.com/fabi799/NOVA-Studio-Releases`
- **Rama activa:** `develop` (candidata **`v5.0.0-rc.5`** integrada y lista como artefacto CI, **sin etiqueta `v5.0.0-rc.5` creada** por política de publicación).
- **Ramas de trabajo subidas a GitHub:** `fix/v5-rc5-critical-bugs`, `perf/v5-rc5-efficiency`, `develop`.
- **Rama `main`:** preservada intacta en `b6b25c8` (`v4.0.0-baseline`) — **no fusionar** hasta completar validación física (`HW-01`..`HW-08`).

---

## Últimas modificaciones (sesión 2026-12-07 — Fases 1 a 6)

- **Fase 1 (`fix/v5-rc5-critical-bugs` → fusionada en `develop`):**
  - `P0-01`: invalidación selectiva `StaticLayerSignature` + `Renderer.InvalidateLayer` (`c6e5f88`).
  - `P0-02`: `FrameScheduler` monotónico sobre `Environment.TickCount64` sin techo artificial de 4 FPS (`c6e5f88`).
  - `P0-03`: `SemVersion` SemVer 2.0 en `UpdateService` + `AssemblyInformationalVersion("5.0.0-rc.5")` (`ada4d65`).
  - `P0-04`: `MigrationService.RestoreBackup` con pre-validación, `pre-restore` y rollback + `AppRuntime.ReloadFromDisk` (`1fe9575`).
  - `P0-05`: envío de `CMD 108` (`SCREEN_OFF`) en `Device.Loop` antes de cerrar puerto en suspensión (`1fe9575`).
  - `P0-06`: manifiesto `asInvoker` + flags `[Run]` corregidos en `installer/NOVA.Studio.iss` + guardia `--migrate` (`57ede2c`). **Pendiente de validación UAC real.**
- **Fase 2 y 3 (`perf/v5-rc5-efficiency` → fusionada en `develop`):**
  - `P1-01`: `ThumbnailService` LRU 24 MiB + `SemaphoreSlim(2)` + `LibraryView` asíncrona cancelable (`199d70d`).
  - `P1-02`: `AsyncGifLoading = true` thread-safe (`ConcurrentDictionary`, cachés bloqueadas, bucles sin LINQ, `CopyTrail`) (`e355664`).
  - `P1-03` + `P1-04`: separación `Dirty`/`RecoveryDirty`, `schema.json` v3 canónico y límites unificados (`811c073`).
  - Benchmarks ampliados (`de7186c`) y comparativa real Antes (`8b7b6ef`) vs Después registrada en [BENCHMARKS.md](BENCHMARKS.md).
- **Fase 6:** actualizados `BENCHMARKS.md`, `DECISIONS.md` (`ADR-009`..`ADR-011`), `ROADMAP.md`, `KNOWN_ISSUES.md`, `HARDWARE_VALIDATION.md`, `PROJECT_SPEC.md`, `CHANGELOG.md` y `HANDOFF.md`.

---

## Pruebas realizadas y resultados reales (2026-12-07)

- `[TEST]` `dotnet build NOVA.Studio.sln -c Release -p:Platform=x64 --no-restore -m:1` → **`0 errores, 0 advertencias`** (5 proyectos).
- `[TEST]` `dotnet build NOVA.Studio.sln -c Debug -p:Platform=x64 --no-restore -m:1` → **`0 errores, 0 advertencias`** (5 proyectos).
- `[TEST]` / `[SIM]` `dotnet tests/NOVA.Studio.Tests/bin/x64/Release/net10.0-windows7.0/NOVA.Studio.Tests.dll` → **`48/48` aprobadas** (`failed: 0`, `skipped: 0`, `7,012 s`; las 38 originales + 10 nuevas regresiones).
- `[TEST]` / `[SIM]` Comparativa en mismo equipo (`--profile-probe` + `NOVA.Studio.Benchmarks`, ver [BENCHMARKS.md](BENCHMARKS.md)):
  - Arranque: `702,3 ms → 537,0 ms` (**−23,5 %**).
  - Asignaciones en reposo oculto: `1,58 → 0,00 KiB/s` (**−100 %**, `0 B` disco, `0 GC`).
  - CPU segundo plano con sensores (`[SIM]`): `0,156 % → 0,078 %` (**−50,0 %**).
  - `ThumbnailService` (15 PNGs): carga fría `13,757 ms` → caché caliente `0,498 ms` (`0,02 KiB/op`, `0 GC`).

## Pruebas NO realizadas todavía

- `[HW PENDIENTE]` Validación física completa `HW-01`..`HW-08` en [HARDWARE_VALIDATION.md](HARDWARE_VALIDATION.md) (pantalla USB Turing Smart Screen `VID_1A86&PID_5722`, suspensión física `CMD 108`, prueba UAC/instalador `P0-06`, ETW en juego real y `scripts/run-endurance.ps1 -Minutes 60`).

---

## Próximo paso exacto

1. Descargar el artefacto `nova-studio-dev-win-x64` (`NOVA-Studio-Setup.exe`) generado por GitHub Actions `NOVA Studio CI` en `develop` (o compilar en el PC de sobremesa con la pantalla física conectada).
2. Ejecutar las comprobaciones físicas **`HW-01`..`HW-08`** (incluyendo verificación UAC de `P0-06` con `asInvoker` y `runascurrentuser shellexec`).
3. Si todo valida en hardware real, autorizar y crear la etiqueta `v5.0.0-rc.5` (o fusionar `develop` → `main` y etiquetar `v5.0.0` estable).
4. Opcionalmente, en un siguiente bloque de software abordar `P1-05` (`"Diseño alternativo"` + controles avanzados en `SettingsView`) y `P2-01`..`P2-03`.

---

## Advertencias importantes

- **NO** crear etiquetas `v*` ni fusionar a `main` sin autorización expresa (las etiquetas `v*` disparan `.github/workflows/release.yml` y publican binarios en `NOVA-Studio-Releases`).
- En consolas Windows donde `git`/`gh` no estén en `$env:PATH`, usar `C:\Program Files\Git\cmd\git.exe` y `C:\Program Files\GitHub CLI\gh.exe`.
- Para ejecutar tests usar `dotnet tests/NOVA.Studio.Tests/bin/x64/Release/net10.0-windows7.0/NOVA.Studio.Tests.dll`.
