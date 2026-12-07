# HANDOFF.md — Traspaso entre sesiones, equipos y agentes

- **Última actualización:** 2026-12-07 (benchmark final 11 escenarios + optimización `ADR-013` en `develop`; `v5.0.0` estable retenida por bloqueo físico `HW-01`..`HW-08`)
- **Entorno de esta sesión:** Windows 11 (`10.0.26300.0` x64), Intel Core i5-14600K (20 hilos), NVIDIA GeForce RTX 5070 (12 227 MiB VRAM, driver `621.47`), 31,70 GiB RAM, `.NET SDK 10.0.404` (`Microsoft.NETCore.App 10.0.15`), consola sin elevación (`SHELL_ELEVATED=False`), instancia instalada `NOVA.Studio.exe 5.0.0-rc.5` activa (`PID 26388`, `VisibleWin32Windows=0`, ocupando `COM3`).
- **Repositorio privado (fuente):** `https://github.com/fabi799/NOVA-Studio`
- **Repositorio público (binarios/actualizaciones sin token):** `https://github.com/fabi799/NOVA-Studio-Releases`
- **Rama activa:** `develop` (incluye optimización `ADR-013` y benchmark final de 11 escenarios).
- **Última pre-release publicada:** `v5.0.0-rc.5` (en `NOVA-Studio` y `NOVA-Studio-Releases`).
- **Rama `main`:** preservada intacta en `b6b25c8` (`v4.0.0-baseline`) — **NO fusionada ni etiquetada `v5.0.0`** hasta completar `HW-01`..`HW-08` en sesión elevada con acceso exclusivo a `COM3`.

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

## Publicación `v5.0.0-rc.5` (Pre-release) verificada (2026-12-07)

- **Etiqueta:** `v5.0.0-rc.5` sobre `develop` (`97cbd51`), `main` preservada intacta en `b6b25c8` (`v4.0.0-baseline`).
- **Workflows GitHub Actions:** `NOVA Studio CI` (`47792070944`, `success`) y `NOVA Studio Release` (`47792632339`, `success`).
- **Pre-releases publicados (`isPrerelease: true`):**
  - Privado: `https://github.com/fabi799/NOVA-Studio/releases/tag/v5.0.0-rc.5`
  - Público (espejo de binarios): `https://github.com/fabi799/NOVA-Studio-Releases/releases/tag/v5.0.0-rc.5` *(nota: `RELEASES_REPO_TOKEN` no está configurado en Actions, por lo que los 3 artefactos verificados del CI se replicaron tras comprobar sus SHA-256)*.
- **Huellas SHA-256 verificadas (`SHA256SUMS.txt`):**
  - `NOVA-Studio-Setup.exe` (`54,75 MiB`): `801C15B50F82EC2A21E11E62835B36208C813BFCB4D09CE08D70277D02A39427`
  - `NOVA-Studio-v5.0.0-rc.5-win-x64-portable.zip` (`69,36 MiB`): `C9A2ECBAB4C19EAC101081158DBC1A3D89095131AD6A5635C507038C36216FBB`
- **Verificación en vivo de `UpdateService` (`[REAL]`):** desde `5.0.0-rc.4` en canal `Experimental` detecta `v5.0.0-rc.5` (`NOVA-Studio-Setup.exe`, `SHA256SUMS.txt` presente); en canal `Stable` ignora correctamente el pre-release.

---

## Próximo paso exacto

1. Instalar `NOVA-Studio-Setup.exe` (`v5.0.0-rc.5`) desde `NOVA-Studio-Releases` en el PC de sobremesa con la pantalla física (`COM3`) para completar `HW-01`..`HW-08` y validar el reinicio físico sin ventana negra.
2. (Opcional) Configurar el secreto `RELEASES_REPO_TOKEN` en `fabi799/NOVA-Studio` para que futuras etiquetas repliquen automáticamente a `NOVA-Studio-Releases`.
3. Una vez superado `HW-01`..`HW-08`, autorizar la fusión `develop` → `main` y la publicación de `v5.0.0` estable.

---

## Advertencias importantes

- **NO** tocar `main` (`b6b25c8` / `v4.0.0-baseline`) ni publicar `v5.0.0` estable hasta completar validación física.
- En consolas Windows donde `git`/`gh` no estén en `$env:PATH`, usar `C:\Program Files\Git\cmd\git.exe` y `C:\Program Files\GitHub CLI\gh.exe`.
- Para ejecutar tests usar `dotnet tests/NOVA.Studio.Tests/bin/x64/Release/net10.0-windows7.0/NOVA.Studio.Tests.dll`.
