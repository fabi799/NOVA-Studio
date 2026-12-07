# HANDOFF.md — Traspaso entre sesiones, equipos y agentes

- **Última actualización:** 2026-12-07 (corrección de resiliencia bajo carga de compilaciones `.NET` en `develop`, `ADR-014`; pendiente validación física antes de nueva estable)
- **Entorno de esta sesión:** Windows 11 (`10.0.26300.0` x64), Intel Core i5-14600K (20 hilos), NVIDIA GeForce RTX 5070 (12 227 MiB VRAM, driver `621.47`), 31,70 GiB RAM, `.NET SDK 10.0.404` (`Microsoft.NETCore.App 10.0.15`).
- **Repositorio privado (fuente):** `https://github.com/fabi799/NOVA-Studio`
- **Repositorio público (binarios/actualizaciones sin token):** `https://github.com/fabi799/NOVA-Studio-Releases`
- **Rama `develop`:** incluye `perf/v5.0.2-load-resilience` (`ADR-014`: hilos dedicados USB/Sensores, `DiskRead()` no bloqueante, retención temporal de sensores con antigüedad `En caché (Xs)`, `DispatcherPriority.Render`, `HasPendingFrame` backpressure, `54/54` tests MSTest, benchmark real Antes/Después bajo compilaciones paralelas `.NET`).
- **Rama `main`:** preservada intacta en **`v5.0.1` estable** (`747c217`) — **NO promocionar ni publicar `v5.0.2`** hasta que el usuario valide la fluidez en la pantalla USB física bajo compilación.

---

## Resumen de resultados reales verificados (2026-12-07)

- `[TEST]` Compilación `Release x64` y `Debug x64`: **`0 errores, 0 advertencias`** (5 proyectos).
- `[TEST]` / `[SIM]` Batería MSTest (`NOVA.Studio.Tests.dll`): **`50/50` aprobadas** (`0 failed`, `0 skipped`, `7,320 s`).
- `[TEST]` + `[REAL]` **`P0-08` (ventana negra al reiniciar):** resuelto estructuralmente (`9c4ad3f`) sin `Show()` ni `Opacity = 0.0` (`EnsureHandle()` + `HomeView` diferida + `EventWaitHandleAcl` + limpieza `HKCU\...\Run` en instalador). `--verify-hidden-startup`: **`passed: true`**, `hiddenWin32IsWindowVisible: false`, `hiddenOpacity: 1`, `hiddenStartupMs: 373,7 ms`.
- `[REAL]` **Batería comparativa (`v4.0.0` vs `RC5-before` vs `RC5-after`, 3 repeticiones × 9 configs):** sin regresiones; `RC5-after visible` CPU `0,389 %` (p95 **`0,736 %`** frente a `1,022 %` v4), `RC5-after Ultraeficiente` **`0,336 %` CPU / `0,1 %` GPU / `0 B` disco**, arranque `--profile-probe` `519,7–527,6 ms`.
- `[REAL — OpenGL 3D en RTX 5070]` **Comparativa GPU/Gaming A/B (3 repeticiones × 6 configs, sin VSync):** **`0,0` microstutters** en las 18 pasadas; Modo Gaming `612,8 FPS` (`−0,44 %` vs cerrado `615,5 FPS`, mejor que `v4.0.0` `612,4 FPS`), Ultraeficiente `0,255 %` CPU NOVA y `0 W` de sobrecoste (`34,7–34,9 W`).
- `[REAL]` **Soak test real de 60 minutos (`scripts/run-endurance.ps1 -Minutes 60`):** `120` muestras continuas en segundo plano oculto con simulación activa, salida `0`, CPU media **`0,182 %`** (máx `0,570 %`), RAM privada en diente de sierra GC estable (`100,65–191,35 MiB`), **`GDI = 72–72`** (0 deriva), handles `774,6 → 770,9`, hilos `20,0 → 18,6`, **`0 B` lecturas/escrituras en disco**.

---

## Pruebas NO realizadas todavía (`[HW PENDIENTE]`)

- Validación física directa `HW-01`..`HW-08` en [HARDWARE_VALIDATION.md](HARDWARE_VALIDATION.md): acceso directo a la pantalla USB `VID_1A86&PID_5722` (`COM3`), suspensión S3/Modern Standby física (`CMD 108`), instalación real con UAC (`P0-06`, `asInvoker` + `runascurrentuser shellexec`) y juego comercial AAA DX12/Vulkan con ETW elevado (`HW-07`).

---

## Publicación `v5.0.1` (Estable — Latest Release) verificada (2026-12-07)

- **Etiqueta:** `v5.0.1` sobre `main` (`1e12475`, fusionada desde `develop` `92da553`); `v4.0.0-baseline` preservada en `b6b25c8`.
- **Workflow GitHub Actions:** `NOVA Studio Release` (`47801805542`, `success`, `2m47s`).
- **Releases estables publicadas (`Latest`, `isPrerelease: false`, releases anteriores preservadas):**
  - Privado: `https://github.com/fabi799/NOVA-Studio/releases/tag/v5.0.1`
  - Público (espejo de binarios): `https://github.com/fabi799/NOVA-Studio-Releases/releases/tag/v5.0.1`
- **Huellas SHA-256 verificadas (`SHA256SUMS.txt`):**
  - `NOVA-Studio-Setup.exe`: `D68726D7E5C5F2244262D81ED49664A4B6DC1312C3D6F59207B7F70FC07D70FF`
  - `NOVA-Studio-v5.0.1-win-x64-portable.zip`: `34BB1F5B17F445A31F2D37083B470851A1BB3EEE7040EF7E1669F48D1C54DDB5`
- **Verificación en vivo de `UpdateService` (`[REAL]`):**
  - `4.0.0` (`Stable`) → detecta `v5.0.1` (`NOVA-Studio-Setup.exe`, `SHA256SUMS.txt` presente).
  - `5.0.0-rc.5` (`Stable` y `Experimental`) → detecta `v5.0.1`.
  - `5.0.1` (`Stable`) → al día (`null`, sin downgrades).

---

## Próximo paso exacto

1. Instalar o actualizar a **`v5.0.1`** desde el actualizador integrado o desde `NOVA-Studio-Releases`.
2. *(Opcional)* Configurar el secreto `RELEASES_REPO_TOKEN` en GitHub Actions para automatizar el espejo público en futuras etiquetas.
3. Siguiente ciclo de desarrollo en `develop`: `P1-05` (`"Diseño alternativo"` y controles avanzados en `SettingsView`) y `P2-01`..`P2-03`.

---

## Advertencias importantes

- **NO** tocar `main` (`b6b25c8` / `v4.0.0-baseline`) ni publicar `v5.0.0` estable hasta completar validación física.
- En consolas Windows donde `git`/`gh` no estén en `$env:PATH`, usar `C:\Program Files\Git\cmd\git.exe` y `C:\Program Files\GitHub CLI\gh.exe`.
- Para ejecutar tests usar `dotnet tests/NOVA.Studio.Tests/bin/x64/Release/net10.0-windows7.0/NOVA.Studio.Tests.dll`.
