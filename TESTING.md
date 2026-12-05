# TESTING.md — Estrategia y procedimientos de prueba

## 1. Separación producción / pruebas

En NOVA Studio 4.0 las pruebas vivían dentro de `NOVA.Studio.dll` (`Checks.cs`, `V2Checks.cs`, `QaChecks.cs`). A partir de la Fase 1 todas las pruebas automatizadas viven exclusivamente en `tests/NOVA.Studio.Tests` (MSTest) y se ejecutan con:

```powershell
dotnet test NOVA.Studio.sln -c Release
```

## 2. Capas de verificación

1. **Pruebas unitarias (`ProtocolTests`, `StoreTests`, `SecurityTests`, `RegressionTests`):**
   - Codificación RGB565 y cabeceras del protocolo serie.
   - Validación de resoluciones, atomicidad `.tmp`/`.bak`, bloqueo de path traversal, ZIP bombs y nombres reservados de Windows (`CON`, `NUL`, `COM1`, etc.).
   - Regresión de los bugs confirmados de v4.0.0.
2. **Pruebas de renderizado y caché (`RendererTests`, `GifTests`, `LibraryTests`):**
   - Renderizado sin colisiones `Icon`/`Text`, decodificación GIF `LockBits` con límites de presupuesto y evicción LRU de memoria.
3. **Pruebas de simulación (`SimulationTests`):**
   - Pipeline completo `Renderer -> Device -> VirtualScreenPort` reconstruyendo el framebuffer RGB565 y comprobando **0 píxeles discrepantes** en escenarios reposo, caja pequeña, doble zona y pantalla completa.
   - Simulación de desconexiones, fallos de escritura USB, suspensión/reanudación y secuencias de sensores.
4. **Pruebas de compatibilidad y migración (`MigrationTests`, `CompatibilityTests`):**
   - Fixture anonimizado complejo en `tests/NOVA.Studio.Tests/Fixtures/` para ejecución determinista en GitHub Actions.
   - Verificación local de solo lectura cuando el perfil real y backup v4.0.0 están presentes en disco.
5. **Auditoría visual automatizada (`--audit-screenshots <dir>`):**
   - Captura real de las 7 vistas principales en resoluciones portátil (`1280×760`) y escritorio (`1600×960`) para inspección visual crítica.

## 3. Distinción estricta de resultados

Todo informe de pruebas separa explícitamente:
- `[TEST]` Verificado automáticamente en entorno sin hardware físico.
- `[SIM]` Verificado en simulación completa (`VirtualScreenPort` + `SimulatedSensorSource`).
- `[HW PENDIENTE]` Requiere ejecución en el PC de sobremesa con la pantalla física (`HARDWARE_VALIDATION.md`).
