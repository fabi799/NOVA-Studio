# HANDOFF.md — Traspaso entre sesiones, equipos y agentes

- **Última actualización:** 2026-12-07 (pausa controlada en mitad de la validación integral de `v5.0.0-rc.5`)
- **Entorno de esta sesión:** Windows 11 (`10.0.26300.0` x64), Intel Core i5-14600K (20 hilos), NVIDIA GeForce RTX 5070 (12 227 MiB VRAM, driver `621.47`), 31,70 GiB RAM, `.NET SDK 10.0.404` (`Microsoft.NETCore.App 10.0.15`), pantalla USB `VID_1A86&PID_5722` detectada en `COM3` (ocupada por la instancia elevada de producción del usuario; no interrumpida durante las pruebas aisladas).
- **Repositorio privado (fuente):** `https://github.com/fabi799/NOVA-Studio`
- **Repositorio público (binarios/actualizaciones sin token):** `https://github.com/fabi799/NOVA-Studio-Releases`
- **Rama activa (pausa):** `fix/v5-rc5-black-window-and-perf` (creada desde `develop` @ `5220a5b`).
- **Rama `develop`:** en `5220a5b` (pendiente de fusionar `fix/v5-rc5-black-window-and-perf` cuando finalicen las mediciones reales y el soak de 60 min).
- **Rama `main`:** preservada intacta en `b6b25c8` (`v4.0.0-baseline`) — **no fusionar** hasta completar validación física (`HW-01`..`HW-08`).

---

## Estado al pausar (2026-12-07)

### Completado y verificado en `fix/v5-rc5-black-window-and-perf`
- **`P0-08` — Corrección estructural de la ventana negra al reiniciar Windows (`9c4ad3f`):**
  - **Causa raíz confirmada:** la tarea programada `\NOVA Studio` lanzaba `NOVA.Studio.exe --startup` con `StartHidden=true` y `SoftwareRender=true`. En v5.0 `App.cs` usaba `Opacity = 0.0` + `application.Run(window)` en una ventana WPF no layered (`AllowsTransparency="False"`, `RenderMode.SoftwareOnly`) sin el `Hide()` que v4.0 tenía en `Loaded`, dejando una ventana negra opaca `1280×760` abierta permanentemente.
  - **Solución estructural:** `ShutdownMode.OnExplicitShutdown` + `MainWindow.PrepareHiddenStartup()` (`WindowInteropHelper.EnsureHandle()` + `HwndSource.AddHook` sin llamar a `Show()` ni tocar `Opacity`), carga diferida de `HomeView` hasta `RestoreWindow()`, `EventWaitHandleAcl` en `App.CreateOpenSignalEvent`, limpieza de entradas residuales `HKCU\...\Run\NOVA Studio` en `installer/NOVA.Studio.iss`, y reducción de wakeups dormidos en `Device.cs` (`3000 ms → 30000 ms` en `Simulation || Suspended`).
  - **Verificación `[TEST]` + `[REAL]`:**
    - `Release x64` y `Debug x64`: **`0 errores, 0 advertencias`**.
    - `NOVA.Studio.Tests.dll`: **`50/50` aprobadas** (`0 failed`, incluye `HiddenStartupCreatesHwndWithoutShowingWindowOrBlackSurface` y `LaunchPolicyAndOpenSignalEventSupportHiddenStartupAndSingleInstance`).
    - Verificación out-of-process `--verify-hidden-startup`: **`passed: true`**, `hiddenStartupMs: 373.7`, `hwndCreated: true`, `hiddenWin32IsWindowVisible: false`, `hiddenOpacity: 1`, `hiddenViewDeferred: true`, `restoredWin32IsWindowVisible: true`.
    - Prueba de instancia única aislada (`--isolated-instance`): segunda instancia sale con código `0` sin duplicar proceso.
- **Scripts de validación real preparados (en `scripts/`):**
  - `scripts/run-endurance.ps1`: ampliado de forma retrocompatible con `-IsolatedId`, `-ForceSimulation`, `-StartHidden`, `-ProfileOverride`, contadores GDI/USER, I/O disco, memoria comprometida y `nvidia-smi`.
  - `scripts/run-real-perf-suite.ps1`: batería automatizada de 3 repeticiones comparando equipo cerrado, `v4.0.0`, `RC5-before` (`5220a5b`) y `RC5-after` (lanzando vía `dotnet NOVA.Studio.dll` para igualdad sin UAC y usando `GetSystemTimes` independiente del idioma).
  - `scripts/run-gpu-gaming-ab.ps1`: comparativa A/B en carga 3D OpenGL real sobre la NVIDIA RTX 5070 (sin vsync, `wglSwapIntervalEXT(0)`, 3 repeticiones × 6 configuraciones: cerrado, v4.0.0, Equilibrado, Ultraeficiente, Modo Gaming, Rendimiento visual).

### Pendiente al retomar (orden exacto)
1. Ejecutar `powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".\scripts\run-real-perf-suite.ps1" -OutDir "<carpeta>\perf-results" -Repetitions 3 -SampleWindowSeconds 15` (~9-10 min, se pausó cuando iba por `rc5-after-ultra [rep 1/3]`).
2. Ejecutar `powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".\scripts\run-gpu-gaming-ab.ps1" -OutDir "<carpeta>\gaming-ab" -Repetitions 3 -MeasureSeconds 20` (~8 min).
3. Ejecutar prueba prolongada real de 60 minutos:
   `powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".\scripts\run-endurance.ps1" -Minutes 60 -SampleSeconds 30 -IsolatedId soak60 -ForceSimulation -StartHidden -OutputCsv "<carpeta>\soak_60min.csv"`
4. Verificar compilaciones finales `Release x64` y `Debug x64` (`0 errores, 0 advertencias`) y `50/50` tests.
5. Fusionar `fix/v5-rc5-black-window-and-perf` en `develop` (`--no-ff`), actualizar toda la documentación persistente (`BENCHMARKS.md`, `DECISIONS.md` ADR-012, `ROADMAP.md`, `KNOWN_ISSUES.md`, `HARDWARE_VALIDATION.md`, `PROJECT_SPEC.md`, `CHANGELOG.md`, `README.md`, `HANDOFF.md`) y esperar CI verde (`NOVA Studio CI`).
6. Si todos los criterios de aceptación pasan: etiquetar y publicar `v5.0.0-rc.5` (pre-release en `develop`, verificando `NOVA-Studio-Setup.exe`, portable `.zip` y `SHA256SUMS.txt` en `NOVA-Studio` y `NOVA-Studio-Releases`, notas de release y comprobación en vivo de `UpdateService`).

---

## Pruebas NO realizadas todavía

- `[REAL PENDIENTE]` Batería completa `run-real-perf-suite.ps1`, comparativa GPU A/B en RTX 5070 (`run-gpu-gaming-ab.ps1`) y soak real de 60 minutos (`run-endurance.ps1 -Minutes 60`).
- `[HW PENDIENTE]` Validación física directa sobre `COM3` (`HW-01`..`HW-08`: pantalla USB Turing Smart Screen `VID_1A86&PID_5722`, suspensión física `CMD 108`, prueba UAC/instalador elevado `P0-06`, ETW en juego comercial real).

---

## Advertencias importantes

- **NO** matar la instancia instalada en producción (`C:\Program Files\NOVA Studio\NOVA.Studio.exe`) ni tocar `%LocalAppData%\NOVA Studio\data`. Usar siempre `--isolated-instance <id>` en pruebas locales.
- **NO** tocar `main` (`v4.0.0-baseline`) ni publicar `v5.0.0` estable hasta completar validación física.
- En consolas Windows donde `git`/`gh` no estén en `$env:PATH`, usar `C:\Program Files\Git\cmd\git.exe` y `C:\Program Files\GitHub CLI\gh.exe`.
- Para ejecutar tests usar `dotnet tests/NOVA.Studio.Tests/bin/x64/Release/net10.0-windows7.0/NOVA.Studio.Tests.dll`.
