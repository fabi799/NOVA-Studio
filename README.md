# NOVA Studio

Aplicación de escritorio en **.NET 10 + WPF (Windows x64)** para diseñar, previsualizar y gestionar pantallas USB Turing Smart Screen (`320×480` / `480×320`) de monitorización de hardware en tiempo real, con modo de simulación completo sin necesidad de pantalla física.

> **Estado actual:** En evolución hacia **NOVA Studio 5.0** sobre la rama `develop`, conservando la base v4.0.0 recuperada en `main` (`v4.0.0-baseline`).

## Características principales

- **Monitorización de hardware** con `LibreHardwareMonitorLib` (CPU, GPU, RAM, red, almacenamiento, placas base) y captura de FPS/frametimes vía **ETW** (`TraceEvent`).
- **Motor de diseño gráfico** con capas (`Text`, `Sensor`, `Bar`, `Chart`, `Rectangle`, `Image`, `Icon`, `Clock`, `Analog`), reglas condicionales por umbral, fondos animados GIF y plantillas incluidas.
- **Modo Simulación completo** (`VirtualScreenPort` + `SimulatedSensorSource`) que usa exactamente el mismo motor de renderizado y empaquetado de protocolo que el hardware real.
- **Perfiles de rendimiento** orientados a mínimo impacto en juegos (`Eficiencia`, `Equilibrado`, `Fluidez`, `Personalizado`) y Modo Gaming automático.
- **Compatibilidad** garantizada con proyectos `.nova` y archivos JSON creados en NOVA Studio 4.0.

## Requisitos de compilación

- Windows 10/11 x64
- .NET SDK 10.0+ (`net10.0-windows7.0`)
- Opcional para generar instalador `.exe`: Inno Setup 6 (`ISCC.exe`)

## Compilación y pruebas rápidas

```powershell
dotnet restore NOVA.Studio.sln
dotnet build NOVA.Studio.sln -c Release --no-restore
dotnet test -c Release --no-build
```

Para ejecutar los benchmarks de rendimiento:

```powershell
dotnet run --project benchmarks/NOVA.Studio.Benchmarks/NOVA.Studio.Benchmarks.csproj -c Release
```

## Estructura del repositorio

- `src/NOVA.Core/` *(Fase 2)*: modelos de dominio, persistencia segura, protocolo USB, sensores, ETW y simulador.
- `src/NOVA.Rendering/` *(Fase 2)*: motor WPF `Renderer`, caché LRU de imágenes, decodificador GIF y superficie del editor.
- `src/NOVA.Studio/`: aplicación WPF principal, sistema de diseño y vistas MVVM.
- `tests/NOVA.Studio.Tests/`: batería de pruebas automatizadas MSTest (separada del código de producción).
- `benchmarks/NOVA.Studio.Benchmarks/`: banco reproducible de métricas de rendimiento.
- `installer/`: recursos de empaquetado (`licenses/`, `prerequisites/`, `NOVA.Studio.iss`).

## Actualizaciones automáticas con código fuente privado

- **Código fuente privado:** `https://github.com/fabi799/NOVA-Studio`
- **Distribución pública de binarios (sin código fuente):** `https://github.com/fabi799/NOVA-Studio-Releases`

`UpdateService` consulta las releases públicas de `NOVA-Studio-Releases` sin incrustar ningún token en la app, valida siempre `SHA256SUMS.txt` y crea una copia de seguridad previa (`backups/pre-update-*`).  
Para que GitHub Actions publique automáticamente los binarios al crear una etiqueta `v*`, añade un secreto `RELEASES_REPO_TOKEN` (Fine-Grained PAT con permiso `Contents: Read and write` únicamente sobre `NOVA-Studio-Releases`) en *Settings → Secrets and variables → Actions* de `NOVA-Studio`.

## Continuidad y validación física

- Consulta [HANDOFF.md](HANDOFF.md) antes de continuar el trabajo desde otro equipo.
- Consulta [HARDWARE_VALIDATION.md](HARDWARE_VALIDATION.md) para ver qué comprobaciones requieren la minipantalla USB física en el PC de sobremesa.
