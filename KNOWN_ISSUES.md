# KNOWN_ISSUES.md — Errores conocidos y limitaciones actuales

## Bugs confirmados de v4.0.0 (resueltos en Fase 1)

1. ~~`Startup.Scheduled(false)` (`FileNotFoundException`)~~ → Corregido con `IsTaskMissingException` cubriendo `FileNotFoundException` y `COMException (0x80070002)` `[TEST]`.
2. ~~Bloqueo permanente ETW tras eventos perdidos~~ → Corregido con seguimiento delta (`lastEventsLost`) y recuperación automática `[TEST]`.
3. ~~Orden incorrecto en `MainWindow.OnClosing`~~ → Corregido guardando antes de desregistrar señales y eventos `[TEST compilación]`.
4. ~~Avisos infinitos en barra de estado~~ → Corregido con TTL automático y `DismissNotice()` `[TEST]`.
5. ~~Colisión de caché de texto `Icon` vs `Text`~~ → Corregido diferenciando `Kind == "Icon"` en `DrawText` `[TEST]`.
6. ~~Directorios de respaldo vacíos en `Deployment`~~ → Corregido creando respaldo solo si hay archivos reales migrados `[TEST]`.
7. ~~Menú de bandeja duplicado en `MainWindow..ctor`~~ → Eliminado el menú previo a `ConfigureTray()`.
8. ~~Desbordamiento visual de uptime >24 h~~ → Corregido prefijo de días cuando `TotalDays >= 1`.
9. ~~Nombres reservados Windows no bloqueados en `Store.Resolve`~~ → Bloqueados (`CON`, `PRN`, `AUX`, `NUL`, `COM1`–`9`, `LPT1`–`9`) `[TEST]`.
10. ~~Instalador con ruta personal acoplada (`Setup.exe` v4.0.0)~~ → Sustituido por `installer/NOVA.Studio.iss` 100 % portable con rutas relativas (compilación verificable en GitHub Actions `windows-latest` o con Inno Setup 6 local).

## Defectos de auditoría `v5.0.0-rc.4` resueltos en candidata `v5.0.0-rc.5` (2026-12-07)

1. ~~`P0-01` — Caché `Renderer.staticLayers` no invalidada al editar~~ → Resuelto mediante firma por valor `StaticLayerSignature` + `InvalidateLayer` `[TEST]`.
2. ~~`P0-02` — Techo artificial de 4 FPS (`250 ms`) en `MainWindow.OnTick`~~ → Resuelto con `FrameScheduler` monotónico (`Environment.TickCount64`) respetando `RenderHz`/`AnimationFps`/`GamingFps`/`SendHz` `[TEST]`.
3. ~~`P0-03` — Comparación de versiones RC en `UpdateService`~~ → Resuelto con `SemVersion` SemVer 2.0 y `GetCurrentAppVersion` leyendo `AssemblyInformationalVersion` `[TEST]`.
4. ~~`P0-04` — Restauración de respaldo sin recarga en memoria~~ → Resuelto con pre-validación, copia `pre-restore`, rollback automático y `AppRuntime.ReloadFromDisk` `[TEST]`.
5. ~~`P0-05` — Suspensión Windows sin `SCREEN_OFF (108)`~~ → Resuelto en `Device.Loop` emitiendo `CMD 108` antes de cerrar el puerto `[SIM]` (`[HW PENDIENTE]` en `HW-05`).
6. ~~`P1-01` — `ThumbnailService` no cableado en `LibraryView`~~ → Integrado con caché LRU 24 MiB, `SemaphoreSlim(2)`, `GetProjectThumbnail` y carga asíncrona cancelable `[TEST]`.
7. ~~`P1-02` — `AsyncGifLoading` inactivo y `failedImages` no thread-safe~~ → `ConcurrentDictionary`, cachés estáticas bloqueadas, `AsyncGifLoading = true` y bucles sin LINQ `[TEST]`.
8. ~~`P1-03` — Autoguardado borra `Runtime.Dirty`~~ → Separado `RecoveryDirty` de `Dirty` con omisión de escrituras redundantes `[TEST]`.
9. ~~`P1-04` — Desalineación de perfiles y límites~~ → `MigrationService` `schema.json` v3 canónico y constantes de límites compartidas en `PerformanceOptions` `[TEST]`.
10. ~~`P0-08` — Ventana negra permanente al reiniciar Windows (`--startup` oculto)~~ → Resuelto estructuralmente mediante `ShutdownMode.OnExplicitShutdown` + `MainWindow.PrepareHiddenStartup()` (`EnsureHandle()` sin `Show()` ni `Opacity = 0.0`), carga diferida de `HomeView`, `EventWaitHandleAcl` y limpieza de `HKCU\...\Run\NOVA Studio` en el instalador (`9c4ad3f`) `[TEST]` + `[REAL]`.

## Problemas abiertos y brechas pendientes

### Parcialmente corregido (requiere validación real)
1. **`P0-06` — Instalador Inno Setup y privilegios mínimos (`asInvoker`):** `app.manifest` cambiado a `asInvoker`, `--install-config` ejecutado elevado y `postinstall` con `runascurrentuser shellexec` (`57ede2c`). **Permanece abierto hasta validar UAC, tarea elevada y ausencia de Error 740 en instalación Windows real (`HW-06`, `HW-08`).**

### Pendientes (`P1` / `P2`)
2. **`P1-05` — `"Diseño alternativo"` sin implementar:** `MainWindow.OnTick` solo aplica `"Apagar"` para `LockAction`/`IdleAction`, y `SettingsView` no expone aún `LockAction`, `IdleAction`, `IdleSeconds`, `Eco`, `Exclusions` ni `GamingApps`.
3. **Brechas de UI secundarias (`P2`):** `LibraryView.OnDeleteItemClick` borra sin confirmación (`P2-01`); `EditorView` no tiene controles para editar `layer.Rules` ni `layer.Shadow` (`P2-02`) ni distribución/paneo (`P2-03`); cambiar `Motherboard` en `SettingsView` requiere reinicio no indicado.

## Limitaciones ambientales conocidas

- **Ausencia de pantalla física USB en el portátil:** Toda comprobación USB física está pendiente de ejecución en el ordenador de sobremesa ([HARDWARE_VALIDATION.md](HARDWARE_VALIDATION.md)).
- **Inno Setup (`ISCC.exe`) no instalado en el portátil:** La compilación local del `.iss` se verificará en GitHub Actions (`windows-latest`) o tras instalar Inno Setup 6.
- **Ejecución estándar sin elevación en sandbox/pruebas:** El manifiesto `requireAdministrator` del `.exe` impide lanzar el ejecutable directamente sin UAC; los tests y comprobaciones automatizadas cargan los ensamblados vía `dotnet test` / `dotnet ...NOVA.Studio.dll`.
