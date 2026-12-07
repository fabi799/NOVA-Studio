# HARDWARE_VALIDATION.md — Comprobaciones pendientes con hardware físico

El desarrollo principal se realiza en portátil **sin la minipantalla USB Turing Smart Screen (`VID_1A86&PID_5722`) conectada**. Por política estricta, ninguna capacidad física se marca como validada hasta probarla en el PC de sobremesa con la pantalla real.

## Leyenda de verificación

- **[TEST]** Verificado mediante pruebas automatizadas en CI/local.
- **[SIM]** Verificado mediante `VirtualScreenPort` y `SimulatedSensorSource` usando el mismo `Renderer` y `Device`.
- **[HW PENDIENTE]** Requiere conexión física real en el PC de sobremesa.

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
