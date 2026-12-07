# DECISIONS.md — Registro histórico de decisiones técnicas (ADR)

Este documento registra las decisiones arquitectónicas y técnicas relevantes de NOVA Studio para evitar debates repetidos entre sesiones, equipos y agentes de IA.

---

## ADR-001 — Mantener .NET 10 + WPF (`x64`) frente a frameworks web o WinUI 3

- **Fecha:** 2026-12-05
- **Problema:** Al planificar NOVA Studio 5.0 sobre la base v4.0.0 (`321 KiB` de código propio), era necesario decidir si migrar la UI a Electron, WebView2, Blazor Hybrid o WinUI 3, o conservar WPF sobre .NET 10.
- **Alternativas consideradas:**
  1. Electron / WebView2 / Blazor Hybrid (UI HTML/CSS).
  2. WinUI 3 (Windows App SDK).
  3. Conservar `.NET 10 + WPF` (`net10.0-windows7.0`, `x64`) refactorizando la UI a un sistema de diseño XAML modular.
- **Decisión adoptada:** Conservar `.NET 10 + WPF` (`x64`).
- **Justificación:** Evita subprocesos Chromium adicionales (`~150–300 MiB` de RAM extra) y puentes IPC para renderizar a `30 FPS`; permite reutilizar exactamente el mismo motor WPF (`Renderer`) en vista previa, editor, simulación y hardware real; mantiene integración directa con `LibreHardwareMonitorLib`, `TraceEvent`, `System.IO.Ports` y `System.Management`.
- **Consecuencias y limitaciones:** Aplicación exclusiva de Windows 10/11 `x64`; requiere disciplina en XAML/tokens y congelación (`Freeze()`) de recursos WPF para mantener baja huella de RAM/GC.

---

## ADR-002 — Separación modular en 5 proyectos y extracción de pruebas del binario de producción

- **Fecha:** 2026-12-05
- **Problema:** En v4.0.0 la aplicación acoplaba ~2.800–3.500 líneas en `MainWindow.cs` e incluía código y flags de QA (`Checks`, `V2Checks`, `QaChecks`) dentro del ejecutable de producción `NOVA.Studio.dll`.
- **Alternativas consideradas:**
  1. Mantener un único proyecto refactorizando internamente por carpetas.
  2. Dividir la solución en capas con fronteras de compilación estrictas.
- **Decisión adoptada:** Dividir `NOVA.Studio.sln` en `NOVA.Core`, `NOVA.Rendering`, `NOVA.Studio`, `NOVA.Studio.Tests` y `NOVA.Studio.Benchmarks`, extrayendo `AppRuntime`, `TrayController` y `ShellViewModel`.
- **Justificación:** Impide dependencias circulares, reduce el binario distribuido, permite probar `Core` y `Rendering` de forma aislada y facilita la colaboración entre múltiples agentes IA con contexto acotado.
- **Consecuencias y limitaciones:** Requiere mantener `InternalsVisibleTo` y compilar la solución completa (`NOVA.Studio.sln`) al validar cambios transversales.

---

## ADR-003 — Canal unificado de hardware real y simulación mediante `IScreenPort`

- **Fecha:** 2026-12-05
- **Problema:** Gran parte del desarrollo se realiza en equipos sin la minipantalla USB física (`VID_1A86&PID_5722`) conectada, lo que generaba riesgo de divergencia entre la vista previa y el protocolo real.
- **Alternativas consideradas:**
  1. Simular únicamente la vista previa WPF sin pasar por `Device`/`Protocol`.
  2. Abstraer el puerto serie (`IScreenPort`) e implementar un decodificador virtual del protocolo real (`VirtualScreenPort`).
- **Decisión adoptada:** Implementar `VirtualScreenPort : IScreenPort`, `SimulatedSensorSource` y `SimulationController` reutilizando el mismo pipeline `Renderer -> Device -> Protocol`.
- **Justificación:** Permite verificar pixel a pixel (`CompareAgainstRenderedBgra`) la reconstrucción RGB565, el envío diferencial `BandDiff`, desconexiones, errores de escritura y suspensión sin hardware físico.
- **Consecuencias y limitaciones:** No sustituye la validación eléctrica, de firmware CH340/Turing ni de latencia USB real, que sigue siendo obligatoria en [HARDWARE_VALIDATION.md](HARDWARE_VALIDATION.md).

---

## ADR-004 — Envío diferencial USB adaptativo por bandas horizontales (`BandDiff`)

- **Fecha:** 2026-12-05
- **Problema:** En diseños con cambios simultáneos en zonas superior e inferior (p. ej. perfil *Shinobi*), un único rectángulo delimitador enviaba ~229 KB (74,7 % de la pantalla) por fotograma.
- **Alternativas consideradas:**
  1. Mantener rectángulo único delimitador.
  2. Enviar siempre múltiples regiones fijas.
  3. Agrupar cambios en bandas horizontales de `16 px`, fusionar bandas rentables y elegir dinámicamente entre multibanda o rectángulo único según menor tráfico en bytes.
- **Decisión adoptada:** Algoritmo adaptativo `Device.ComputeDirtyRegions` con opción configurable `PerformanceOptions.BandDiff` (activo por defecto, desactivable como fallback).
- **Justificación:** Reduce el tráfico USB medido en simulación de `229.606 B` a `56.012 B` (−75,6 %) en escenarios de doble zona manteniendo `0 px` de discrepancia en `VirtualScreenPort`.
- **Consecuencias y limitaciones:** Pendiente de verificar en firmware físico Turing Smart Screen que múltiples comandos `197` consecutivos no provocan parpadeo ni desgarro (`HW-03`); en caso contrario existe fallback directo (`BandDiff = false`).

---

## ADR-005 — Separación entre repositorio de código privado y repositorio público de binarios

- **Fecha:** 2026-12-05
- **Problema:** El código fuente de NOVA Studio es privado (`fabi799/NOVA-Studio`), pero los usuarios necesitan descargas directas y actualizaciones automáticas sin incrustar tokens ni secretos en la aplicación.
- **Alternativas consideradas:**
  1. Hacer público el repositorio de código fuente.
  2. Incrustar un token de solo lectura en el binario (inseguro, descartado).
  3. Crear un repositorio público exclusivo de binarios (`fabi799/NOVA-Studio-Releases`) alimentado desde GitHub Actions.
- **Decisión adoptada:** Repositorio espejo público `fabi799/NOVA-Studio-Releases` con artefactos `NOVA-Studio-Setup.exe`, ZIP portable y `SHA256SUMS.txt` replicados vía `secrets.RELEASES_REPO_TOKEN` en `release.yml`.
- **Justificación:** Mantiene el código privado, elimina cualquier secreto en el cliente y permite validación criptográfica SHA-256 en tiempo constante en `UpdateService`.
- **Consecuencias y limitaciones:** Requiere mantener vigente el secreto `RELEASES_REPO_TOKEN` en GitHub Actions; las releases deben incluir siempre `SHA256SUMS.txt` para no ser rechazadas por `UpdateService`.

---

## ADR-006 — Instalador autónomo self-contained `win-x64` con Inno Setup 6 y recorte seguro

- **Fecha:** 2026-12-05
- **Problema:** El usuario final no debe instalar manualmente el runtime de .NET 10 ni dependencias externas, pero el despliegue self-contained de v4.0.0 ocupaba `190,00 MiB` (`510` archivos).
- **Alternativas consideradas:**
  1. Despliegue framework-dependent (requiere instalar .NET Desktop Runtime manualmente).
  2. `PublishTrimmed=true` agresivo (alto riesgo de romper reflexión WPF y `LibreHardwareMonitorLib`).
  3. Self-contained `win-x64` con `<SatelliteResourceLanguages>es</SatelliteResourceLanguages>`, limpieza post-publicación de binarios de depuración/volcado y empaquetado Inno Setup 6 (`lzma2/max`).
- **Decisión adoptada:** Self-contained `win-x64` con recorte seguro + `installer/NOVA.Studio.iss` portable (reduciendo a `285` archivos / `161,16 MiB` descomprimidos y `~54,74 MiB` en `Setup.exe`).
- **Justificación:** Conserva autonomía total sin riesgo de fallos de reflexión en tiempo de ejecución y mantiene compatibilidad de actualización conservando `%LocalAppData%\NOVA Studio`.
- **Consecuencias y limitaciones:** El instalador carece aún de firma digital comercial (avisos SmartScreen); requiere validar flags `[Run]` frente al manifiesto `requireAdministrator` (`P0-06`).

---

## ADR-007 — Conservar librerías de telemetría consolidadas y manifiesto `requireAdministrator`

- **Fecha:** 2026-12-05
- **Problema:** La lectura de temperatura/potencia de CPU (vía PawnIO/MSR) y la captura ETW de presentaciones DXGI/D3D9 requieren privilegios elevados en Windows.
- **Alternativas consideradas:**
  1. Ejecutar sin elevación (pierde `cpu.temp`, `cpu.power` y ETW en la mayoría de sistemas).
  2. Servicio Windows separado + IPC (complejidad alta y superficie adicional).
  3. Conservar `LibreHardwareMonitorLib 0.9.6`, `TraceEvent 4.0.2`, `System.IO.Ports 10.0.3`, `System.Management 10.0.2` y manifiesto `requireAdministrator`, complementado con tarea programada elevada sin UAC al inicio de Windows y `PawnIO_setup.exe` verificado por SHA-256.
- **Decisión adoptada:** Opción 3.
- **Justificación:** Máxima fiabilidad de sensores y FPS con mínima complejidad operativa y bajo consumo en memoria.
- **Consecuencias y limitaciones:** El lanzamiento manual pide UAC; las pruebas automatizadas y utilidades CLI deben invocarse mediante `dotnet <dll>` en entornos sin elevación.

---

## ADR-008 — Sistema de memoria persistente multi-agente (Antigravity + OpenAI Codex)

- **Fecha:** 2026-12-06
- **Problema:** El proyecto continúa desarrollándose desde múltiples ordenadores y con distintos agentes IA (Antigravity y OpenAI Codex), necesitando continuidad exacta sin consumir exceso de contexto ni repetir auditorías completas.
- **Alternativas consideradas:**
  1. Mantener documentación dispersa sin orden de lectura ni secciones numeradas.
  2. Consolidar un conjunto persistente en raíz (`AGENTS.md`, `PROJECT_SPEC.md` numerado `§1`–`§12`, `HANDOFF.md`, `ROADMAP.md` `P0`–`P4`, `DECISIONS.md`, `CHANGELOG.md`, `README.md`) con referencias cruzadas a docs auxiliares.
- **Decisión adoptada:** Opción 2, con protocolo obligatorio de inicio/cierre y etiquetado estricto `[TEST]` / `[SIM]` / `[HW PENDIENTE]`.
- **Justificación:** Reduce el consumo de tokens mediante lectura selectiva por sección `§`, convierte GitHub en la única fuente de verdad y garantiza trazabilidad real entre código, pruebas y documentación.
- **Consecuencias y limitaciones:** Exige disciplina de actualización documental en cada commit relevante.

---

## ADR-009 — Principio de privilegios mínimos (`asInvoker`) con elevación bajo demanda

- **Fecha:** 2026-12-07
- **Problema:** `src/NOVA.Studio/app.manifest` exigía `requireAdministrator`, obligando a elevar toda la aplicación WPF incluso para editar diseños o usar simulación, provocando `CreateProcess error 740` al lanzar desde Inno Setup (`runascurrentuser`) y dejando inutilizables los controles `BtnElevate` y `ElevationBanner` ya implementados.
- **Alternativas consideradas:**
  1. Mantener `requireAdministrator` en el manifiesto y usar siempre UAC al abrir.
  2. Cambiar el manifiesto a `asInvoker`, ejecutar `--install-config` elevado dentro del instalador y usar `runascurrentuser shellexec` en el lanzamiento `postinstall`, manteniendo elevación bajo demanda (`BtnElevate`, `Startup.RegisterElevated`, `Startup.InstallCpu`) y tarea programada elevada opcional.
- **Decisión adoptada:** Opción 2 (`asInvoker` + elevación bajo demanda).
- **Justificación:** Aplica el principio de privilegios mínimos, elimina prompts UAC innecesarios en edición/simulación y alinea el instalador con el manifiesto real del binario.
- **Consecuencias y limitaciones:** Al iniciar manualmente sin elevación, sensores CPU MSR/PawnIO y ETW pueden requerir pulsar «Reiniciar con privilegios de administrador» o usar la tarea de inicio automático elevada. Pendiente de validación UAC real en instalación física (`P0-06`, `HW-06`, `HW-08`).

---

## ADR-010 — Invalidación selectiva de `staticLayers` por firma de valor y `FrameScheduler` monotónico

- **Fecha:** 2026-12-07
- **Problema:** `Renderer.staticLayers` nunca se invalidaba al editar capas estáticas con `reuse: true`, mientras `MainWindow.OnTick` usaba `DateTime.UtcNow` (no monotónico) y limitaba `minFrameMs` a `250 ms` (4 FPS) por `Preferences.FrameMs`.
- **Alternativas consideradas:**
  1. Vaciar todo `staticLayers` en cada `ForceRenderNow()` (destruye el rendimiento de caché en ediciones frecuentes).
  2. Guardar una firma por valor `StaticLayerSignature` junto a cada `DrawingGroup` congelado y extraer la cadencia a `FrameScheduler` puro sobre `Environment.TickCount64`.
- **Decisión adoptada:** Opción 2.
- **Justificación:** Regenera únicamente la capa estática modificada (0 asignaciones en aciertos de caché), elimina el riesgo de olvidar invalidaciones manuales y permite probar unitariamente las frecuencias por perfil/gaming/USB sin depender del reloj del sistema.
- **Consecuencias y limitaciones:** Las capas con `Sensor` enlazado (reglas condicionales) se excluyen de `staticLayers` para evaluarse dinámicamente en cada cambio de sensor.

---

## ADR-011 — Esquema `schema.json` v3, límites unificados y separación `Dirty` / `RecoveryDirty`

- **Fecha:** 2026-12-07
- **Problema:** El autoguardado a `autosave.json` borraba `Runtime.Dirty`, ocultando al usuario que su archivo de proyecto seguía sin guardar; `MigrationService` v2 mapeaba perfiles a `Eficiencia`/`Fluidez` en lugar de los nombres canónicos `Ultraeficiente`/`Rendimiento visual`; y `SettingsView` tenía rangos distintos a `Configuration.Normalize`.
- **Alternativas consideradas:**
  1. Mantener una única bandera `Dirty` y nombres heredados en `MigrationService`.
  2. Separar `Dirty` (archivo de proyecto) de `RecoveryDirty` (con deduplicación de escritura en `SaveRecovery`), subir `MigrationService` a `schema.json` v3 usando `PerformanceOptions.CanonicalProfile` y centralizar constantes de límites en `PerformanceOptions`.
- **Decisión adoptada:** Opción 2.
- **Justificación:** Evita pérdida de cambios o escrituras redundantes en disco, unifica una sola fuente de verdad para rangos de configuración y migra sin pérdidas tanto v4 (v1) como v5.0-rc.1..4 (v2) a v3 con copia de seguridad previa.
- **Consecuencias y limitaciones:** Ninguna limitación relevante; el rollback restaura íntegramente `schema.json` y `performance.json` previos.

---

## ADR-012 — Arranque oculto estructural sin `Show()` ni `Opacity = 0.0` (`P0-08`)

- **Fecha:** 2026-12-07
- **Problema:** Al reiniciar Windows con la tarea programada `\NOVA Studio` (`--startup` + `StartHidden=true` + `SoftwareRender=true`), aparecía una ventana negra opaca `1280×760` que permanecía abierta indefinidamente. La causa raíz era que `App.cs` asignaba `window.Opacity = 0.0` y llamaba a `application.Run(window)` (que ejecuta `window.Show()`) sobre una ventana WPF no layered (`AllowsTransparency="False"`, `RenderMode.SoftwareOnly`) sin el `Hide()` en `Loaded` que tenía v4.0.0.
- **Alternativas consideradas:**
  1. Reintroducir `Hide()` en `Loaded` (sigue creando brevemente una ventana visible/parpadeo negro y depende de `Opacity = 0.0`).
  2. Arrancar con `ShutdownMode.OnExplicitShutdown`, crear solo el HWND Win32 mediante `WindowInteropHelper.EnsureHandle()` y registrar el hook `WM_DEVICECHANGE` (`MainWindow.PrepareHiddenStartup()`), ejecutando `application.Run()` sin llamar a `Show()` ni alterar `Opacity`, y diferir la creación de `HomeView` hasta `RestoreWindow()`.
- **Decisión adoptada:** Opción 2 (`EnsureHandle()` sin `Show()`), complementada con `EventWaitHandleAcl` en `App.CreateOpenSignalEvent` (para señalización entre instancias estándar/elevadas), limpieza de restos `HKCU\...\Run\NOVA Studio` en `installer/NOVA.Studio.iss`, y ampliación del sueño inactivo en `Device.cs` (`3000 ms → 30000 ms` en `Simulation || Suspended`).
- **Justificación:** Elimina de raíz la superficie negra (Win32 `IsWindowVisible == false`, `Opacity == 1.0`, `RuntimeState.Visible == false`), ahorra memoria/CPU al no cargar `HomeView` hasta que el usuario abre la ventana y está verificado mediante prueba unitaria (`AppRuntimeTests`) y comprobación out-of-process (`--verify-hidden-startup`).
- **Consecuencias y limitaciones:** El cierre desde bandeja/ventana cuando se arrancó oculto invoca `Application.Current.Shutdown()` explícitamente. Validado `[TEST]` y `[REAL]` out-of-process; la prueba tras reinicio físico del equipo se verificará al instalar `v5.0.0-rc.5`.

---

## ADR-013 — Desacoplar el sondeo de `LibreHardwareMonitorLib` cuando los sensores simulados están activos

- **Fecha:** 2026-12-07
- **Problema:** Durante el soak real de 60 minutos en modo simulación oculto, `MainWindow.ConfigureDemand()` mantenía todos los sensores del proyecto en `Runtime.Sensors.SetDemand(usedSensors, ...)`, haciendo que `LibreHardwareMonitorLib` siguiera invocando `IHardware.Update()` cada segundo en segundo plano pese a estar activos los sensores simulados (`Simulation.UseSimulatedSensors = true`), generando `~0,182 %` CPU innecesaria y riesgo de sobreescritura de lecturas simuladas.
- **Alternativas consideradas:**
  1. Dejar ambos orígenes activos en paralelo.
  2. Pasar demanda vacía (`Array.Empty<string>()`, `includeAll: false`) a `Runtime.Sensors.SetDemand` mientras `Simulation.UseSimulatedSensors == true`, conservando `SetCharts(chartSensors)` y restaurando automáticamente la demanda real al desactivar la simulación.
- **Decisión adoptada:** Opción 2 (`MainWindow.ConfigureDemand` con guarda `lastDemandSimSensors` + prueba de regresión `SimulatedSensorsKeepHardwareSensorDemandDormant`).
- **Justificación:** Medido en soak real post-optimización (`scripts/run-final-resource-benchmark.ps1`): reduce la CPU en segundo plano con simulación de `0,182 %` a **`0,067 %`** (**−63,2 %**), reduce la CPU de Modo Gaming bajo carga 3D de `0,346 %` a **`0,209 %`** (**−39,6 %**) y elimina la competencia entre hardware real y simulador.
- **Consecuencias y limitaciones:** Ninguna regresión; al desactivar sensores simulados o abrir `SensorsView` en modo real, la demanda hardware se reactiva inmediatamente.

---

## ADR-014 — Hilos dedicados independientes (`NOVA-USB-Device` / `NOVA-Sensors`), anti-starvation y retención temporal de sensores con antigüedad

- **Fecha:** 2026-12-07
- **Problema:** Bajo compilaciones paralelas `.NET` (CPU/RAM/disco saturados a prioridad `Normal`), la pantalla física sufría lag y algunos sensores mostraban `N/D`. Las causas raíz verificadas fueron: (1) `Equilibrado` ejecutaba el proceso entero en `BelowNormal` y `tickTimer` en `DispatcherPriority.Background`, quedando sin CPU frente a `MSBuild`/`csc`; (2) `Device` y `Sensors` corrían en el `ThreadPool` compartido (`Task.Run`) y `DiskRead()` (`DriveInfo.GetDrives()`) bloqueaba el sondeo de CPU/GPU; (3) `Sensors` borraba cualquier lectura a `null` (`"N/D"`) a los 5 s o ante un fallo transitorio único; (4) `MainWindow` seguía renderizando fotogramas descartados (`Dropped`) mientras el envío USB estaba ocupado.
- **Alternativas consideradas:**
  1. Subir la prioridad del proceso a `High` (rechazada: perjudicaría videojuegos y otras apps).
  2. Independizar completamente los hilos de USB y sensores del `ThreadPool`, ajustar prioridades por hilo/perfil, aislar `DiskRead()`, introducir backpressure `HasPendingFrame` y añadir una ventana temporal de retención de último valor válido con antigüedad (`En caché (Xs)`).
- **Decisión adoptada:** Opción 2:
  - `Device` corre en hilo dedicado `NOVA-USB-Device` (`ThreadPriority.AboveNormal`) con `AutoResetEvent`/`ManualResetEventSlim` y expone `HasPendingFrame`.
  - `Sensors` corre en hilo dedicado `NOVA-Sensors` (`ThreadPriority.BelowNormal`), aísla `DiskRead()` en hilo no bloqueante con guarda atómica y aplica obsolescencia en dos niveles: fresco (`<= max(6 s, 3×intervalo)`), retenido en caché con antigüedad (`En caché (Xs)` + sufijo `(Xs)` en capas `Sensor` y opacidad `0,78` en `Bar`/`Gauge`/`Chart` hasta `max(30 s, 10×intervalo)`), y expiración dura a `N/D` (`Obsoleto`) solo tras superar el límite de retención.
  - `PerformanceOptions` usa `Normal` en `Equilibrado` (manteniendo bajada automática a `BelowNormal` en `Modo Gaming` y `Ultraeficiente`), y `MainWindow` usa `DispatcherPriority.Render` + omisión por `HasPendingFrame` en segundo plano USB.
- **Justificación:** En benchmark real bajo 2 compilaciones paralelas `dotnet build --no-incremental`: **+39,6 % FPS USB efectivos**, **−76,1 % latencia USB p95**, **−100 % fotogramas perdidos** (`66 → 0`), **−100 % lecturas `N/D`** (`306,7 → 0`), **−4,8 % RAM privada** y `0` hilos extra.
- **Consecuencias y limitaciones:** Pendiente de validación en pantalla física real (`COM3`) bajo compilación antes de publicar versión estable (`v5.0.2`).
