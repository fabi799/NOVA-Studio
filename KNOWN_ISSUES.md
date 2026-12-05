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

## Limitaciones ambientales conocidas

- **Ausencia de pantalla física USB en el portátil:** Toda comprobación USB física está pendiente de ejecución en el ordenador de sobremesa ([HARDWARE_VALIDATION.md](HARDWARE_VALIDATION.md)).
- **Inno Setup (`ISCC.exe`) no instalado en el portátil:** La compilación local del `.iss` se verificará en GitHub Actions (`windows-latest`) o tras instalar Inno Setup 6.
- **Ejecución estándar sin elevación en sandbox/pruebas:** El manifiesto `requireAdministrator` del `.exe` impide lanzar el ejecutable directamente sin UAC; los tests y comprobaciones automatizadas cargan los ensamblados vía `dotnet test` / `dotnet ...NOVA.Studio.dll`.
