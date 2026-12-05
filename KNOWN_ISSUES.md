# KNOWN_ISSUES.md — Errores conocidos y limitaciones actuales

## Bugs confirmados en la base v4.0.0 (pendientes de corregir en Fase 1)

1. **`Startup.Scheduled(false)` (`FileNotFoundException`):** Solo captura `COMException (0x80070002)`; cuando la tarea no existe o la API COM lanza `FileNotFoundException`, falla y registra excepción en `nova.log` (confirmado con el log real del usuario de fecha `2026-12-05T18:39:26`).
2. **Bloqueo permanente ETW tras eventos perdidos (`PresentCapture.Read`):** Evalúa `session.EventsLost > 0` (contador acumulado) sin recuperación, invalidando todas las lecturas FPS posteriores de la sesión.
3. **Orden incorrecto en `MainWindow.OnClosing`:** Desregistra señales IPC, eventos del sistema (`SessionSwitch`/`PowerModeChanged`) y dispone `diagnosticMeter` antes de guardar; si el usuario cancela el cierre tras un error de guardado, la aplicación queda parcialmente inoperativa.
4. **Avisos infinitos en barra de estado (`SafeFiles.Notices`):** `OptimizedTick` lee con `TryPeek` sin desencolar ni expirar avisos, dejando visible el primer error para siempre.
5. **Colisión de caché de texto `Icon` vs `Text` (`Renderer.DrawText`):** La clave en `texts` omite `IsIcon`, reutilizando la fuente errónea (`Segoe UI` vs `Segoe Fluent Icons`).
6. **Directorios de respaldo vacíos (`Deployment.Configure`):** Crea `migration-backup-*` vacío al migrar.
7. **Menú de bandeja duplicado (`MainWindow..ctor`):** Crea un `ContextMenuStrip` que es descartado inmediatamente por `InitPerformance() -> ConfigureTray()`.
8. **Desbordamiento visual de uptime >24 h (`UpdateDiagnostics`):** Usa formato `hh\:mm\:ss`, reiniciando horas al pasar de 24 horas.
9. **Nombres reservados Windows no bloqueados (`Store.Resolve`):** Permite rutas como `CON.png` o `NUL`.
10. **Instalador con ruta personal acoplada:** El script interno del `Setup.exe` v4.0.0 apuntaba a una ruta personal del escritorio.

## Limitaciones ambientales conocidas

- **Ausencia de pantalla física USB en el portátil:** Toda comprobación USB física está pendiente de ejecución en el ordenador de sobremesa ([HARDWARE_VALIDATION.md](HARDWARE_VALIDATION.md)).
- **Inno Setup (`ISCC.exe`) no instalado en el portátil:** La compilación local del `.iss` se verificará en GitHub Actions (`windows-latest`) o tras instalar Inno Setup 6.
- **Ejecución estándar sin elevación en sandbox/pruebas:** El manifiesto `requireAdministrator` del `.exe` impide lanzar el ejecutable directamente sin UAC; los tests y comprobaciones automatizadas cargan los ensamblados vía `dotnet test` / `dotnet ...NOVA.Studio.dll`.
