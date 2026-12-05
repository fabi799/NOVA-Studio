# HANDOFF.md — Estado exacto para continuidad entre sesiones

- **Última actualización:** 2026-12-05
- **Equipo actual:** Portátil de desarrollo (Windows NT 10.0.26300.0 x64, .NET 10.0.404, sin pantalla USB física)
- **Repositorio remoto:** `https://github.com/fabi799/NOVA-Studio` (privado)
- **Rama actual:** `develop`
- **Tag base v4.0.0:** `v4.0.0-baseline` en `main` (`b6b25c8`)
- **Estado de fases:**
  - **Fase 0:** Completada (código v4.0.0 reconstruido y verificado con `--selftest`/`--v2-checks`/`--v3-checks` exit `0`, benchmarks iniciales v4.0.0 ejecutados y documentados en `BENCHMARKS.md`, repo privado GitHub creado y sincronizado, 12 documentos base creados).
  - **Siguiente paso inmediato:** Iniciar **Fase 1** (`git checkout -b fix/v5-baseline-stability develop`): crear `tests/NOVA.Studio.Tests`, migrar las pruebas embebidas desde `Checks.cs`/`V2Checks.cs`/`QaChecks.cs`, retirar los flags de prueba del código de producción y corregir los 9 bugs confirmados de v4.0.0.

## Comprobaciones ejecutadas en la última sesión

- `dotnet build NOVA.Studio.sln -c Release` → `0 errores, 0 advertencias` sobre base `v4.0.0`.
- Baseline CLI `v4.0.0`: `--selftest=0`, `--v2-checks=0`, `--v3-checks=0` en carpeta scratch aislada.
- `dotnet run --project benchmarks/NOVA.Studio.Benchmarks/NOVA.Studio.Benchmarks.csproj -c Release` → completado (exit `0`), resultados exactos en [BENCHMARKS.md](BENCHMARKS.md).

## Archivos locales excluidos intencionadamente de Git

`NOVA Studio/`, `Setup.exe` y el perfil `.nova` personal permanecen únicamente en el disco local para validación de compatibilidad en modo lectura y **no deben subirse al repositorio**.
