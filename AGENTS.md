# AGENTS.md — Instrucciones permanentes de desarrollo

Manual obligatorio para cualquier agente de IA (**Antigravity**, **OpenAI Codex** u otros) y cualquier desarrollador humano que trabaje en `NOVA-Studio` desde distintos equipos o entornos CI.

---

## 1. Orden obligatorio de lectura (eficiencia de contexto)

Para minimizar consumo de contexto y evitar reanalizar todo el proyecto en cada sesión, lee los documentos **estrictamente en este orden**:

1. **`AGENTS.md`** *(este archivo)* — reglas permanentes, restricciones y protocolos.
2. **`HANDOFF.md`** — estado exacto actual, último commit, problemas abiertos y próximo paso.
3. **`ROADMAP.md`** — únicamente las tareas relevantes para el bloque actual (`P0`–`P4`).
4. **`PROJECT_SPEC.md`** — **solo las secciones numeradas (`§1`–`§12`)** referenciadas por las tareas activas.
5. **Documentación auxiliar (solo bajo demanda):**
   - [ARCHITECTURE.md](ARCHITECTURE.md), [DECISIONS.md](DECISIONS.md), [KNOWN_ISSUES.md](KNOWN_ISSUES.md), [HARDWARE_VALIDATION.md](HARDWARE_VALIDATION.md), [BENCHMARKS.md](BENCHMARKS.md), [DESIGN_SYSTEM.md](DESIGN_SYSTEM.md), [TESTING.md](TESTING.md).

---

## 2. Protocolo obligatorio al iniciar sesión

1. Comprobar estado local y ramas:
   ```powershell
   git status
   git branch -a
   ```
2. Sincronizar con remoto de forma segura (comprobar conflictos antes de fusionar o hacer fast-forward):
   ```powershell
   git fetch --all --prune
   git pull --ff-only
   ```
3. Leer [HANDOFF.md](HANDOFF.md), las tareas activas en [ROADMAP.md](ROADMAP.md) y únicamente las secciones `§` necesarias de [PROJECT_SPEC.md](PROJECT_SPEC.md).
4. Verificar que no existen conflictos con trabajo previo de otros agentes o equipos.
5. Compilar y ejecutar la batería base de pruebas (Sección 5) para confirmar el punto de partida real antes de editar código.

> **Nota Windows PATH:** En algunos entornos Windows/sandbox, `git.exe` y `gh.exe` pueden no estar en `$env:PATH`. Sus rutas habituales son `C:\Program Files\Git\cmd\git.exe` y `C:\Program Files\GitHub CLI\gh.exe`.

---

## 3. Protocolo obligatorio al finalizar cada sesión o bloque

La documentación se actualiza **junto con el código**, nunca como tarea opcional posterior:

1. Compilar la solución (`Release x64`, y `Debug x64` si aplica).
2. Ejecutar las pruebas automatizadas relevantes (y las nuevas pruebas de regresión cuando se corrija un bug).
3. Revisar cuidadosamente `git status` y `git diff` (sin archivos basura, temporales ni cambios ajenos a la tarea).
4. Actualizar **`HANDOFF.md`** con el estado real, pruebas ejecutadas, pruebas pendientes y próximo paso exacto.
5. Actualizar **`ROADMAP.md`** y **`CHANGELOG.md`** cuando cambie el estado de tareas o existan cambios relevantes.
6. Registrar toda decisión técnica o arquitectónica relevante en **`DECISIONS.md`** (formato ADR).
7. Realizar commits atómicos, coherentes y descriptivos.
8. Subir a GitHub (`git push origin <rama>`) y **verificar** que el push se completó correctamente (`git status` / `git log -n 2`).

---

## 4. Reglas de arquitectura y convenciones de código

- **Stack oficial:** `.NET 10` (`net10.0-windows7.0`), `C# 14`, `WPF`, plataforma `x64`.
- **Separación modular estricta:**
  - `src/NOVA.Core`: modelos, persistencia, migraciones, protocolo USB, sensores, ETW, políticas de entorno, simulador, actualizaciones.
  - `src/NOVA.Rendering`: `Renderer`, `ImageLruCache`, `GifFrames`, `ThumbnailService`, `EditorSurface`, `AlignmentGuides`, `LayerCommands`.
  - `src/NOVA.Studio`: sistema de diseño XAML (Dark/Light), `AppRuntime`, `TrayController`, `ShellViewModel` y vistas MVVM.
  - `tests/NOVA.Studio.Tests`: batería MSTest completamente separada del código de producción.
  - `benchmarks/NOVA.Studio.Benchmarks`: banco reproducible de métricas STA.
- **No volver a una `MainWindow` monolítica.** Mantener la lógica de negocio y ciclo de vida en `NOVA.Core`, `NOVA.Rendering` y `AppRuntime`.
- **Simulación fiel:** usar exactamente el mismo `Renderer`, `Protocol` y `Device` en Simulación (`VirtualScreenPort`) que en hardware real (`SerialScreenPort`).
- **Cambios acotados:**
  - Dividir tareas grandes en bloques independientes y verificables.
  - No reescribir componentes que ya funcionan correctamente.
  - No realizar cambios estéticos ni refactors ajenos al objetivo de la tarea.
- **Compatibilidad:** preservar compatibilidad con proyectos `.nova` y JSON v1 de NOVA Studio 4.0 mediante migraciones versionadas (`MigrationService`) y copias de seguridad previas.

---

## 5. Instrucciones de compilación, pruebas y herramientas

```powershell
# 1. Restaurar paquetes NuGet
dotnet restore NOVA.Studio.sln

# 2. Compilar solución completa (Release x64, determinista con -m:1)
dotnet build NOVA.Studio.sln -c Release -p:Platform=x64 --no-restore -m:1

# 3. Ejecutar batería automatizada MSTest (Microsoft.Testing.Platform)
dotnet tests/NOVA.Studio.Tests/bin/x64/Release/net10.0-windows7.0/NOVA.Studio.Tests.dll

# 4. (Opcional) Compilar Debug x64
dotnet build NOVA.Studio.sln -c Debug -p:Platform=x64 --no-restore -m:1

# 5. (Opcional) Ejecutar benchmarks de rendimiento
dotnet run --project benchmarks/NOVA.Studio.Benchmarks/NOVA.Studio.Benchmarks.csproj -c Release -p:Platform=x64
```

Herramientas de diagnóstico/QA integradas en `NOVA.Studio.dll` (modo aislado en directorio temporal, sin tocar datos del usuario):
- Auditoría visual multi-resolución: `dotnet src/NOVA.Studio/bin/x64/Release/net10.0-windows7.0/NOVA.Studio.dll --audit-screenshots <carpeta>`
- Perfilado en tiempo real: `dotnet src/NOVA.Studio/bin/x64/Release/net10.0-windows7.0/NOVA.Studio.dll --profile-probe <salida.json>`
- Prueba prolongada de estabilidad/fugas: `scripts/run-endurance.ps1 -Minutes 60`

> **Nota sobre `dotnet test`:** `NOVA.Studio.Tests.csproj` usa `EnableMSTestRunner=true` (Microsoft.Testing.Platform). Ejecutar el ensamblado directamente con `dotnet tests/NOVA.Studio.Tests/bin/x64/Release/net10.0-windows7.0/NOVA.Studio.Tests.dll` (igual que en `.github/workflows/ci.yml` y `release.yml`) es el método fiable en todos los entornos.

---

## 6. Restricciones técnicas, privacidad y seguridad

- **No sustituir librerías consolidadas** (`LibreHardwareMonitorLib`, `TraceEvent`, `System.IO.Ports`, `System.Management`) sin mediciones reproducibles que justifiquen el cambio.
- **Nunca subir al repositorio:** `NOVA Studio/`, `Setup.exe`, perfiles personales `*.nova`, carpetas `data/`, `.env`, tokens, credenciales, claves, logs personales ni rutas locales del usuario.
- Toda prueba automatizada en Git/CI debe usar fixtures anonimizados o generados dinámicamente en carpetas temporales aisladas (`TestHelpers.CreateIsolatedRoot`).
- **Conservar todas las mitigaciones de seguridad:**
  - `NativeLoader.Secure()` (`SetDefaultDllDirectories`).
  - Validación estricta de rutas y nombres reservados Windows (`CON`, `PRN`, `AUX`, `NUL`, `COM1`–`9`, `LPT1`–`9`) en `Store.Resolve`.
  - Límites de tamaño/compresión/Zip Slip/GIF en `Store.Import` y `SafeFiles.Image`.
  - Verificación SHA-256 fija de `installer/prerequisites/PawnIO_setup.exe` en `Startup.InstallCpu`.
  - Escrituras atómicas `.tmp`/`.bak` en `SafeFiles.Atomic`.
  - Actualizaciones sin tokens embebidos verificando `SHA256SUMS.txt` en tiempo constante (`UpdateService`).
- **Regla `.gitignore`:** conservar las excepciones `!src/NOVA.Studio/Themes/TokensDark.xaml` y `!src/NOVA.Studio/Themes/TokensLight.xaml` frente al patrón `*token*`.

---

## 7. Flujo de trabajo con GitHub

- **`main`**: versiones estables verificadas (`v4.0.0-baseline` preservado). No fusionar desde `develop` hasta completar validación física (`HARDWARE_VALIDATION.md`).
- **`develop`**: rama principal de integración de NOVA Studio 5.0.
- **Ramas temporales por alcance:** `fix/*`, `feature/*`, `perf/*`, `refactor/*`.
- **Prohibiciones estrictas:**
  - Nunca usar `git push --force` ni reescribir historial remoto compartido sin autorización expresa.
  - Nunca descartar trabajo local ni eliminar ramas automáticamente.
- **CI vs Releases:**
  - `.github/workflows/ci.yml` compila y ejecuta pruebas en cada push/PR (sin subir artefactos pesados); bajo demanda (`workflow_dispatch`) puede empaquetar y subir artefactos de desarrollo (retención 3 días) sin publicar release.
  - `.github/workflows/release.yml` publica en GitHub Releases (`NOVA-Studio` + espejo público de binarios `NOVA-Studio-Releases`) **solo** al crear una etiqueta `v*` (marcando automáticamente como `prerelease` si contiene `-`). No crear etiquetas de release por cambios menores.

---

## 8. Política estricta de veracidad y validación sin hardware

- **Cero métricas, pruebas o funcionalidades inventadas.** No asumir que una función existe porque aparezca en la documentación: contrastar siempre con el código real.
- Etiquetar explícitamente toda verificación como:
  - **`[TEST]`** — verificado automáticamente por pruebas unitarias/integración.
  - **`[SIM]`** — verificado en simulación completa (`VirtualScreenPort` + `SimulatedSensorSource`).
  - **`[HW PENDIENTE]`** — requiere la minipantalla USB física Turing Smart Screen (`VID_1A86&PID_5722`).
- **Nunca afirmar** que la comunicación con la pantalla física funciona correctamente si no se ha probado con hardware real. Toda medición histórica (p. ej. ~60–66 MiB RAM o ~0 % CPU en reposo) debe citarse únicamente como **referencia histórica**, nunca como medición verificada de una versión nueva sin re-medirla.

---

## 9. Reglas de Git y GitHub Actions (Límite de 0,5 GB)

1. **Artefactos de GitHub Actions:**
   - Todo paso con `actions/upload-artifact` debe llevar `retention-days` explícito (máximo `1`–`3` días para CI/pruebas; nunca dejar el valor por defecto de 90 días).
   - No subir binarios, instaladores ni carpetas `build/` o `dist/` en pushes normales; reservar la subida de binarios pesados únicamente para tags/releases o ejecución manual (`workflow_dispatch`).
2. **Higiene con Git y pushes:**
   - Agrupar cambios relacionados antes de hacer `git push` para no disparar workflows de CI innecesarios en cada ajuste pequeño.
   - En commits que solo modifiquen documentación (`.md`), comentarios o notas internas, incluir `[skip ci]` en el mensaje del commit para no consumir cuota ni almacenamiento de Actions.
   - Asegurar que `.gitignore` excluye siempre binarios compilados, cachés y artefactos temporales.
