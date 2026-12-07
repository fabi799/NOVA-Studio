# HARDWARE_VALIDATION.md — Comprobaciones pendientes con hardware físico

El desarrollo principal se realiza en portátil **sin la minipantalla USB Turing Smart Screen (`VID_1A86&PID_5722`) conectada**. Por política estricta, ninguna capacidad física se marca como validada hasta probarla en el PC de sobremesa con la pantalla real.

## Leyenda de verificación

- **[REAL]** Verificado en ejecución real sobre Windows 11 x64 (`i5-14600K` + `RTX 5070`) sin modificar datos del usuario.
- **[TEST]** Verificado mediante pruebas automatizadas en CI/local.
- **[SIM]** Verificado mediante `VirtualScreenPort` y `SimulatedSensorSource` usando el mismo `Renderer` y `Device`.
- **[HW PENDIENTE]** Requiere acceso exclusivo a la pantalla física (`COM3`) o sesión elevada/juego AAA real.

## Validaciones reales ya completadas en el PC de sobremesa (2026-12-07)

| Área | Resultado real | Estado |
| --- | --- | --- |
| Arranque oculto (`P0-08`) | `--verify-hidden-startup`: `passed: true`, `hiddenWin32IsWindowVisible: false`, `hiddenOpacity: 1`, `hiddenStartupMs: 373,7 ms` | `[REAL]` / `[TEST]` |
| Rendimiento comparativo (`v4.0.0` vs `RC5-before` vs `RC5-after`) | `scripts/run-real-perf-suite.ps1` (3 reps × 9 configs): sin regresiones, `RC5-after visible` CPU p95 `0,736 %` (vs `1,022 %` v4), `0 B` disco | `[REAL]` |
| Impacto GPU / Gaming A/B (carga 3D OpenGL en RTX 5070) | `scripts/run-gpu-gaming-ab.ps1` (3 reps × 6 configs, sin VSync): `0,0` microstutters, Modo Gaming `−0,44 %` FPS, Ultraeficiente `0,255 %` CPU NOVA | `[REAL — OpenGL 3D]` |
| Prueba de estabilidad prolongada 60 min | `scripts/run-endurance.ps1 -Minutes 60`: 120 muestras, CPU `0,182 %`, GDI `72–72`, `0 B` disco, sin fugas de RAM/handles/hilos | `[REAL]` |

## Lista de verificación física pendiente (PC de sobremesa)

| ID | Área | Comprobación a realizar con pantalla real | Estado |
| --- | --- | --- | --- |
| HW-01 | Detección USB | Detección automática `AUTO` (`VID_1A86&PID_5722` / CH340) y apertura estable a 115200 bps | `[HW PENDIENTE]` |
| HW-02 | Inicialización y orientación | Encendido (`109`), apagado (`108`), brillo (`110`) 0–100 %, orientación vertical (`320×480`) y horizontal (`480×320`) | `[HW PENDIENTE]` |
| HW-03 | Envío diferencial por bandas | Validar que múltiples comandos `197` consecutivos por frame (`BandDiff=true`) renderizan sin desgarro ni parpadeo en el firmware físico; si el firmware falla con multibanda, validar fallback automático `BandDiff=false` | `[HW PENDIENTE]` |
| HW-04 | Reconexión en caliente | Desenchufar y volver a enchufar el cable USB durante una sesión prolongada | `[HW PENDIENTE]` |
| HW-05 | Suspensión de Windows | Entrar en suspensión S3/Modern Standby y verificar apagado físico limpio (`CMD 108` enviado en `Device.Loop` antes de cerrar puerto `[SIM]`) y reanudación automática (`CMD 109`) | `[HW PENDIENTE]` |
| HW-06 | Privilegios mínimos (`asInvoker`), inicio elevado y PawnIO | Verificar ejecución normal sin UAC forzado (`asInvoker`), elevación bajo demanda (`BtnElevate`), tarea programada elevada registrada por `--install-config`, lectura real de `cpu.temp`/`cpu.power` y presencia de `PawnIO` | `[HW PENDIENTE]` |
| HW-07 | ETW FPS en juego real | Ejecutar un juego DirectX 11/12/Vulkan a pantalla completa y medir consumo de NOVA (`Ultraeficiente` / `Equilibrado`) y estabilidad de `present.fps` | `[HW PENDIENTE]` |
| HW-08 | Instalación limpia y actualización | Probar `NOVA-Studio-Setup.exe` (candidata `v5.0.0-rc.5`) sobre instalación limpia y sobre v4.0.0 verificando ausencia de `Error 740` en `postinstall` (`runascurrentuser shellexec`) y conservación de `%LocalAppData%\NOVA Studio` | `[HW PENDIENTE]` |
