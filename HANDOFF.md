# HANDOFF.md — Estado exacto para continuidad entre sesiones

- **Última actualización:** 2026-12-05
- **Equipo actual:** Portátil de desarrollo (Windows NT 10.0.26300.0 x64, .NET 10.0.404, sin pantalla USB física)
- **Repositorio remoto:** `https://github.com/fabi799/NOVA-Studio` (privado)
- **Rama actual:** `develop`
- **Tag base v4.0.0:** `v4.0.0-baseline` en `main` (`b6b25c8`)
- **Estado de fases:**
  - **Fase 0:** Completada (`v4.0.0-baseline` + `BENCHMARKS.md` + repo `NOVA-Studio` + 12 docs).
  - **Fase 1:** Completada en `fix/v5-baseline-stability` y fusionada en `develop` (9 bugs confirmados resueltos, pruebas separadas en `tests/NOVA.Studio.Tests`).
  - **Fase 2:** Completada en `refactor/v5-modular-architecture` y fusionada en `develop` (`NOVA.Core`, `NOVA.Rendering`, `NOVA.Studio`, `AppRuntime`, `TrayController`).
  - **Fase 3:** Completada en `feature/simulation-engine` y fusionada en `develop` (`VirtualScreenPort`, `SimulatedSensorSource`, `SimulationController`).
  - **Fase 4:** Completada en `feature/design-system-shell` y fusionada en `develop`.
  - **Fase 5:** Completada en `feature/studio-views-editor` y fusionada en `develop` (7 vistas completas `HomeView`, `EditorView`, `LibraryView`, `SensorsView`, `DeviceView`, `SettingsView`, `DiagnosticsView`, indicador de capas fuera de lienzo, `History` O(1); `0 errores`, `20/20` tests passing).
  - **Siguiente paso inmediato:** Iniciar **Fase 6** (`git checkout -b feature/performance-optimizations develop`): optimización extrema de renderizado, suavizado, sensores, ETW O(1), GIF `LockBits` + async, caché LRU 48 MiB, `ThumbnailService`, SIMD RGB565 y USB `BandDiff`, re-ejecutando `NOVA.Studio.Benchmarks`.

## Comprobaciones ejecutadas en la última sesión

- `dotnet test tests/NOVA.Studio.Tests/NOVA.Studio.Tests.csproj -c Release --no-restore` → `16/16` pruebas aprobadas en `2,31 s` (`0 errores`).
- Baseline CLI `v4.0.0`: `--selftest=0`, `--v2-checks=0`, `--v3-checks=0` (antes de retirar flags QA de producción).
- `dotnet run --project benchmarks/NOVA.Studio.Benchmarks/NOVA.Studio.Benchmarks.csproj -c Release` → completado (exit `0`), resultados v4.0.0 en [BENCHMARKS.md](BENCHMARKS.md).

## Archivos locales excluidos intencionadamente de Git

`NOVA Studio/`, `Setup.exe` y el perfil `.nova` personal permanecen únicamente en el disco local para validación de compatibilidad en modo lectura y **no deben subirse al repositorio**.
