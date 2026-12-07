# CHANGELOG.md — Historial de cambios

Todos los cambios relevantes de este proyecto se documentan aquí siguiendo formato cronológico inverso.

## [5.0.2] — 2026-12-07 (Estable, rama `main`)

Versión estable publicada tras validación física del usuario bajo compilaciones paralelas.

### Resiliencia bajo carga extrema (compilaciones paralelas `.NET`, `ADR-014`)
- **Independencia total de hilos respecto al `ThreadPool`:** `Device` migrado a hilo dedicado `NOVA-USB-Device` (`ThreadPriority.AboveNormal`) y `Sensors` a hilo dedicado `NOVA-Sensors` (`ThreadPriority.BelowNormal`) usando `AutoResetEvent` + `ManualResetEventSlim`, evitando inanición por saturación del `ThreadPool`.
- **Aislamiento de I/O de disco:** `Sensors.DiskRead()` (`DriveInfo.GetDrives()`) desacoplado de forma no bloqueante con guarda atómica para que la saturación NTFS durante compilaciones no detenga el sondeo de CPU/GPU/RAM.
- **Anti-starvation y backpressure sin perjudicar juegos:** `Equilibrado` cambia prioridad base a `Normal` (conservando bajada automática a `BelowNormal` en `Modo Gaming` y `Ultraeficiente`), `MainWindow.tickTimer` sube a `DispatcherPriority.Render` y se añade `Device.HasPendingFrame` para omitir renders redundantes mientras el puerto serie sigue enviando (`66 → 0` fotogramas perdidos).
- **Retención temporal de últimos valores válidos de sensores con antigüedad:** ventana en dos niveles en `Reading`/`Sensors`/`Renderer` (`En caché (Xs)` + sufijo compacto `(Xs)` en capas `Sensor` y opacidad `0,78` en `Bar`/`Gauge`/`Chart` hasta `max(30 s, 10×intervalo)`, expirando a `N/D` solo ante pérdida prolongada; `306,7 → 0` lecturas `N/D` bajo compilaciones paralelas).
- **Pruebas y benchmark:** suite MSTest ampliada a **`54/54` aprobadas** (`0 errores, 0 advertencias`); benchmark real reproducible en `scripts/run-load-resilience-bench.ps1` (+39,6 % FPS USB, −76,1 % latencia USB p95, −100 % drops, −100 % `N/D`, −4,8 % RAM).

## [5.0.1] — 2026-12-07 (Estable, rama `main`)

Promoción estable de NOVA Studio 5.0 autorizada tras confirmación física del usuario sobre la candidata `v5.0.0-rc.5` y validación real completa de los 11 escenarios (`i5-14600K` + `RTX 5070`, `51/51` pruebas MSTest, soak de 60 min + 10 min post-optimización sin fugas).

- **Versión estable `5.0.1`:** eliminados los sufijos `-rc.*` en todos los ensamblados (`AssemblyVersion`/`AssemblyFileVersion = 5.0.1.0`, `AssemblyInformationalVersion = 5.0.1`), `MigrationService` (`schema.json` v3) e `installer/NOVA.Studio.iss`.
- **Optimización de demanda de sensores en simulación (`ADR-013`):** `MainWindow.ConfigureDemand()` mantiene inactivo el sondeo hardware de `LibreHardwareMonitorLib` mientras `Simulation.UseSimulatedSensors == true`, reduciendo la CPU estacionaria en simulación de `0,182 %` a **`0,067 %`** (`−63,2 %`) y la CPU de Modo Gaming bajo carga 3D de `0,346 %` a **`0,209 %`** (`−39,6 %`).
- **Benchmark final real de 11 escenarios (`scripts/run-final-resource-benchmark.ps1`):** arranque en frío/caliente sobre `NOVA.Studio.exe` (`Release x64` `asInvoker`: `562,3 / 469,0 ms` oculto, `565,8 / 531,8 ms` visible), muestreo de CPU máx/p95 y RAM máx en `--profile-probe`, `nvidia-smi` (GPU/VRAM/ΔW ~0 W), carga 3D RTX 5070 (`612,1 vs 614,5 FPS`, `−0,39 %`, `0,0` stutters) y soak post-optimización; suite MSTest **`51/51` aprobadas**.
- **Incluye todas las correcciones críticas de la serie `v5.0.0-rc.1`..`rc.5`:** `P0-01`..`P0-06`, `P0-08` (eliminación estructural de ventana negra al reiniciar Windows) y `P1-01`..`P1-04`.

## [5.0.0-rc.5] — 2026-12-07 (rama `develop`)

### Correcciones críticas (`fix/v5-rc5-critical-bugs` + `fix/v5-rc5-black-window-and-perf`)
- **`P0-08` — Eliminación estructural de la ventana negra al reiniciar Windows (`--startup` oculto):** eliminado el hack `Opacity = 0.0` + `application.Run(window)` en ventana WPF no layered; sustituido por `ShutdownMode.OnExplicitShutdown` + `MainWindow.PrepareHiddenStartup()` (`WindowInteropHelper.EnsureHandle()` y hook `WM_DEVICECHANGE` sin llamar a `Show()`), carga diferida de `HomeView` hasta `RestoreWindow()`, `EventWaitHandleAcl` en `App.CreateOpenSignalEvent`, limpieza de posibles restos `HKCU\...\Run\NOVA Studio` en `installer/NOVA.Studio.iss`, y ampliación de sueño inactivo en `Device.cs` (`3000 ms → 30000 ms` en `Simulation || Suspended`). Verificado `[TEST]` (`AppRuntimeTests`) y `[REAL]` (`--verify-hidden-startup`, `passed: true`, `hiddenWin32IsWindowVisible: false`).
- **`P0-01` — Invalidación selectiva de `Renderer.staticLayers`:** introducida firma por valor `StaticLayerSignature` y `Renderer.InvalidateLayer(id)` para regenerar únicamente la capa estática modificada sin vaciar el resto de la caché; las capas con sensor enlazado se evalúan dinámicamente.
- **`P0-02` — Eliminación del techo artificial de 4 FPS (`250 ms`):** nuevo `FrameScheduler` monotónico sobre `Environment.TickCount64` que separa cadencia de UI, animaciones/suavizado, modo Gaming y límite USB `SendHz` sin incrementar el consumo en reposo.
- **`P0-03` — Actualizador SemVer 2.0:** implementado `SemVersion` en `UpdateService` (precedencia exacta `alpha < beta < rc.2 < rc.10 < estable`, protección contra downgrades, rechazo de tags malformados) y lectura de `AssemblyInformationalVersion` (`5.0.0-rc.5`) en `SettingsView`.
- **`P0-04` — Restauración atómica y recarga en memoria:** `MigrationService.RestoreBackup` pre-valida todos los JSON, crea respaldo automático `pre-restore` y revierte ante fallos; `AppRuntime.ReloadFromDisk()` + `MainWindow.ReloadAfterBackupRestore()` recargan el estado en memoria para que el cierre no sobrescriba los datos restaurados.
- **`P0-05` — Suspensión Windows (`SCREEN_OFF`):** `Device.Loop` envía `Protocol.Command(108)` antes de cerrar el puerto al suspender y limpia `previous`/`backoff` para reanudación íntegra (`[SIM]`, pendiente validación física `HW-05`).
- **`P0-06` — Privilegios mínimos e Inno Setup (parcial, pendiente validación UAC):** `app.manifest` cambiado a `asInvoker`, `--install-config` ejecutado elevado en `installer/NOVA.Studio.iss`, `postinstall` con `runascurrentuser shellexec` y guardia de límites para `--migrate` en `Deployment.Configure`.

### Rendimiento, eficiencia, persistencia y validación real (`perf/v5-rc5-efficiency` + `fix/v5-rc5-black-window-and-perf`)
- **`P1-01` — Biblioteca multimedia y `ThumbnailService`:** caché LRU acotada a `24 MiB` con `SemaphoreSlim(2)`, invalidación por `LastWriteTimeUtc`, `GetProjectThumbnail` escalado y carga asíncrona cancelable en `LibraryView` reutilizando un único `Renderer`.
- **`P1-02` — GIF asíncrono y optimización de `Renderer`:** `failedImages` migrado a `ConcurrentDictionary`, cachés estáticas protegidas con `lock`, `AsyncGifLoading = true` conectado a `ImageReady`, bucles indexados sin LINQ en `Animated`/`AnimationStamp`/`VisualInterval`, omisión de `TranslateTransform(0,0)` y `Sensors.CopyTrail` reutilizando `chartScratch`.
- **`P1-03` — Autoguardado y `Dirty`:** separación de `Dirty` vs `RecoveryDirty` en `AppRuntime` con deduplicación de escritura en `SaveRecovery()` y protección `saveGate`.
- **`P1-04` — Migraciones v3 y límites unificados:** `MigrationService` actualizado a `schema.json` v3 canónico (`Ultraeficiente`/`Rendimiento visual`) y constantes de límites compartidas entre `Configuration.Normalize` y `SettingsView`.
- **Pruebas, benchmarks y soak real de 60 minutos:** suite MSTest ampliada a **`50/50` aprobadas** (`Release x64` y `Debug x64` con `0 errores, 0 advertencias`); validación real en equipo `i5-14600K + RTX 5070` (`scripts/run-real-perf-suite.ps1`, `scripts/run-gpu-gaming-ab.ps1` con `0,0` microstutters e impacto `< 1 %` FPS en carga 3D OpenGL, y `scripts/run-endurance.ps1 -Minutes 60` con `120` muestras, `0 B` disco, `GDI=72` constante y sin fugas; detalle en `BENCHMARKS.md`).

### Recuperación del repositorio, auditoría de código, documentación persistente e infraestructura (2026-12-06)
- **Auditoría de código real (`v5.0.0-rc.4` / `1a41690`):** contrastada toda la documentación frente a la implementación real, identificando y priorizando defectos reales en `KNOWN_ISSUES.md` y `ROADMAP.md` (`P0-01`..`P0-06` y `P1-01`..`P1-05`).
- **Sistema de memoria persistente multi-agente (Antigravity + OpenAI Codex):**
  - Creado `DECISIONS.md` (`ADR-001`..`ADR-008`).
  - Reestructurado `PROJECT_SPEC.md` en 12 secciones numeradas (`§1`–`§12`) para lectura selectiva.
  - Ampliado `AGENTS.md` con orden de lectura, protocolos de inicio/cierre, comandos verificados de compilación/pruebas y política estricta de veracidad.
  - Actualizados `ROADMAP.md` (backlog priorizado `P0`–`P4` con IDs, dependencias, archivos y criterios de aceptación), `HANDOFF.md`, `README.md`, `KNOWN_ISSUES.md` y `ARCHITECTURE.md` (corrección de descripción de `Protocol.EncodeRgb565`).
- **Infraestructura y CI/CD:**
  - Corregida configuración duplicada `Debug|x64.ActiveCfg` → `Debug|x64.Build.0` para `NOVA.Studio` en `NOVA.Studio.sln`.
  - Parametrizado `MyAppVersion` en `installer/NOVA.Studio.iss` (`#ifndef MyAppVersion`) e inyección automática `/DMyAppVersion=<tag>` en `.github/workflows/release.yml`.
  - Añadido disparador manual `workflow_dispatch` en `.github/workflows/ci.yml`.

## [5.0.0-rc.4] — 2026-12-05 (rama `develop`)

### Corrección crítica de recursos de tema en GitHub Actions (`Themes/TokensDark.xaml` y `TokensLight.xaml`)
- Corregida regla `.gitignore` (`*token*`) que excluía silenciosamente `src/NOVA.Studio/Themes/TokensDark.xaml` y `src/NOVA.Studio/Themes/TokensLight.xaml` del repositorio, provocando `System.IO.IOException: No se encuentra el recurso 'themes/tokensdark.xaml'` al ejecutar el instalador compilado en GitHub Actions.
- Añadida prueba de regresión `EmbeddedWpfThemeAndViewResourcesExist` en `AppRuntimeTests` (`38/38` pruebas MSTest aprobadas) que verifica en CI que los 12 recursos BAML de temas y vistas están incrustados en `NOVA.Studio.g.resources`.

## [5.0.0-rc.3] — 2026-12-05 (rama `develop`)

### Corrección del instalador Inno Setup (`Error 740`)
- Añadido flag `runascurrentuser` en la sección `[Run]` de `installer/NOVA.Studio.iss` para que al marcar «Ejecutar NOVA Studio» al finalizar el asistente no falle con `CreateProcess falló; código 740 (La operación solicitada requiere elevación)` frente al manifiesto `requireAdministrator` de `NOVA.Studio.exe`.

## [5.0.0-rc.2] — 2026-12-05 (rama `develop`)

### Optimización extrema, pruebas de estrés/fugas e instalador automatizado (`perf/v5-extreme-optimization`)
- **Arranque y RAM (`MainWindow`):** carga diferida (lazy) de las 7 vistas, temporizador adaptativo (`2.000 ms` oculta en reposo / `1.000 ms` segundo plano / `250–500 ms` visible / dinámico en animación), `ConfigureDemand` sin asignaciones, liberación de contadores de diagnóstico al ocultar la ventana y aplicación real de transiciones de Modo Gaming (`EnvironmentPolicy.Priority`, `RefreshIntervals`) y `LockAction`/`IdleAction`.
- **Motor de renderizado (`Renderer.cs`):** geometrías de recorte `RectangleGeometry` congeladas y cacheadas, caché estática de `Typeface`, clave de texto por valor (`TextCacheKey`), bucle indexado sin LINQ sobre capas y reglas, omisión de `PushOpacity`/`RotateTransform` identidad, `StreamGeometry` congelado y lápices cacheados en `Gauge`/`Chart`/`Analog`, y reutilización de `DrawingVisual`.
- **Sensores (`Sensors.cs`):** método unificado `GetWithVisual`, colecciones scratch reutilizables sin asignaciones por ciclo en `Poll()`/`Expire()`, lectura única de `PresentCapture.Read()` por ciclo, fast-path sin bloqueo en `Expire()` y actualización de `SystemRead()` solo ante cambios reales.
- **4 perfiles oficiales:** `Ultraeficiente`, `Equilibrado` (predeterminado), `Rendimiento visual` y `Personalizado` con aplicación de presets (`ApplyPreset`) y compatibilidad retroactiva completa con `Eficiencia`, `Fluidez`, `Ahorro de recursos` y `Máxima fluidez`.
- **Vistas UI:** reutilización de `WriteableBitmap` en `DeviceView` y cancelación de miniaturas en `LibraryView.Unloaded`.
- **Mediciones reales Antes → Después (`--profile-probe` + `NOVA.Studio.Benchmarks`, [BENCHMARKS.md](BENCHMARKS.md)):**
  - Arranque: `820,1 ms → 624,1 ms` (**−23,9 %**).
  - CPU oculta en reposo: `0,156 % → 0,000 %` (**−100 %**, `0 B` escrituras disco, `0,00 KiB/s` alloc).
  - CPU en segundo plano con sensores (`[SIM]`): `0,260 % → 0,104 %` (**−60,0 %**).
  - CPU diseño complejo visible (*Shinobi*): `5,297 % → 1,558 %` (**−70,6 %**, alloc `−62,9 %`, `0 GC`).
  - RAM privada en reposo / inicio: `77,15 → 60,48 MiB` (**−21,6 %**) / `80,49 → 64,41 MiB` (**−20,0 %**).
- **Batería de estrés, fugas y recuperación (`StressAndEnduranceTests` + `scripts/run-endurance.ps1`):** `37/37` pruebas MSTest aprobadas (`0 errores, 0 advertencias`), cubriendo 50× ciclos `.nova`, 40× refresco/cancelación de miniaturas, cambio continuo de 4 perfiles+Gaming, 150 capas complejas, GIF prolongado bajo presupuesto LRU 48 MiB, estrés USB desconexión/fallo/suspensión con `0 px` diff y recuperación ante JSON corrupto.
- **Empaquetado y CI/CD:** corregido `.github/workflows/release.yml` (error de expresión `secrets.*` en `if:`), añadida `concurrency` en `ci.yml`, compilado localmente `NOVA-Studio-Setup.exe` (`54,74 MiB`, sin firma digital) + portable ZIP (`67,10 MiB`) + `SHA256SUMS.txt` y publicado en `fabi799/NOVA-Studio-Releases`.

## [5.0.0-rc.1] — 2026-12-05 (rama `develop`)

### Actualizaciones públicas (Opción 2) y controles completos de privilegios (`feature/public-releases-updater`)
- Creado repositorio público solo de binarios `fabi799/NOVA-Studio-Releases` manteniendo el código fuente privado en `fabi799/NOVA-Studio`.
- Apuntado `UpdateService.DefaultReleasesApiUrl` a `NOVA-Studio-Releases` y añadido flujo completo `PrepareAndDownloadUpdateAsync` (respaldo previo + descarga de `SHA256SUMS.txt` + verificación en tiempo constante + lanzamiento seguro del instalador).
- Expuestos en `SettingsView` los controles de canal (`Estable`/`Experimental`), botón de descarga verificada por SHA-256, `Startup.RegisterElevated`, botón **Reiniciar con privilegios de administrador**, botón **Instalar controlador CPU (PawnIO verificado SHA-256)**, `StartupDelay`, `BandDiff` y **Restaurar último respaldo**.
- Actualizado `.github/workflows/release.yml` para replicar los binarios verificados (`Setup.exe`, portable `.zip`, `SHA256SUMS.txt`) a `fabi799/NOVA-Studio-Releases` mediante `secrets.RELEASES_REPO_TOKEN`.
- Verificado con `0 errores, 0 advertencias` y `30/30` pruebas MSTest aprobadas.

### Fases 9 y 10 — Auditoría visual, pulido y Candidata a Lanzamiento (`feature/visual-qa-rc`)
- Añadido modo `--audit-screenshots <dir>` que ejecuta la ventana WPF real en modo simulación, recorre las 7 vistas a `1280×760` (portátil), `1600×960` (escritorio) y tema claro, y guarda capturas PNG reales.
- Inspeccionadas visualmente las 10 capturas y corregidos 4 defectos reales de contraste/presentación:
  - Plantilla completa oscura/clara para `NovaComboBox` y `ComboBoxItem` (eliminando fondo blanco Aero en tema oscuro).
  - Estilo oscuro/claro para `DataGridColumnHeader` (`NovaDataGridHeader`) en `SensorsView`.
  - Alineación derecha de botones `Abrir` en `HomeView.RecentList`.
  - Generación asíncrona de miniaturas reales para proyectos y plantillas en `LibraryView`.
- Re-verificadas las capturas corregidas, compilación completa de los 5 proyectos (`0 errores, 0 advertencias`) y `29/29` pruebas MSTest aprobadas.
- Etiquetada versión candidata `v5.0.0-rc.1` en `develop` a la espera de validación física con la minipantalla USB en el PC de sobremesa ([HARDWARE_VALIDATION.md](HARDWARE_VALIDATION.md)).

### Fase 8 — CI/CD, Instalador portable, Reducción Self-Contained y Actualizaciones (`feature/ci-installer-updates`)
- Implementado `UpdateService` para GitHub Releases con separación de canales (`Stable` vs `Experimental`), verificación SHA-256 en tiempo constante (`SHA256SUMS.txt`), descarga atómica `.tmp` con respaldo y **cero tokens embebidos**.
- Configurado `<SatelliteResourceLanguages>es</SatelliteResourceLanguages>` y recorte seguro post-publicación: despliegue self-contained reducido de `510 archivos / 190,00 MiB` (v4.0.0) a **`285 archivos / 161,14 MiB`** (**−28,86 MiB**, **−44,1 % archivos**).
- Creado script portable `installer/NOVA.Studio.iss` sin rutas personales codificadas (cierra el último bug pendiente de v4.0.0).
- Configurados flujos GitHub Actions `.github/workflows/ci.yml` (build, tests, portable ZIP e instalador Inno Setup) y `.github/workflows/release.yml` (releases con `SHA256SUMS.txt`).
- Verificado con `0 errores, 0 advertencias` y `29/29` pruebas MSTest aprobadas.

### Fase 7 — Migraciones versionadas, compatibilidad y auditoría de seguridad (`feature/migrations-security`)
- Implementado `MigrationService` (`schema.json` v1 → v2) con copia de seguridad real previa en `backups/`, migración sin pérdidas de perfiles v4 (`Ahorro de recursos` → `Eficiencia`, `Máxima fluidez` → `Fluidez`) y restauración segura (`RestoreBackup`).
- Ampliada `Configuration.Normalize` para aceptar perfiles v5 (`Eficiencia`/`Fluidez`) junto con nombres v4 heredados.
- Añadida batería `MigrationAndSecurityTests` verificando: migración+rollback, paquete `.nova` anonimizado de 31 capas, bloqueo Zip Slip, integridad SHA-256 real de `PawnIO_setup.exe` frente a `verification.json` y prueba local de solo lectura sobre el perfil real sin alterar archivos originales (`27/27` pruebas MSTest aprobadas).

### Fase 6 — Optimización extrema de rendimiento (`feature/performance-optimizations`)
- Reescrito `GifFrames.Decode` con `Bitmap.LockBits` → `BitmapSource.Create` reutilizando una única superficie `Format32bppPArgb` (decodificación 50 frames `320×480` medida: `191,85 ms → 77,79 ms`, **2,47× más rápido**).
- Implementada caché LRU O(1) `ImageLruCache` con límite real de `48 MiB` y telemetría de hits/misses en `Renderer` (reducción de asignaciones `-49 %` y GC Gen2 `33 → 15` en el test de 12 imágenes) + carga asíncrona opcional de GIFs.
- Añadido `ThumbnailService` con `DecodePixelWidth = 120` y caché por fecha de modificación.
- Reemplazada `Queue<double>` + `Last()` O(N) en `PresentCapture` por búfer circular fijo O(1) sin asignaciones (`SwapChainRingBuffer`).
- Implementada codificación rápida `unsafe` `Protocol.EncodeRgb565` (`0,257 ms → 0,127 ms`, **2,02×**) y envío diferencial USB adaptativo por bandas horizontales (`PerformanceOptions.BandDiff`) que reduce el tráfico en doble zona *Shinobi* de `229.606 B → 56.012 B` (**−75,6 %**), verificado con `0 px` de discrepancia en `VirtualScreenPort` (`[SIM]`; validación en pantalla física marcada en `HARDWARE_VALIDATION.md`).
- Añadida detección de convergencia `Sensors.HasPendingSmoothing`, caché de listas en `EnvironmentPolicy` (`3,102 ms → 0,002 ms`) y filtro PID precalculado en `ProcessMeter`.
- Verificado con `0 errores, 0 advertencias` y `24/24` pruebas MSTest aprobadas.

### Fase 5 — Editor profesional y las 7 vistas completas (`feature/studio-views-editor`)
- Implementadas las 7 vistas modulares en WPF sobre el sistema de diseño NOVA 5.0:
  - `HomeView`: resumen de dispositivo/servicio, controles rápidos, proyectos recientes, tira discreta de rendimiento y vista previa en vivo.
  - `EditorView`: espacio profesional de 3 paneles redimensionables (`Capas` + `EditorSurface` zoom/rejilla/ajuste/guías/indicador de elementos fuera de lienzo + `Inspector` contextual), barra de herramientas, menú contextual y atajos completos (`Ctrl+Z/Y/C/V/D/G/Shift+G/A`, `Supr`, flechas `1px`/`10px`).
  - `LibraryView`: búsqueda, filtros (`Todos`, `Favoritos`, `Plantillas`, `Recursos`), favoritos persistentes, virtualización, miniaturas asíncronas de recursos, importar/exportar `.nova`, duplicar y eliminar.
  - `SensorsView`: listado virtualizado con búsqueda, filtro por categoría, aviso de privilegios e inserción en 1 clic al diseño activo.
  - `DeviceView`: configuración USB física + consola completa de simulación (pantalla virtual reconstruida desde paquetes USB, escenarios de sensores, desconexión/fallo/suspensión, verificador de paridad RGB565 y log de paquetes).
  - `SettingsView`: perfiles `Eficiencia`/`Equilibrado`/`Fluidez`/`Personalizado`, modo gaming, apariencia, arranque, copias de seguridad y panel de actualizaciones.
  - `DiagnosticsView`: KPIs de CPU/RAM/Render/USB, estado de subsistemas, uptime >24 h y toggle para contadores GPU PDH intensivos.
- Optimizado `History` con deque O(1) (`LinkedList<string>`) y JSON compacto sin indentación.
- Verificado con `0 errores, 0 advertencias` y `20/20` pruebas MSTest aprobadas.

### Fase 4 — Sistema de diseño NOVA 5.0 y Shell modular (`feature/design-system-shell`)
- Creado sistema de diseño reutilizable en WPF XAML (`Themes/TokensDark.xaml`, `TokensLight.xaml`, `Controls.xaml`, `Icons.xaml`, `ThemeManager.cs`) con cambio dinámico Oscuro/Claro sin reconstruir la ventana.
- Creada base MVVM ligera (`ObservableObject`, `RelayCommand`, `NavSection`, `ShellViewModel`).
- Sustituida la `MainWindow.cs` monolítica (2.816 líneas) por `MainWindow.xaml` + code-behind delgado conectado a `AppRuntime`, `SimulationController` y `TrayController`, con barra lateral colapsable de 7 secciones, cabecera contextual y barra de estado con avisos expirables y descartables.
- Verificado con `0 errores, 0 advertencias` y `20/20` pruebas MSTest aprobadas.

### Fase 3 — Motor de simulación y verificación de protocolo (`feature/simulation-engine`)
- Implementado `VirtualScreenPort : IScreenPort` capaz de decodificar comandos reales Turing Smart Screen (`108`, `109`, `110`, `121`, `197`), reconstruir el framebuffer RGB565 completo o diferencial, registrar paquetes USB y simular desconexiones, latencia y errores de escritura.
- Implementado `SimulatedSensorSource` con 4 escenarios reproducibles (`Reposo`, `Gaming`, `Estrés`, `Animación`) integrados en `Sensors.ApplySimulatedReadings`.
- Implementado `SimulationController` utilizando exactamente el mismo motor `Renderer` + `Device` + `Protocol` que el hardware físico, junto con verificador de paridad pixel a pixel (`CompareAgainstRenderedBgra`).
- Añadida batería `SimulationTests` con `20/20` pruebas MSTest aprobadas (`[SIM]` + `[TEST]`).

### Fase 2 — Refactorización modular (`refactor/v5-modular-architecture`)
- Dividida la solución en módulos desacoplados sin dependencias circulares: `src/NOVA.Core` (Modelos, Storage, Protocol, Hardware, System, Templates), `src/NOVA.Rendering` (Renderer, GifFrames, EditorSurface, AlignmentGuides, LayerCommands) y `src/NOVA.Studio` (UI + Runtime).
- Extraídos `AppRuntime` y `TrayController` para desacoplar el ciclo de vida de sensores, dispositivo, renderer y bandeja del sistema respecto a `MainWindow`.
- Añadido soporte transparente para nombres de perfil v5 (`Eficiencia` / `Fluidez`) conservando compatibilidad con v4 (`Ahorro de recursos` / `Máxima fluidez`).
- Verificado con compilación limpia (`0 errores, 0 advertencias`) y `17/17` pruebas MSTest aprobadas.

### Fase 1 — Estabilidad base y separación de pruebas (`fix/v5-baseline-stability`)
- Creado proyecto independiente `tests/NOVA.Studio.Tests` (MSTest sobre Microsoft.Testing.Platform) migrando las comprobaciones de `Checks`, `V2Checks` y `QaChecks`, eliminando código y flags de QA (`--selftest`, `--v2-checks`, `--v3-checks`, `--qa-*`) de `NOVA.Studio`.
- Corregido `Startup.Scheduled(false)` para capturar también `FileNotFoundException` cuando la tarea programada no existe.
- Corregida pérdida permanente de ETW en `PresentCapture.Read()` usando seguimiento incremental (`lastEventsLost`) con reseteo y recuperación automática.
- Corregido orden en `MainWindow.OnClosing` para guardar antes de liberar recursos/eventos del sistema al cancelar el cierre.
- Añadida expiración automática (TTL) y descarte manual en `SafeFiles.Notices`.
- Corregida colisión en `Renderer.DrawText` diferenciando `Icon` vs `Text` en clave de caché.
- Evitada la creación de carpetas `migration-backup-*` vacías en `Deployment.Configure`.
- Eliminada la creación duplicada del `ContextMenuStrip` antes de `ConfigureTray()`.
- Corregido formato de `uptime` >24 h en `UpdateDiagnostics`.
- Bloqueados nombres reservados de dispositivos Windows (`CON`, `PRN`, `AUX`, `NUL`, `COM1`–`9`, `LPT1`–`9`) en `Store.Resolve`.
- Verificado con `16/16` pruebas MSTest aprobadas.

### Fase 0 — Recuperación de base, repositorio y línea base
- Reconstruido el proyecto compilable `NOVA.Studio` (`net10.0-windows7.0`, `x64`) desde `NOVA.Studio.dll` v4.0.0 sin modificaciones funcionales y etiquetado como `v4.0.0-baseline` en `main` (`b6b25c8`).
- Endurecido `.gitignore` para excluir binarios personales, carpetas `data/`, perfiles `.nova`, credenciales y artefactos temporales.
- Añadida batería inicial `benchmarks/NOVA.Studio.Benchmarks` y ejecutada la línea base real v4.0.0 en [BENCHMARKS.md](BENCHMARKS.md).
- Configurado repositorio privado de GitHub `NOVA-Studio` con ramas `main` y `develop`.
- Creada la documentación viva inicial del proyecto (12 documentos).

## [4.0.0] — Línea base (`v4.0.0-baseline`)
- Versión original compilada con soporte de diseño por capas, sensores `LibreHardwareMonitorLib`, captura ETW, protocolo serie USB Turing Smart Screen `320×480`/`480×320`, modos de rendimiento y empaquetado Inno Setup.
