# HANDOFF.md — Traspaso entre sesiones, equipos y agentes

- **Última actualización:** 2026-12-06
- **Entorno de esta sesión:** Windows x64, `.NET SDK 10.0.404` (`Microsoft.NETCore.App 10.0.15`), sin Inno Setup local (`ISCC.exe` ausente) y sin validación física USB ejecutada en esta sesión.
- **Repositorio privado (fuente):** `https://github.com/fabi799/NOVA-Studio`
- **Repositorio público (binarios/actualizaciones sin token):** `https://github.com/fabi799/NOVA-Studio-Releases`
- **Rama activa:** `develop`
- **Rama `main`:** preservada en `b6b25c8` (`v4.0.0-baseline`) — **no fusionar** hasta cerrar `P0-01`..`P0-07`.
- **Último commit de código relevante:** `1a41690` (`v5.0.0-rc.4` — fix tracking `TokensDark.xaml`/`TokensLight.xaml` y test BAML `EmbeddedWpfThemeAndViewResourcesExist`).
- **Etiquetas existentes:** `v4.0.0-baseline` (`main`), `v5.0.0-rc.1`, `v5.0.0-pre-opt`, `v5.0.0-rc.2`, `v5.0.0-rc.3`, `v5.0.0-rc.4` (`develop`).

---

## Últimas modificaciones (sesión 2026-12-06)

- Recuperado el repositorio completo desde GitHub en el workspace local sobre `develop` (`1a41690`, `v5.0.0-rc.4`).
- Auditado el código real (`NOVA.Core`, `NOVA.Rendering`, `NOVA.Studio`, `NOVA.Studio.Tests`, `installer`, `.github/workflows`) contrastándolo contra la documentación existente.
- Creado/actualizado el sistema de memoria persistente multi-agente (Antigravity + OpenAI Codex) optimizado por lectura selectiva.
- Aplicadas mejoras mínimas y verificadas de infraestructura sin alterar lógica de producción (`src/`):
  - `NOVA.Studio.sln`: corregida línea duplicada `Debug|x64.ActiveCfg` → `Debug|x64.Build.0` para `NOVA.Studio`.
  - `installer/NOVA.Studio.iss` + `.github/workflows/release.yml`: parametrizado `MyAppVersion` con `#ifndef` y `/DMyAppVersion=<tag>`.
  - `.github/workflows/ci.yml`: añadido `workflow_dispatch` para ejecuciones manuales.

### Archivos creados / modificados
- **Creado:** `DECISIONS.md`
- **Actualizados:** `AGENTS.md`, `PROJECT_SPEC.md`, `HANDOFF.md`, `ROADMAP.md`, `CHANGELOG.md`, `README.md`, `ARCHITECTURE.md`, `KNOWN_ISSUES.md`, `NOVA.Studio.sln`, `installer/NOVA.Studio.iss`, `.github/workflows/ci.yml`, `.github/workflows/release.yml`.

---

## Trabajo en curso

- Ningún cambio sin commitear. Árbol limpio y sincronizado en `develop`.

---

## Problemas pendientes (resumen auditado en código real)

Detalle completo en [KNOWN_ISSUES.md](KNOWN_ISSUES.md) y plan accionable en [ROADMAP.md](ROADMAP.md):
- **`P0-01`**: `MainWindow.ForceRenderNow()` no invalida `Renderer.staticLayers`, dejando desactualizadas las ediciones sobre capas `Text`/`Icon`/`Rectangle`/`Ellipse`/`Line`.
- **`P0-02`**: `MainWindow.OnTick` impone un techo artificial de `250 ms` (4 FPS) en `minFrameMs` que frena GIFs, animaciones y suavizado.
- **`P0-03`**: `UpdateService.TryParseTagVersion` descarta sufijos `-rc.X`, impidiendo detectar actualizaciones desde builds `v5.0.0-rc.*`.
- **`P0-04`**: `SettingsView.OnRestoreBackupClick` restaura archivos en disco pero no recarga `AppRuntime` en memoria (el cierre sobrescribe la restauración).
- **`P0-05`**: `Device.Loop` cierra el puerto en suspensión sin enviar `SCREEN_OFF (108)`.
- **`P0-06`**: Revisar flags `[Run]` (`runascurrentuser` / `shellexec`) en `installer/NOVA.Studio.iss` frente a `requireAdministrator` y `--install-config`.
- **`P0-07`**: Validación física pendiente (`HW-01`..`HW-08` en [HARDWARE_VALIDATION.md](HARDWARE_VALIDATION.md)).
- **`P1-01`..`P1-05`**: `ThumbnailService` sin cablear en `LibraryView`, `AsyncGifLoading` desactivado y `failedImages` no thread-safe, `Runtime.Dirty` borrado por autosave, desalineación de perfiles/límites en `MigrationService`/`SettingsView`, `"Diseño alternativo"` sin implementar.

---

## Pruebas realizadas y resultados reales (2026-12-06)

- `[TEST]` `dotnet restore NOVA.Studio.sln` → correcto (5 proyectos).
- `[TEST]` `dotnet build NOVA.Studio.sln -c Release -p:Platform=x64 --no-restore -m:1` → **`0 errores, 0 advertencias`** (5 proyectos).
- `[TEST]` `dotnet build NOVA.Studio.sln -c Debug -p:Platform=x64 --no-restore -m:1` → **`0 errores, 0 advertencias`** (5 proyectos, incluyendo `NOVA.Studio` tras corregir `NOVA.Studio.sln`).
- `[TEST]` / `[SIM]` `dotnet tests/NOVA.Studio.Tests/bin/x64/Release/net10.0-windows7.0/NOVA.Studio.Tests.dll` → **`38/38` aprobadas** (`failed: 0`, `skipped: 0`, `6,711 s`).

## Pruebas NO realizadas todavía

- `[HW PENDIENTE]` Comunicación física USB con Turing Smart Screen (`VID_1A86&PID_5722`): lista `HW-01`..`HW-08` en [HARDWARE_VALIDATION.md](HARDWARE_VALIDATION.md) y soak test `scripts/run-endurance.ps1 -Minutes 60`.
- `[CI PENDIENTE]` Compilación local de `installer/NOVA.Studio.iss` (`ISCC.exe` no instalado en este equipo; se valida automáticamente en GitHub Actions `NOVA Studio CI` al hacer `push`).
- Re-medición en tiempo real (`--profile-probe` / `NOVA.Studio.Benchmarks`) tras resolver los bugs `P0`/`P1`.

---

## Próximo paso exacto

1. Crear una rama `fix/v5-rc5-critical-bugs` desde `develop`.
2. Corregir en bloque acotado y verificable **`P0-01`, `P0-02`, `P0-03`, `P0-04` y `P0-05`** siguiendo [ROADMAP.md](ROADMAP.md) y añadiendo pruebas automatizadas de regresión `[TEST]`/`[SIM]` para cada uno.
3. Si la siguiente sesión se realiza en el PC de sobremesa con la pantalla física conectada, ejecutar además `HW-01`..`HW-08` en [HARDWARE_VALIDATION.md](HARDWARE_VALIDATION.md).

---

## Advertencias importantes

- En consolas Windows donde `git`/`gh` no estén en `$env:PATH`, usar `C:\Program Files\Git\cmd\git.exe` y `C:\Program Files\GitHub CLI\gh.exe`.
- Para ejecutar tests usar `dotnet tests/NOVA.Studio.Tests/bin/x64/Release/net10.0-windows7.0/NOVA.Studio.Tests.dll` (`dotnet test NOVA.Studio.sln` falla sin configuración VSTest debido a `EnableMSTestRunner=true`).
- El instalador `NOVA-Studio-Setup.exe` no tiene firma digital comercial (avisos SmartScreen esperables).
- Nunca subir `NOVA Studio/`, `Setup.exe`, `*.nova`, `data/`, credenciales ni logs personales.
