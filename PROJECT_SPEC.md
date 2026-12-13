# PROJECT_SPEC.md — Especificación Maestra de NOVA Studio

> **Uso recomendado para agentes IA:** Este documento está numerado en secciones (`§1`–`§12`) para lectura selectiva. Consulta [ROADMAP.md](ROADMAP.md) y lee únicamente las secciones `§` necesarias para tu tarea actual.

---

## §1. Objetivo y filosofía de NOVA Studio

NOVA Studio es una aplicación de escritorio Windows (`x64`) para diseñar, gestionar, previsualizar y transmitir paneles de monitorización de hardware en tiempo real hacia minipantallas USB (`320×480` vertical / `480×320` horizontal) basadas en el protocolo serie Turing Smart Screen (`VID_1A86&PID_5722`), incorporando un modo de simulación fiel que permite desarrollar y verificar diseños sin pantalla física conectada.

**Principios rectores:**
1. **Estabilidad y seguridad primero:** tolerancia a desconexiones USB, recuperación ETW, escrituras atómicas `.tmp`/`.bak`, validación estricta de paquetes `.nova`/ZIP/GIF y cero credenciales embebidas.
2. **Impacto mínimo en videojuegos y escritorio:** perfiles de rendimiento, Modo Gaming automático, lectura de sensores bajo demanda y omisión de renderizado en reposo.
3. **Compatibilidad retroactiva:** preservación total de proyectos `.nova` y configuraciones JSON de NOVA Studio 4.0 con migraciones versionadas y copias de seguridad.
4. **Calidad visual comercial:** interfaz moderna Dark/Light en WPF adaptable a resoluciones portátiles (`1280×720+`) y escritorio (`1920×1080+`) con soporte DPI `PerMonitorV2`.
5. **Mantenibilidad modular:** separación clara entre `Core`, `Rendering`, `UI/MVVM`, `Tests` y `Benchmarks`.

---

## §2. Funcionalidades actuales (contrastadas con el código real)

Estado auditado directamente sobre el código fuente en `main` / `develop` (`v5.0.2` estable):

### Implementadas y verificadas en código
- **Shell y navegación (7 vistas con carga diferida/lazy):** `Inicio`, `Editor`, `Biblioteca`, `Sensores`, `Dispositivo`, `Configuración`, `Diagnóstico` (`MainWindow.xaml.cs`, `ShellViewModel.cs`).
- **Motor gráfico de 12 tipos de capa:** `Text`, `Sensor`, `Image`, `Rectangle`, `Ellipse`, `Line`, `Icon`, `Clock`, `Analog`, `Bar`, `Gauge`, `Chart` (`Renderer.cs`, `Store.Validate`).
- **Editor visual (`EditorView` + `EditorSurface`):** lienzo con zoom `50 %–300 %`, rejilla y ajuste (`Snap`), guías inteligentes (`AlignmentGuides`), selección múltiple, agrupar/desagrupar, duplicar, copiar/pegar, deshacer/rehacer (hasta 100 estados en `History`), reordenar capas, ocultar/bloquear, aviso de elementos fuera del lienzo, alineación (`Left`/`Center`/`Right`/`Top`/`Middle`/`Bottom`), exportación `.nova` y atajos de teclado (`Ctrl+Z/Y/C/V/D/G/Shift+G/A`, `Supr`, flechas `1 px`/`10 px`).
- **Biblioteca (`LibraryView`):** listado de diseños guardados, plantillas oficiales (`Templates.All()`), recursos gráficos, búsqueda, filtros (`All`, `Favorites`, `Templates`, `Assets`), favoritos persistentes (`favorites.json`), importar/exportar `.nova`, duplicar y eliminar.
- **Sensores (`SensorsView` + `Sensors.cs`):** listado por hardware/categoría, búsqueda en vivo, aviso de elevación e inserción de sensor en 1 clic al diseño activo.
- **Dispositivo y Simulación (`DeviceView` + `SimulationController`):** selector `AUTO`/COM, brillo `0–100 %`, orientación `0°/180°/90°/270°`, reconexión, modo simulación, consola virtual completa (pantalla reconstruida desde paquetes USB, 4 escenarios de sensores, desconexión virtual, inyección de fallo, simulación de suspensión, log de 200 paquetes y verificador de paridad RGB565 pixel a pixel).
- **Configuración (`SettingsView`):** 4 perfiles oficiales (`Ultraeficiente`, `Equilibrado`, `Rendimiento visual`, `Personalizado`), compatibilidad con nombres v4 (`Eficiencia`/`Fluidez`/`Ahorro de recursos`/`Máxima fluidez`), prioridad, `RenderHz`/`SendHz`/`GamingFps`/`SmoothMs`/`StartupDelay`, `AutoGaming`, `CaptureFps`, `BandDiff`, `SoftwareRender`, `Motherboard`, bandeja del sistema, tema Oscuro/Claro, inicio automático elevado, reinicio elevado, instalador PawnIO verificado por SHA-256, copias de seguridad/restauración y actualizador GitHub Releases (`Stable`/`Experimental`).
- **Diagnóstico (`DiagnosticsView`):** KPIs reales de CPU, RAM, GC, renders/s, envíos USB/s, bytes USB, errores, estado de caché LRU, sensores activos, ETW, uptime >24 h y toggle opcional de contadores GPU PDH.
- **Integración Windows:** instancia única (`Mutex` + `EventWaitHandle` + `InstanceSignal`), icono en bandeja (`TrayController`), reacción a `WM_DEVICECHANGE` (msg `537`), bloqueo de sesión (`SessionSwitch`) y suspensión/reanudación (`PowerModeChanged`).

### Brechas restantes (ver [KNOWN_ISSUES.md](KNOWN_ISSUES.md) y [ROADMAP.md](ROADMAP.md))
- **Instalador y privilegios (`P0-06`, parcialmente corregido):** `app.manifest` migrado a `asInvoker` y `[Run]` de `installer/NOVA.Studio.iss` ajustado; pendiente de validación real con UAC (`HW-06`, `HW-08`).
- **Pendientes de UI / políticas (`P1-05`, `P2`):** `LockAction`/`IdleAction` solo implementan `"Apagar"` (no `"Diseño alternativo"`); `EditorView` no tiene UI aún para `layer.Rules`, `layer.Shadow`, distribución ni paneo; `LibraryView` borra sin diálogo de confirmación.

---

## §3. Arquitectura y estructura de directorios

Detalle arquitectónico adicional en [ARCHITECTURE.md](ARCHITECTURE.md) y decisiones en [DECISIONS.md](DECISIONS.md).

```
NOVA.Studio.sln (5 proyectos, plataforma x64, net10.0-windows7.0)
├── src/NOVA.Core/              # Dominio sin UI: Models/, Hardware/, Protocol/, Simulation/, Storage/, System/, Templates/, Updates/
├── src/NOVA.Rendering/         # Motor WPF: Renderer, GifFrames, ImageLruCache, ThumbnailService, EditorSurface, AlignmentGuides, LayerCommands
├── src/NOVA.Studio/            # Aplicación WPF: Nova/App.cs, Runtime/(AppRuntime, TrayController), Themes/, ViewModels/, Views/ (7 vistas)
├── tests/NOVA.Studio.Tests/    # Suite MSTest aislada (10 archivos de prueba, 38 pruebas)
├── benchmarks/NOVA.Studio.Benchmarks/  # Banco de pruebas de rendimiento STA
├── installer/                  # NOVA.Studio.iss, installed.marker, licenses/, prerequisites/ (PawnIO_setup.exe + verification.json)
├── scripts/                    # run-endurance.ps1 (soak test prolongado)
└── .github/workflows/          # ci.yml (dev builds) y release.yml (tags v* + espejo NOVA-Studio-Releases)
```

---

## §4. Comunicación USB, puertos COM y protocolo de pantalla

- **Hardware objetivo:** Turing Smart Screen USB serie (`VID_1A86&PID_5722` / CH340).
- **Detección (`Protocol.Detect`):** consulta el registro `HKLM\SYSTEM\CurrentControlSet\Enum\USB\VID_1A86&PID_5722\*\Device Parameters\PortName` y cruza contra `SerialPort.GetPortNames()`.
- **Parámetros serie (`SerialScreenPort`):** `115200 bps`, `Parity.None`, `8` bits de datos, `StopBits.One`, `DtrEnable = true`, `RtsEnable = true`, `ReadTimeout = 1000 ms`, `WriteTimeout = 1500 ms`.
- **Abstracción:** interfaz `IScreenPort` (`IsOpen`, `Open()`, `Write(byte[], int, int)`, `Dispose()`) compartida entre `SerialScreenPort` (físico) y `VirtualScreenPort` (simulador).
- **Comandos del protocolo (`Protocol.cs`):**
  - Cabecera de **6 bytes** (`x`, `y`, `ex`, `ey` empaquetados en 5 bytes + byte `command`):
    - `108`: `SCREEN_OFF` (apagar pantalla).
    - `109`: `SCREEN_ON` (encender pantalla).
    - `110`: `BRIGHTNESS` (parámetro `x = 255 - clamp(brightness, 0..100) * 2.55`).
    - `197`: `BITMAP_REGION` seguido de `w * h * 2` bytes RGB565 little-endian en bloques de `2.560 B`.
  - Cabecera de **16 bytes**:
    - `121`: `ORIENTATION` (byte 6 = `100 + rotation`, ancho/alto big-endian en bytes 7..10).
- **Codificación y diferencial (`Device.cs` + `Protocol.cs`):**
  - `Protocol.EncodeRgb565`: bucle `unsafe` por punteros `uint*` desenrollado ×4 sin comprobaciones de límites por píxel (BGRA32 → RGB565 little-endian sobre búfer reutilizable `payload[307200]`).
  - `Device.ComputeDirtyRegions`: compara píxeles con máscara RGB565 `0x00F8FCF8u`, agrupa en bandas horizontales de `16 px` (máx. 32 bandas), fusiona bandas adyacentes si reduce bytes y elige automáticamente entre multibanda (`BandDiff = true`) o rectángulo único según menor coste en bytes.
  - Reconexión automática con backoff exponencial (`1 s → 2 s → ... → 60 s`) y reacción inmediata a `WM_DEVICECHANGE` (`537`).

---

## §5. Renderizado, multimedia y cachés

- **Motor (`Renderer.cs`):** compone sobre `DrawingVisual` y rasteriza a `RenderTargetBitmap` (`96 DPI`, `PixelFormats.Pbgra32`), reutilizando `reusable` en producción (`reuse: true`) y rentando píxeles mediante `ArrayPool<byte>.Shared` (`RentPixels`).
- **Cachés internas:**
  - `ImageLruCache<Frames>`: caché O(1) acotada por memoria (`48 MiB`), con métricas de `Hits`, `Misses`, `TotalBytes` y `Count`.
  - `background`: `RenderTargetBitmap` congelado para fondos estáticos (no GIF).
  - `staticLayers`: `Dictionary<string, (StaticLayerSignature, DrawingGroup)>` congelado con invalidación selectiva por firma de valor (excluye capas con sensor/reglas condicionales) y `InvalidateLayer(id)`.
  - `texts` (`TextCacheKey`, límite 600 entradas, diferencia `IsIcon`), `brushCache` (límite 256), `penCache` (límite 512, bloqueado), `typefaceCache` (límite 128, bloqueado), `clipCache` (límite 256, bloqueado), `failedImages` (`ConcurrentDictionary`) — todos con recursos congelados (`Freeze()`).
  - `AsyncGifLoading = true` en `AppRuntime` con evento `ImageReady` suscrito en `MainWindow` para decodificación GIF fuera del hilo UI.
- **Imágenes y GIF (`GifFrames.cs` + `SafeFiles.Image`):**
  - Formatos admitidos: `.png`, `.jpg`, `.jpeg`, `.gif`, `.bmp` (máx. `50 MB`, `8192×8192`, `32 Mpx`).
  - Imágenes estáticas >`960 px` se escalan a `960 px` en el lado mayor.
  - GIF: decodificación directa vía GDI+ `Bitmap.LockBits` → `BitmapSource.Create(Pbgra32)` reutilizando una única superficie `Format32bppPArgb`, escala máx. `640 px` y presupuesto de seguridad máximo `600` fotogramas y `8.000.000` píxeles decodificados.
- **Miniaturas (`ThumbnailService.cs`):** integrado en `AppRuntime.Thumbnails` y `LibraryView`; caché LRU acotada en memoria (`24 MiB`), `DecodePixelWidth = 120`, invalidación por `LastWriteTimeUtc`, concurrencia acotada (`SemaphoreSlim(2)`) y soporte `GetProjectThumbnail` reutilizando un único `Renderer`.

---

## §6. Monitorización de sensores, ETW y políticas de entorno

- **Sensores hardware (`Sensors.cs`):**
  - `LibreHardwareMonitorLib 0.9.6` (`Cpu`, `Gpu`, `Memory`, `Storage`, `Network`; `Motherboard` y `Controller` opcionales según `Preferences.Motherboard`).
  - Alias estables (`cpu.load`, `cpu.temp`, `cpu.power`, `gpu.load`, `gpu.clock`, `gpu.voltage`, `gpu.temp`, `gpu.power`, `gpu.vram`) priorizando GPU Nvidia → AMD → Intel.
  - Métricas Windows nativas: `GlobalMemoryStatusEx` (`system.ram.used`, `system.ram.load`, `system.uptime`) y `DriveInfo` (`disk.*`).
  - **Actualización bajo demanda:** solo consulta el hardware necesario para las capas visibles (o todos los sensores cuando `SensorsView` está visible), con intervalos por categoría y multiplicadores por perfil/Gaming, historial de hasta 120 muestras para gráficas, suavizado exponencial (`SmoothMs`) con detección de convergencia (`HasPendingSmoothing`) y expiración automática de lecturas obsoletas (`IsStale`).
- **Captura de FPS (`PresentCapture.cs`):**
  - Sesión ETW en tiempo real (`TraceEvent 4.0.2`, búfer `4 MB`) filtrada por PID de la ventana en primer plano sobre proveedores `DXGI` (`CA11C036-...`) y `D3D9` (`783ACA0A-...`).
  - Búfer circular fijo `SwapChainRingBuffer` (`Capacity = 4096`, O(1), cero asignaciones por evento) con ventana de `2000 ms` y recuperación incremental ante eventos perdidos (`lastEventsLost`).
- **Políticas de entorno (`EnvironmentPolicy.cs`):**
  - Detecta proceso en primer plano y pantalla completa cada 2 s para activar `RuntimeState.Gaming` respetando `Exclusions` y `GamingApps` (listas cacheadas sin `Split` repetitivo).
  - Gestiona `GetLastInputInfo` (`Idle()`), prioridad del proceso (`LaunchPolicy.ResolvePriority`) y `EcoQoS` (`SetProcessInformation`).
- **Telemetría propia (`ProcessMeter.cs`):** mide CPU, Working Set, Private Bytes, hilos, GC, `GetProcessIoCounters` y contadores GPU PDH bajo demanda (desactivados por defecto y al minimizar/jugar).

---

## §7. Diseño visual, interfaz gráfica y navegación

Ver detalle de tokens, colores y tipografía en [DESIGN_SYSTEM.md](DESIGN_SYSTEM.md).

- **Sistema de diseño:** tokens XAML dinámicos (`Themes/TokensDark.xaml`, `TokensLight.xaml`), iconos vectoriales (`Icons.xaml`), estilos de controles (`Controls.xaml`) y conmutación en caliente sin reconstruir ventana (`ThemeManager`).
- **Shell (`MainWindow.xaml`):** barra lateral colapsable (`196 px` / `56 px`) con las 7 secciones, barra superior contextual (título, indicador de cambios sin guardar, resolución, Pausar, Guardar, Tema) y barra de estado inferior (estado del dispositivo, avisos con TTL descartables, badge `GAMING`, perfil activo).
- **Renderizado WPF:** `SoftwareRender = true` por defecto (`RenderMode.SoftwareOnly`) para reducir huella VRAM/GPU en juegos; modificable en `Configuración` o vía `--default-renderer`.

---

## §8. Configuración, persistencia, migraciones y seguridad

- **Directorio de datos (`Store.Root`):**
  - Instalación formal (`installed.marker` presente junto al `.exe`): `%LocalAppData%\NOVA Studio\data`.
  - Modo portable: `<AppBaseDir>\data`.
- **Archivos persistidos:** `settings.json` (`Preferences`), `performance.json` (`PerformanceOptions`), `autosave.json`, `favorites.json`, `schema.json`, `installed.json`, `projects/*.json`, `assets/*`, `backups/*`, `logs/nova.log` (rotación automática >5 MB y deduplicación de errores 30 s).
- **Escrituras seguras (`SafeFiles.cs`):** escritura atómica a `.tmp` con `Flush(true)` + `File.Replace` con respaldo `.bak` y recuperación automática desde `.bak` con aviso TTL.
- **Migraciones (`MigrationService.cs`):** `schema.json` versión `1/2 → 3` creando respaldo real en `backups/` antes de migrar perfiles a nombres canónicos v5 (`Ultraeficiente`/`Rendimiento visual`), con `ListBackups` y `RestoreBackup` atómico (pre-validación JSON + respaldo `pre-restore` + rollback automático + `AppRuntime.ReloadFromDisk`).
- **Autoguardado (`AppRuntime.cs`):** separa `Dirty` (cambios sin guardar en archivo de proyecto) de `RecoveryDirty` (`autosave.json`) y omite escrituras redundantes en disco cuando el JSON no ha cambiado.
- **Seguridad:**
  - `NativeLoader.Secure()` (`SetDefaultDllDirectories(LOAD_LIBRARY_SEARCH_SYSTEM32)`).
  - `Store.Resolve` bloquea path traversal, rutas relativas y nombres reservados de dispositivos Windows.
  - `Store.Import` bloquea Zip Slip, entradas duplicadas, >500 archivos, >50 MB por archivo y >100 MB totales descomprimidos.
  - `Startup.InstallCpu` verifica SHA-256 exacto de `PawnIO_setup.exe` antes de ejecutarlo.
  - `UpdateService` consulta `https://api.github.com/repos/fabi799/NOVA-Studio-Releases/releases` sin tokens embebidos, compara versiones con SemVer 2.0 (`SemVersion`, protegiendo frente a downgrades y soportando `RC → RC → Estable`), exige `SHA256SUMS.txt`, compara hash en tiempo constante (`CryptographicOperations.FixedTimeEquals`) y crea respaldo `pre-update-*` antes de descargar.

---

## §9. Gestión de memoria, CPU, GPU, hilos y requisitos de rendimiento

- **Modelo de hilos:**
  1. Hilo UI STA (WPF + `DispatcherTimer` adaptativo: `2000 ms` oculto en reposo, `1000 ms` oculto activo, `250–500 ms` visible estático, dinámico en animación).
  2. Hilo background `Sensors` (`Task.Run` con `SemaphoreSlim` despierto solo cuando vence el próximo sensor).
  3. Hilo background `Device` (`Task.Run` con `SemaphoreSlim` y tasa limitada por `SendHz`).
  4. Hilo background `PresentCapture` (solo cuando `CaptureFps` está activo y el diseño demanda sensores `present.*`).
  5. Tareas puntuales en `ThreadPool` (miniaturas, descargas de actualizaciones, carga asíncrona).
- **Cierre limpio (`MainWindow.OnWindowClosing`):** detiene temporizador, guarda estado, desregistra `SystemEvents` y `EventWaitHandle`, libera `Device` y `Sensors` en paralelo (`DisposeAsync`, timeouts 8 s) y elimina `NotifyIcon`.
- **Referencias históricas de rendimiento (NO son mediciones de la versión actual sin re-ejecutar):**
  - Referencia histórica citada por el propietario: ~`66 MB` RAM y ~`0 %` CPU en condiciones de reposo.
  - Medición histórica registrada en [BENCHMARKS.md](BENCHMARKS.md) (`2026-12-05`, portátil de referencia, `v5.0.0-rc.2`, `[TEST]`/`[SIM]`): arranque `624,1 ms`, CPU oculta reposo `0,000 %`, CPU segundo plano con sensores `[SIM]` `0,104 %`, RAM privada reposo `60,48 MiB`, escrituras disco reposo `0 B`.
- **Presupuestos objetivo:** arranque `< 2.000 ms`, CPU reposo oculto `< 0,1 %`, CPU segundo plano `< 0,5 %`, RAM privada en reposo `< 80 MiB` (UI abierta `< 120 MiB`), cero escrituras a disco en reposo, cero fugas sostenidas en sesiones prolongadas.

---

## §10. Validación sin hardware físico y simulación

Ver estrategia completa en [TESTING.md](TESTING.md) y lista física pendiente en [HARDWARE_VALIDATION.md](HARDWARE_VALIDATION.md).

- `VirtualScreenPort` decodifica los bytes reales emitidos por `Device` y reconstruye el framebuffer RGB565 para verificación pixel-exacta (`CompareAgainstRenderedBgra` → `0` píxeles discrepantes).
- `SimulatedSensorSource` genera 4 escenarios deterministas (`Idle`, `Gaming`, `Stress`, `WaveAnimation`).
- La suite `NOVA.Studio.Tests` (`38` pruebas) valida protocolo, simulación, render, caché LRU, GIF, seguridad, migraciones, actualizaciones y estrés sin requerir pantalla USB física.
- Toda validación con la minipantalla real (`HW-01`..`HW-08`) permanece separada y marcada como `[HW PENDIENTE]` hasta probarse físicamente.

---

## §11. Compilación, dependencias, compatibilidad e instalador

- **Requisitos:** Windows 10/11 `x64`, `.NET SDK 10.0+` (`net10.0-windows7.0`); opcionalmente Inno Setup 6 (`ISCC.exe`) para compilar el instalador localmente.
- **Dependencias NuGet de producción (`NOVA.Core`):**
  - `LibreHardwareMonitorLib` `0.9.6`
  - `Microsoft.Diagnostics.Tracing.TraceEvent` `4.0.2`
  - `System.IO.Ports` `10.0.3`
  - `System.Management` `10.0.2`
- **Dependencias de pruebas (`NOVA.Studio.Tests`):** `Microsoft.NET.Test.Sdk` `17.14.1`, `MSTest.TestAdapter` `3.9.3`, `MSTest.TestFramework` `3.9.3`.
- **Empaquetado autónomo:**
  - `dotnet publish src/NOVA.Studio/NOVA.Studio.csproj -c Release -r win-x64 --self-contained true` con `<SatelliteResourceLanguages>es</SatelliteResourceLanguages>` y limpieza post-publicación de binarios de diagnóstico/depuración (`*.pdb`, `createdump.exe`, `mscordaccore*`, `mscordbi.dll`, `libMonoPosixHelper*`).
  - Instalador autónomo Inno Setup 6 (`installer/NOVA.Studio.iss`, compresión `lzma2/max`, incluye runtime .NET 10, `installed.marker`, licencias y `prerequisites/PawnIO_setup.exe`, conservando `%LocalAppData%\NOVA Studio` al actualizar).
- **Automatización GitHub Actions:**
  - `ci.yml`: compila y ejecuta la suite MSTest en push/PR (ignorando cambios solo documentales y sin subir artefactos); mediante `workflow_dispatch` empaqueta opcionalmente ZIP portable e instalador `NOVA-Studio-Setup.exe` como artefactos de desarrollo (retención 3 días).
  - `release.yml`: solo en tags `v*`; compila, prueba, inyecta `/DMyAppVersion=<tag>`, genera `SHA256SUMS.txt`, publica GitHub Release en `NOVA-Studio` y replica binarios a `NOVA-Studio-Releases`.

---

## §12. Criterios de aceptación y limitaciones conocidas

**Criterios de aceptación para versión estable `v5.0.0`:**
1. Compilación `Release x64` y `Debug x64` con `0 errores, 0 advertencias` (`[TEST]`).
2. 100 % de pruebas automatizadas aprobadas incluyendo regresiones de `P0-01`..`P0-06` (`[TEST]` / `[SIM]`).
3. Instalador `NOVA-Studio-Setup.exe` compilado y verificado en instalación limpia y actualización sobre v4.0.0 sin Error 740 (`[HW PENDIENTE]`).
4. Lista completa `HW-01`..`HW-08` aprobada con pantalla física Turing Smart Screen y prueba prolongada sin fugas (`[HW PENDIENTE]`).

**Limitaciones conocidas:**
- El instalador carece de certificado comercial de firma de código (Windows SmartScreen puede mostrar advertencia; verificar siempre `SHA256SUMS.txt`).
- El manifiesto usa `asInvoker` (principio de privilegios mínimos, `ADR-009`): la app se abre como usuario estándar y ofrece elevación bajo demanda (`BtnElevate`, `Startup.RegisterElevated`, `Startup.InstallCpu`) o vía tarea programada elevada para sensores CPU MSR/PawnIO y ETW. Pendiente de validación UAC real en instalación (`P0-06`).
- Lista detallada de bugs activos y resueltos en [KNOWN_ISSUES.md](KNOWN_ISSUES.md).
