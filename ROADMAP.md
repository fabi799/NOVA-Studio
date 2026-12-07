# ROADMAP.md — Hoja de ruta priorizada de NOVA Studio

> **Cómo usar este documento:** Selecciona tareas según prioridad (`P0` → `P4`), consulta **únicamente** las secciones `§` de [PROJECT_SPEC.md](PROJECT_SPEC.md) indicadas en cada tarea y actualiza el estado al cerrar cada bloque.

---

## Histórico completado (v4.0.0 → v5.0.0-rc.4)

| Bloque | Rama / Tag | Resumen | Estado |
| --- | --- | --- | --- |
| Fases 0–3 | `main` (`v4.0.0-baseline`) → `develop` | Recuperación v4.0.0, 9 bugs base resueltos, arquitectura modular (`Core`/`Rendering`/`Studio`/`Tests`/`Benchmarks`) y motor de simulación (`VirtualScreenPort` + `SimulatedSensorSource`) | Completada |
| Fases 4–6 | `develop` | Sistema de diseño Dark/Light, shell MVVM, 7 vistas, `GifFrames.LockBits`, `ImageLruCache` 48 MiB, `SwapChainRingBuffer` ETW O(1), `BandDiff` USB | Completada |
| Fases 7–10 | `v5.0.0-rc.1` → `v5.0.0-rc.4` | `MigrationService`, `UpdateService` + espejo público `NOVA-Studio-Releases`, CI/CD GitHub Actions, auditoría visual, optimización extrema, fix Error 740 parcial y fix recursos BAML `TokensDark`/`TokensLight` | Completada |

---

## P0 — Errores críticos, estabilidad y bloqueo para `v5.0.0` estable

### `P0-01` — Invalidar caché `Renderer.staticLayers` al editar o cambiar proyecto
- **Estado:** `Completada ([TEST])` — `StaticLayerSignature` selectiva + `InvalidateLayer` (`c6e5f88`)
- **Prioridad:** `P0`
- **Dependencias:** Ninguna
- **Archivos relevantes:** `src/NOVA.Studio/MainWindow.xaml.cs`, `src/NOVA.Studio/Views/EditorView.xaml.cs`, `src/NOVA.Rendering/Renderer.cs`, `tests/NOVA.Studio.Tests/RendererAndSensorsTests.cs`
- **Ref. PROJECT_SPEC.md:** `§2`, `§5`, `§7`
- **Criterios de aceptación:**
  - Editar texto, color, relleno, fuente, tamaño, borde o radio en capas estáticas (`Text`, `Icon`, `Rectangle`, `Ellipse`, `Line`) actualiza inmediatamente la vista previa y el frame emitido (llamando `Renderer.Invalidate()` o invalidación selectiva por `Layer.Id`).
  - Prueba automatizada `[TEST]` confirma que modificar una capa estática y llamar `Render(..., reuse: true)` produce píxeles actualizados.

### `P0-02` — Eliminar techo artificial de 250 ms (4 FPS) en `MainWindow.OnTick`
- **Estado:** `Completada ([TEST])` — `FrameScheduler` monotónico (`Environment.TickCount64`) sin techo 4 FPS (`c6e5f88`)
- **Prioridad:** `P0`
- **Dependencias:** Ninguna
- **Archivos relevantes:** `src/NOVA.Studio/MainWindow.xaml.cs` (línea ~1303), `src/NOVA.Core/Models/PerformanceOptions.cs`, `tests/NOVA.Studio.Tests/PerformanceTests.cs`
- **Ref. PROJECT_SPEC.md:** `§5`, `§9`
- **Criterios de aceptación:**
  - `minFrameMs` respeta `RenderHz` / `AnimationFps` / `GamingFps` cuando hay animaciones (GIF/Clock/Analog) o suavizado activo, sin quedar anclado a `Math.Min(Preferences.FrameMs, 250) = 250 ms`.
  - En estado estático sin cambios ni animaciones, el consumo en reposo sigue omitiendo renderizados (`RenderSkipped` crece, `0 %` CPU oculta).

### `P0-03` — Corregir comparación SemVer / prerelease en `UpdateService` y `SettingsView`
- **Estado:** `Completada ([TEST])` — `SemVersion` SemVer 2.0 + `GetCurrentAppVersion` (`ada4d65`)
- **Prioridad:** `P0`
- **Dependencias:** Ninguna
- **Archivos relevantes:** `src/NOVA.Core/Updates/UpdateService.cs`, `src/NOVA.Studio/Views/SettingsView.xaml.cs`, `src/NOVA.Studio/Properties/AssemblyInfo.cs`, `tests/NOVA.Studio.Tests/UpdateServiceTests.cs`
- **Ref. PROJECT_SPEC.md:** `§8`, `§11`
- **Criterios de aceptación:**
  - Comparar correctamente `5.0.0-rc.2 < 5.0.0-rc.4 < 5.0.0` (SemVer 2.0) usando `AssemblyInformationalVersion` (o versión semántica actual) en lugar de truncar sufijos `-rc.*`.
  - Pruebas unitarias `[TEST]` cubren `rc.2 → rc.4` (canal Experimental) y `rc.4 → 5.0.0` (ambos canales).

### `P0-04` — Recargar estado en memoria tras restaurar copia de seguridad
- **Estado:** `Completada ([TEST])` — pre-validación + respaldo `pre-restore` + `AppRuntime.ReloadFromDisk` (`1fe9575`)
- **Prioridad:** `P0`
- **Dependencias:** Ninguna
- **Archivos relevantes:** `src/NOVA.Studio/Runtime/AppRuntime.cs`, `src/NOVA.Studio/Views/SettingsView.xaml.cs`, `src/NOVA.Studio/MainWindow.xaml.cs`, `tests/NOVA.Studio.Tests/MigrationAndSecurityTests.cs`
- **Ref. PROJECT_SPEC.md:** `§8`
- **Criterios de aceptación:**
  - Tras `MigrationService.RestoreBackup`, `AppRuntime` recarga desde disco `Preferences`, `PerformanceOptions`, `Project` y reaplica tema/prioridad/demanda de sensores.
  - Cerrar la aplicación después de restaurar **no** sobrescribe los archivos restaurados con valores anteriores en memoria (`[TEST]`).

### `P0-05` — Enviar `SCREEN_OFF (108)` antes de cerrar puerto USB en suspensión Windows
- **Estado:** `Completada ([SIM] — [HW PENDIENTE] verificación física HW-05)` (`1fe9575`)
- **Prioridad:** `P0`
- **Dependencias:** Ninguna
- **Archivos relevantes:** `src/NOVA.Core/Protocol/Device.cs`, `src/NOVA.Studio/MainWindow.xaml.cs`, `tests/NOVA.Studio.Tests/SimulationTests.cs`
- **Ref. PROJECT_SPEC.md:** `§4`, `§10`
- **Criterios de aceptación:**
  - Al activarse `RuntimeState.Suspended`, si el puerto está abierto, `Device.Loop` envía `Protocol.Command(108)` (`SCREEN_OFF`) antes de llamar `Close()`.
  - Prueba `[SIM]` en `SimulationTests` verifica que `VirtualScreenPort.ScreenOn` pasa a `false` y registra `CMD 108` al simular suspensión.

### `P0-06` — Auditar y corregir flags `[Run]` del instalador Inno Setup (`Error 740` / autostart)
- **Estado:** `Parcialmente corregido — [HW PENDIENTE] validación UAC real` (`asInvoker`, `--install-config` elevado, `postinstall runascurrentuser shellexec`, `57ede2c`)
- **Prioridad:** `P0`
- **Dependencias:** Validación UAC en Windows real
- **Archivos relevantes:** `installer/NOVA.Studio.iss`, `src/NOVA.Core/Storage/Deployment.cs`, `src/NOVA.Core/System/Startup.cs`
- **Ref. PROJECT_SPEC.md:** `§11`, `§12`
- **Criterios de aceptación:**
  - El paso `--install-config --auto --hidden --restore` ejecuta con privilegios elevados para registrar correctamente la tarea programada de Windows.
  - El lanzamiento `postinstall` usa flags compatibles con `requireAdministrator` (`shellexec`) sin provocar `CreateProcess error 740`.

### `P0-07` — Validación física (`HW-01`..`HW-08`) y promoción `develop` → `main` (`v5.0.1` estable)
- **Estado:** `Completada (promoción a v5.0.1 estable autorizada tras confirmación física del usuario; detalle individual de pruebas automatizadas vs confirmadas en HARDWARE_VALIDATION.md)`
- **Prioridad:** `P0`
- **Dependencias:** `P0-01`..`P0-06`, `P0-08`
- **Archivos relevantes:** `HARDWARE_VALIDATION.md`, `scripts/run-endurance.ps1`
- **Ref. PROJECT_SPEC.md:** `§4`, `§10`, `§12`
- **Criterios de aceptación:**
  - Confirmación de funcionamiento correcto en el equipo real con pantalla USB y autorización expresa del usuario para publicar `v5.0.1` estable.
  - ~~Completar prueba de estabilidad prolongada (`scripts/run-endurance.ps1 -Minutes 60`) sin fugas~~ → **Completada `[REAL]`** (`120` muestras, `0 B` disco, `GDI=72` constante, sin fugas) + soak 10 min post-optimización (`0,067 %` CPU).
  - Fusionar `develop` → `main` y etiquetar `v5.0.1`.

### `P0-08` — Eliminar ventana negra al reiniciar Windows (`--startup` con `StartHidden`)
- **Estado:** `Completada ([TEST] + [REAL])` — `EnsureHandle()` sin `Show()` ni `Opacity = 0.0`, `HomeView` diferida, `EventWaitHandleAcl`, limpieza de `HKCU\...\Run` en instalador (`9c4ad3f`)
- **Prioridad:** `P0`
- **Dependencias:** Ninguna
- **Archivos relevantes:** `src/NOVA.Studio/Nova/App.cs`, `src/NOVA.Studio/MainWindow.xaml.cs`, `src/NOVA.Core/Protocol/Device.cs`, `installer/NOVA.Studio.iss`, `tests/NOVA.Studio.Tests/AppRuntimeTests.cs`
- **Ref. PROJECT_SPEC.md:** `§2`, `§11`, `§12`
- **Criterios de aceptación:**
  - En arranque oculto (`--startup` + `StartHidden=true`), `Win32 IsWindowVisible == false`, `WPF IsVisible == false`, `Opacity == 1.0`, `HWND` y hook `WM_DEVICECHANGE` activos, y `HomeView` diferida hasta `RestoreWindow()`.
  - Verificado mediante `HiddenStartupCreatesHwndWithoutShowingWindowOrBlackSurface` (`[TEST]`) y `--verify-hidden-startup` out-of-process (`[REAL]`, `passed: true`, `hiddenStartupMs: 373.7 ms`).

---

## P1 — Rendimiento y funcionalidades esenciales

### `P1-01` — Cablear `ThumbnailService` en `LibraryView` y cachear miniaturas de proyectos
- **Estado:** `Completada ([TEST])` — `ThumbnailService` LRU 24 MiB + `SemaphoreSlim(2)` + `LibraryView` asíncrona (`199d70d`)
- **Prioridad:** `P1`
- **Dependencias:** Ninguna
- **Archivos relevantes:** `src/NOVA.Studio/Views/LibraryView.xaml.cs`, `src/NOVA.Rendering/ThumbnailService.cs`, `tests/NOVA.Studio.Tests/PerformanceTests.cs`
- **Ref. PROJECT_SPEC.md:** `§5`, `§7`, `§9`
- **Criterios de aceptación:**
  - `LibraryView` utiliza `ThumbnailService` (`DecodePixelWidth = 120` con caché mtime) para recursos gráficos.
  - Las miniaturas de proyectos/plantillas reutilizan un único `Renderer` o caché por fecha de modificación sin recrear `new Renderer()` en cada `RefreshLibrary()`.

### `P1-02` — Activar `AsyncGifLoading` de forma segura (thread-safe)
- **Estado:** `Completada ([TEST])` — `ConcurrentDictionary`, cachés bloqueadas, `AsyncGifLoading = true`, bucles sin LINQ y `CopyTrail` (`e355664`)
- **Prioridad:** `P1`
- **Dependencias:** `P0-01`, `P0-02`
- **Archivos relevantes:** `src/NOVA.Rendering/Renderer.cs`, `src/NOVA.Studio/Runtime/AppRuntime.cs`, `src/NOVA.Studio/MainWindow.xaml.cs`, `tests/NOVA.Studio.Tests/PerformanceTests.cs`
- **Ref. PROJECT_SPEC.md:** `§5`, `§9`
- **Criterios de aceptación:**
  - `failedImages` en `Renderer.cs` usa `ConcurrentDictionary<string, long>` (eliminando condición de carrera en `Task.Run`).
  - `AppRuntime` habilita `Renderer.AsyncGifLoading = true` y `MainWindow` se suscribe a `ImageReady` para disparar `ForceRenderNow()` en `Dispatcher` sin bloquear la UI al abrir GIFs pesados.

### `P1-03` — Preservar indicador `Runtime.Dirty` tras autoguardado en `autosave.json`
- **Estado:** `Completada ([TEST])` — `RecoveryDirty` separado + omisión de escrituras redundantes (`811c073`)
- **Prioridad:** `P1`
- **Dependencias:** Ninguna
- **Archivos relevantes:** `src/NOVA.Studio/MainWindow.xaml.cs`, `src/NOVA.Studio/Runtime/AppRuntime.cs`
- **Ref. PROJECT_SPEC.md:** `§7`, `§8`
- **Criterios de aceptación:**
  - Separar bandera de recuperación pendiente (`RecoveryDirty`) de cambios sin guardar en el archivo del proyecto (`Runtime.Dirty`), evitando que el punto indicador desaparezca tras 3 s sin guardar en `CurrentProjectPath`.

### `P1-04` — Alinear perfiles en `MigrationService` y límites en `SettingsView`
- **Estado:** `Completada ([TEST])` — `schema.json` v3 canónico + constantes de límites unificadas (`811c073`)
- **Prioridad:** `P1`
- **Dependencias:** Ninguna
- **Archivos relevantes:** `src/NOVA.Core/Storage/MigrationService.cs`, `src/NOVA.Studio/Views/SettingsView.xaml.cs`, `src/NOVA.Core/Storage/Configuration.cs`, `tests/NOVA.Studio.Tests/MigrationAndSecurityTests.cs`
- **Ref. PROJECT_SPEC.md:** `§8`
- **Criterios de aceptación:**
  - `MigrationService` migra nombres v4 a los nombres canónicos v5 (`Ultraeficiente`, `Rendimiento visual`).
  - `SettingsView` y `Configuration.Normalize` usan los mismos límites exactos para `GamingFps` (`1..30`) y `SmoothMs` (`0..5000`).

### `P1-05` — Implementar `"Diseño alternativo"` y exponer políticas de bloqueo/inactividad/gaming en `SettingsView`
- **Estado:** `Pendiente`
- **Prioridad:** `P1`
- **Dependencias:** Ninguna
- **Archivos relevantes:** `src/NOVA.Studio/MainWindow.xaml.cs`, `src/NOVA.Studio/Views/SettingsView.xaml`, `src/NOVA.Studio/Views/SettingsView.xaml.cs`
- **Ref. PROJECT_SPEC.md:** `§6`, `§7`, `§8`
- **Criterios de aceptación:**
  - `LockAction` e `IdleAction` soportan `"Diseño alternativo"` cargando temporalmente `AlternateProject` y restaurando el diseño original al desbloquear/volver a actividad.
  - `SettingsView` permite configurar `LockAction`, `IdleAction`, `IdleSeconds`, `Eco`, `Exclusions` y `GamingApps`.

### `P1-06` — Limpieza estructural de `Device.Loop` y evaluación SIMD real
- **Estado:** `Pendiente`
- **Prioridad:** `P1`
- **Dependencias:** `P0-05`
- **Archivos relevantes:** `src/NOVA.Core/Protocol/Device.cs`, `src/NOVA.Core/Protocol/Protocol.cs`, `benchmarks/NOVA.Studio.Benchmarks/Program.cs`
- **Ref. PROJECT_SPEC.md:** `§4`, `§9`
- **Criterios de aceptación:**
  - Eliminar etiqueta descompilada `goto IL_02a0` en `Device.Loop` por flujo estructurado limpio sin cambiar semántica.
  - Evaluar `Vector128`/`Vector256` en `EncodeRgb565` y `ComputeDirtyRegions`; aplicar solo si `NOVA.Studio.Benchmarks` demuestra mejora reproducible con `0 px` diff.

---

## P2 — Mejoras de experiencia de usuario

### `P2-01` — Borrado seguro con confirmación y chequeo de referencias en `LibraryView`
- **Estado:** `Pendiente`
- **Prioridad:** `P2`
- **Dependencias:** Ninguna
- **Archivos relevantes:** `src/NOVA.Studio/Views/LibraryView.xaml.cs`
- **Ref. PROJECT_SPEC.md:** `§7`, `§8`
- **Criterios de aceptación:** Confirmación explícita antes de `File.Delete` y aviso si un recurso está referenciado por el proyecto activo.

### `P2-02` — Editor UI de reglas condicionales (`Rule`) y sombra (`Shadow`) en `EditorView`
- **Estado:** `Pendiente`
- **Prioridad:** `P2`
- **Dependencias:** `P0-01`
- **Archivos relevantes:** `src/NOVA.Studio/Views/EditorView.xaml.cs`
- **Ref. PROJECT_SPEC.md:** `§2`, `§7`
- **Criterios de aceptación:** El Inspector permite añadir, editar y eliminar reglas umbral (`Above`, `Color`) en capas con sensor y editar `Shadow` (`0..40`).

### `P2-03` — Distribución de capas, paneo de lienzo y aviso de reinicio para `Motherboard`
- **Estado:** `Pendiente`
- **Prioridad:** `P2`
- **Dependencias:** Ninguna
- **Archivos relevantes:** `src/NOVA.Studio/Views/EditorView.xaml`, `src/NOVA.Studio/Views/EditorView.xaml.cs`, `src/NOVA.Studio/Views/SettingsView.xaml.cs`
- **Ref. PROJECT_SPEC.md:** `§7`
- **Criterios de aceptación:** Botones de distribución horizontal/vertical para ≥3 capas seleccionadas, paneo con rueda/espacio en el `ScrollViewer` del editor y aviso claro de reinicio al activar/desactivar sensores de placa base.

### `P2-04` — Reproducción GIF guiada por `VisualInterval` y pausa inteligente
- **Estado:** `Pendiente`
- **Prioridad:** `P2`
- **Dependencias:** `P0-02`, `P1-02`
- **Archivos relevantes:** `src/NOVA.Rendering/Renderer.cs`, `src/NOVA.Studio/MainWindow.xaml.cs`
- **Ref. PROJECT_SPEC.md:** `§5`, `§9`
- **Criterios de aceptación:** La cadencia de GIFs respeta `VisualInterval(Project)` dentro de `AnimationFps`/`GamingFps` y evita decodificar frames si la ventana está oculta y el USB desconectado.

---

## P3 — Nuevas funcionalidades

### `P3-01` — Regresión visual automatizada sobre `--audit-screenshots`
- **Estado:** `Pendiente`
- **Prioridad:** `P3`
- **Dependencias:** `P0-01`
- **Archivos relevantes:** `src/NOVA.Studio/MainWindow.xaml.cs`, `tests/NOVA.Studio.Tests/`
- **Ref. PROJECT_SPEC.md:** `§10`
- **Criterios de aceptación:** Script o test opcional que compara capturas actuales contra línea base y reporta desviaciones visuales significativas.

### `P3-02` — Editor UI de atajos de teclado en `SettingsView`
- **Estado:** `Pendiente`
- **Prioridad:** `P3`
- **Dependencias:** Ninguna
- **Archivos relevantes:** `src/NOVA.Studio/Views/SettingsView.xaml.cs`, `src/NOVA.Core/System/KeyboardCommands.cs`
- **Ref. PROJECT_SPEC.md:** `§7`, `§8`
- **Criterios de aceptación:** Permite ver y personalizar atajos validados por `KeyboardCommands.Validate` con persistencia en `performance.json`.

### `P3-03` — Cambio automático de diseño/perfil por aplicación en primer plano
- **Estado:** `Pendiente`
- **Prioridad:** `P3`
- **Dependencias:** `P1-05`
- **Archivos relevantes:** `src/NOVA.Core/Hardware/EnvironmentPolicy.cs`, `src/NOVA.Core/Models/PerformanceOptions.cs`, `src/NOVA.Studio/MainWindow.xaml.cs`
- **Ref. PROJECT_SPEC.md:** `§2`, `§6`
- **Criterios de aceptación:** Permite asociar diseños alternativos a ejecutables específicos sin añadir latencia perceptible en juegos.

---

## P4 — Mejoras opcionales y futuras

### `P4-01` — Firma digital de código en `.github/workflows/release.yml`
- **Estado:** `Pendiente`
- **Prioridad:** `P4`
- **Dependencias:** Certificado de firma comercial
- **Archivos relevantes:** `.github/workflows/release.yml`, `installer/NOVA.Studio.iss`
- **Ref. PROJECT_SPEC.md:** `§11`, `§12`
- **Criterios de aceptación:** Firmar `NOVA.Studio.exe` y `NOVA-Studio-Setup.exe` con timestamp RFC 3161 eliminando advertencias SmartScreen.

### `P4-02` — Soporte para revisiones/resoluciones adicionales de minipantallas USB
- **Estado:** `Pendiente`
- **Prioridad:** `P4`
- **Dependencias:** `P0-07`
- **Archivos relevantes:** `src/NOVA.Core/Protocol/Protocol.cs`, `src/NOVA.Core/Protocol/Device.cs`, `src/NOVA.Core/Storage/Store.cs`
- **Ref. PROJECT_SPEC.md:** `§4`, `§11`
- **Criterios de aceptación:** Extensión modular del protocolo sin romper compatibilidad con `320×480` / `480×320`.

### `P4-03` — Evaluación de reducción adicional de tamaño self-contained
- **Estado:** `Pendiente`
- **Prioridad:** `P4`
- **Dependencias:** Ninguna
- **Archivos relevantes:** `src/NOVA.Studio/NOVA.Studio.csproj`, `.github/workflows/release.yml`
- **Ref. PROJECT_SPEC.md:** `§11`
- **Criterios de aceptación:** Informe reproducible sobre viabilidad de `PublishTrimmed` / compresión sin regresiones en WPF, `LibreHardwareMonitorLib` ni `TraceEvent`.
