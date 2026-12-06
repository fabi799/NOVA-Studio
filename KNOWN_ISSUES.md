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

## Defectos y brechas detectados en auditoría de código (`v5.0.0-rc.4`, 2026-12-06)

Contrastando la documentación con el código fuente real en `develop` (`1a41690`) se identificaron los siguientes defectos activos (rastreados con criterios de aceptación en [ROADMAP.md](ROADMAP.md)):

### Críticos (`P0`)
1. **`P0-01` — Caché `Renderer.staticLayers` no invalidada al editar:** `MainWindow.ForceRenderNow()` (`src/NOVA.Studio/MainWindow.xaml.cs`) no invoca `Renderer.Invalidate()`, por lo que editar capas estáticas (`Text`, `Icon`, `Rectangle`, `Ellipse`, `Line`) en `EditorView` no refresca visualmente su `DrawingGroup` cacheado mientras `reuse: true`.
2. **`P0-02` — Techo artificial de 4 FPS (`250 ms`) en `MainWindow.OnTick`:** `minFrameMs` aplica `Math.Min(Runtime.Preferences.FrameMs, 250)` (con `FrameMs = 1000` por defecto → siempre `250 ms`), limitando GIFs, animaciones y suavizado a 4 FPS pese a `RenderHz`/`AnimationFps`.
3. **`P0-03` — Comparación de versiones RC en `UpdateService`:** `UpdateService.TryParseTagVersion` (`src/NOVA.Core/Updates/UpdateService.cs`) recorta los sufijos `-rc.*`, haciendo que desde `5.0.0.0` (`SettingsView.OnCheckUpdatesClick`) nunca se detecten actualizaciones a `v5.0.0-rc.X` ni a `v5.0.0` estable.
4. **`P0-04` — Restauración de copia de seguridad no recarga `AppRuntime`:** `SettingsView.OnRestoreBackupClick` (`src/NOVA.Studio/Views/SettingsView.xaml.cs`) restaura archivos en disco con `MigrationService.RestoreBackup`, pero no recarga `Preferences`, `PerformanceOptions` ni `Project` en memoria; al cerrar la app, `OnWindowClosing` sobrescribe la restauración con los valores antiguos en memoria.
5. **`P0-05` — Suspensión de Windows no envía `SCREEN_OFF (108)`:** en `Device.Loop` (`src/NOVA.Core/Protocol/Device.cs`), cuando `RuntimeState.Suspended` es `true` se llama a `Close()` sin emitir antes `Protocol.Command(108)`, pudiendo dejar la pantalla física encendida durante suspensión (`HW-05`).
6. **`P0-06` — Flags `[Run]` en `installer/NOVA.Studio.iss`:** `--install-config --auto --hidden --restore` y el lanzamiento `postinstall` utilizan `runascurrentuser` sin `shellexec` frente al manifiesto `requireAdministrator`, lo que puede impedir registrar la tarea elevada o provocar `CreateProcess error 740` según el contexto UAC.

### Prioridad alta (`P1`) y brechas de UI
7. **`P1-01` — `ThumbnailService` no cableado en `LibraryView`:** `LibraryView.xaml.cs` decodifica `BitmapImage` directamente sin caché mtime y crea `new Renderer()` en el hilo UI por cada proyecto/plantilla en cada refresco.
8. **`P1-02` — `Renderer.AsyncGifLoading` inactivo y `failedImages` no thread-safe:** `AppRuntime` no habilita `AsyncGifLoading = true` y el `Task.Run` de `Renderer.cs` escribe en `failedImages` (un `Dictionary` no sincronizado).
9. **`P1-03` — Autoguardado borra `Runtime.Dirty`:** `MainWindow.OnTick` pone `Runtime.Dirty = false` al guardar `autosave.json`, ocultando el indicador de cambios sin guardar aunque el proyecto en `CurrentProjectPath` no se haya guardado.
10. **`P1-04` — Desalineación menor de perfiles y límites:** `MigrationService` mapea v4 a `Eficiencia`/`Fluidez` en lugar de `Ultraeficiente`/`Rendimiento visual`; `SettingsView` limita `GamingFps` a `1..60` y `SmoothMs` a `0..2000` mientras `Configuration.Normalize` usa `1..30` y `0..5000`.
11. **`P1-05` — `"Diseño alternativo"` sin implementar:** `MainWindow.OnTick` solo aplica `"Apagar"` para `LockAction`/`IdleAction`, y `SettingsView` no expone aún `LockAction`, `IdleAction`, `IdleSeconds`, `Eco`, `Exclusions` ni `GamingApps`.
12. **Brechas de UI secundarias (`P2`):** `LibraryView.OnDeleteItemClick` borra sin confirmación (`P2-01`); `EditorView` no tiene controles para editar `layer.Rules` ni `layer.Shadow` (`P2-02`) ni distribución/paneo (`P2-03`); cambiar `Motherboard` en `SettingsView` requiere reinicio no indicado.

## Limitaciones ambientales conocidas

- **Ausencia de pantalla física USB en el portátil:** Toda comprobación USB física está pendiente de ejecución en el ordenador de sobremesa ([HARDWARE_VALIDATION.md](HARDWARE_VALIDATION.md)).
- **Inno Setup (`ISCC.exe`) no instalado en el portátil:** La compilación local del `.iss` se verificará en GitHub Actions (`windows-latest`) o tras instalar Inno Setup 6.
- **Ejecución estándar sin elevación en sandbox/pruebas:** El manifiesto `requireAdministrator` del `.exe` impide lanzar el ejecutable directamente sin UAC; los tests y comprobaciones automatizadas cargan los ensamblados vía `dotnet test` / `dotnet ...NOVA.Studio.dll`.
