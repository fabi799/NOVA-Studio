# NOVA Studio

Aplicación de escritorio en **.NET 10 + WPF (Windows x64)** para diseñar, previsualizar y controlar minipantallas USB Turing Smart Screen (`320×480` / `480×320`) de monitorización de hardware en tiempo real, con modo de simulación completo sin necesidad de pantalla física.

> **Estado actual:** **NOVA Studio `v5.0.2` (Estable)** publicada en `main` y `NOVA-Studio-Releases` (Latest Release). La línea base histórica `v4.0.0-baseline` permanece preservada en etiqueta `v4.0.0-baseline`.

---

## Descarga de versiones (Windows x64)

- **Última release pública (instalador autónomo y portable):** [GitHub Releases (`NOVA-Studio-Releases`)](https://github.com/fabi799/NOVA-Studio-Releases/releases)
  - **`NOVA-Studio-Setup.exe`**: instalador autónomo Inno Setup 6 para Windows 10/11 `x64` (incluye runtime .NET 10 self-contained, licencias, prerequisito `PawnIO_setup.exe` verificado por SHA-256 y opción de inicio automático elevado). Conserva tus diseños y ajustes en `%LocalAppData%\NOVA Studio` al actualizar.
  - **`NOVA-Studio-<versión>-win-x64-portable.zip`**: versión portable lista para descomprimir y ejecutar (guarda datos en `data\` junto al ejecutable).
  - **`SHA256SUMS.txt`**: huellas SHA-256 para verificar integridad antes de ejecutar.
- **Aviso de seguridad:** El instalador actual **no cuenta con certificado comercial de firma de código**, por lo que Windows SmartScreen puede mostrar una advertencia la primera vez. Verifica siempre la huella frente a `SHA256SUMS.txt`.

---

## Características principales

- **Monitorización de hardware** mediante `LibreHardwareMonitorLib` (CPU, GPU, RAM, red, almacenamiento y placa base opcional) y captura de FPS/frametimes en juegos vía **ETW** (`TraceEvent`, proveedores DXGI/D3D9).
- **Editor gráfico por capas** con 12 tipos de elementos (`Text`, `Sensor`, `Image`, `Rectangle`, `Ellipse`, `Line`, `Icon`, `Clock`, `Analog`, `Bar`, `Gauge`, `Chart`), reglas condicionales por umbral, fondos animados GIF, plantillas oficiales e importación/exportación en paquetes `.nova`.
- **Modo Simulación completo** (`VirtualScreenPort` + `SimulatedSensorSource`) que reutiliza exactamente el mismo motor `Renderer`, `Protocol` y `Device` que el hardware físico, incluyendo verificación pixel a pixel RGB565 y log de paquetes USB.
- **4 perfiles oficiales de rendimiento** (`Ultraeficiente`, `Equilibrado`, `Rendimiento visual`, `Personalizado`), Modo Gaming automático y compatibilidad retroactiva con perfiles y proyectos `.nova` de NOVA Studio 4.0.
- **Actualizaciones seguras sin tokens embebidos** (`UpdateService`) con canales `Estable` y `Experimental`, respaldo previo y verificación SHA-256 en tiempo constante.

---

## Requisitos

### Para ejecutar
- Windows 10/11 `x64`.
- Permisos de administrador opcionales bajo demanda (manifiesto `asInvoker` desde `v5.0.0-rc.5`, con botón de reinicio elevado y tarea programada elevada opcional para sensores completos de CPU/PawnIO y captura ETW).
- Pantalla USB Turing Smart Screen (`VID_1A86&PID_5722`) opcional: puede utilizarse íntegramente en **Modo Simulación**.

### Para compilar desde código fuente
- Windows 10/11 `x64`.
- `.NET SDK 10.0+` (`net10.0-windows7.0`).
- Opcional para generar `NOVA-Studio-Setup.exe` localmente: Inno Setup 6 (`ISCC.exe`).

---

## Instalación y compilación

```powershell
# Clonar y situarse en la rama de desarrollo activa
git clone https://github.com/fabi799/NOVA-Studio.git
cd NOVA-Studio
git checkout develop

# Restaurar y compilar Release x64
dotnet restore NOVA.Studio.sln
dotnet build NOVA.Studio.sln -c Release -p:Platform=x64 --no-restore -m:1

# Ejecutar batería automatizada MSTest (54 pruebas)
dotnet tests/NOVA.Studio.Tests/bin/x64/Release/net10.0-windows7.0/NOVA.Studio.Tests.dll

# (Opcional) Ejecutar benchmarks de rendimiento
dotnet run --project benchmarks/NOVA.Studio.Benchmarks/NOVA.Studio.Benchmarks.csproj -c Release -p:Platform=x64
```

### Uso rápido
- Ejecuta `NOVA Studio` desde el acceso instalado o `src\NOVA.Studio\bin\x64\Release\net10.0-windows7.0\NOVA.Studio.exe`.
- Navega por las 7 secciones (`Inicio`, `Editor`, `Biblioteca`, `Sensores`, `Dispositivo`, `Configuración`, `Diagnóstico`).
- Si no tienes la pantalla USB conectada, activa **Simulación** y **Sensores simulados** en la vista **Dispositivo** para probar diseños, animaciones y verificación del protocolo en vivo.

---

## Automatización de compilación y distribución

- **Código fuente privado:** `https://github.com/fabi799/NOVA-Studio`
- **Distribución pública de binarios:** `https://github.com/fabi799/NOVA-Studio-Releases`
- **CI de desarrollo (`.github/workflows/ci.yml`):** compila y ejecuta pruebas en cada push/PR sin consumir cuota de artefactos (ignorando cambios solo documentales); mediante ejecución manual (`workflow_dispatch`) genera opcionalmente ZIP portable + `NOVA-Studio-Setup.exe` como artefactos descargables (retención 3 días) sin publicar release.
- **Releases oficiales / RC (`.github/workflows/release.yml`):** se dispara únicamente al publicar una etiqueta `v*`, asocia la versión a su commit, inyecta la versión en `installer/NOVA.Studio.iss`, genera `SHA256SUMS.txt` y replica los binarios verificados a `NOVA-Studio-Releases` (mediante `secrets.RELEASES_REPO_TOKEN`).

---

## Estructura de la documentación

| Documento | Propósito |
| --- | --- |
| [AGENTS.md](AGENTS.md) | Manual obligatorio y protocolos de sesión para desarrolladores y agentes IA (Antigravity, OpenAI Codex). |
| [HANDOFF.md](HANDOFF.md) | Estado actual exacto, último commit, pruebas ejecutadas y próximo paso inmediato. |
| [PROJECT_SPEC.md](PROJECT_SPEC.md) | Especificación maestra numerada (`§1`–`§12`) para lectura selectiva. |
| [ROADMAP.md](ROADMAP.md) | Hoja de ruta priorizada (`P0`–`P4`) con IDs, dependencias, archivos y criterios de aceptación. |
| [DECISIONS.md](DECISIONS.md) | Registro histórico de decisiones técnicas y arquitectónicas (ADRs). |
| [CHANGELOG.md](CHANGELOG.md) | Historial cronológico de cambios por versión. |
| [ARCHITECTURE.md](ARCHITECTURE.md) | Detalle técnico del stack, módulos y pipeline de renderizado/USB. |
| [KNOWN_ISSUES.md](KNOWN_ISSUES.md) | Bugs resueltos de v4.0.0, defectos detectados en auditoría v5.0 y limitaciones. |
| [HARDWARE_VALIDATION.md](HARDWARE_VALIDATION.md) | Lista de comprobaciones físicas pendientes (`HW-01`..`HW-08`) con la minipantalla real. |
| [BENCHMARKS.md](BENCHMARKS.md) | Mediciones históricas reproducibles de rendimiento y tamaños de despliegue. |
| [DESIGN_SYSTEM.md](DESIGN_SYSTEM.md) | Tokens visuales Dark/Light, tipografía y espaciado. |
| [TESTING.md](TESTING.md) | Estrategia de pruebas unitarias, simulación, migración y auditoría visual. |
