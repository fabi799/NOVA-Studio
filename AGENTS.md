# AGENTS.md — Instrucciones permanentes de desarrollo

Este archivo define las reglas obligatorias para cualquier agente o desarrollador que trabaje en `NOVA-Studio` (desde el portátil, el PC de sobremesa o entornos CI).

## 1. Protocolo obligatorio al iniciar sesión

1. Comprobar estado local: `git status` y `git branch -a`.
2. Sincronizar con remoto de forma segura: `git fetch --all --prune` y comprobar conflictos antes de fusionar o hacer `pull --ff-only`.
3. Leer [HANDOFF.md](HANDOFF.md), [ROADMAP.md](ROADMAP.md), [HARDWARE_VALIDATION.md](HARDWARE_VALIDATION.md) y [KNOWN_ISSUES.md](KNOWN_ISSUES.md).
4. Ejecutar `dotnet test -c Release` para verificar el punto de partida.
5. Nunca usar `git push --force`, ni descartar trabajo local, ni reescribir historial remoto compartido sin autorización expresa.

## 2. Reglas de arquitectura y calidad

- Mantener separación estricta entre **Core**, **Rendering**, **UI (MVVM)**, **Tests** y **Benchmarks**. No volver a una `MainWindow` monolítica.
- No sustituir librerías consolidadas (`LibreHardwareMonitorLib`, `TraceEvent`, `System.IO.Ports`, `System.Management`) sin mediciones reproducibles que lo justifiquen.
- Preservar compatibilidad con proyectos `.nova` y configuraciones JSON de NOVA Studio 4.0 mediante migraciones versionadas y copias de seguridad previas.
- Usar el mismo motor de renderizado (`Renderer`) y protocolo (`Protocol`/`Device`) en Simulación que en hardware real.

## 3. Reglas de privacidad, seguridad y veracidad

- **Nunca subir** al repositorio: `NOVA Studio/`, `Setup.exe`, perfiles personales `*.nova`, archivos `data/`, `.env`, tokens, credenciales, logs personales ni rutas locales del usuario.
- Toda prueba automatizada en Git/CI debe usar fixtures anonimizados en `tests/NOVA.Studio.Tests/Fixtures/`.
- Conservar todas las mitigaciones de seguridad: carga segura de DLLs (`SetDefaultDllDirectories`), verificación de rutas y nombres reservados Windows en `Store`, límites ZIP/GIF, verificación SHA-256 de `PawnIO_setup.exe`, escrituras atómicas `.tmp`/`.bak` y actualizaciones sin tokens embebidos.
- **Cero métricas inventadas:** distinguir siempre en toda documentación entre resultados **Medidos**, **Verificados por simulación** y **Pendientes de validación física**.

## 4. Flujo de ramas y commits

- `main`: versiones estables verificadas (`v4.0.0-baseline` preservado).
- `develop`: rama principal de integración v5.0.
- Ramas temporales por fase/alcance: `fix/*`, `feature/*`, `refactor/*`.
- Realizar commits atómicos y descriptivos tras completar y probar cada bloque; actualizar `HANDOFF.md` y `CHANGELOG.md` antes de cerrar sesión y hacer `git push`.
