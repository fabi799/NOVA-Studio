# CHANGELOG.md — Historial de cambios

Todos los cambios relevantes de este proyecto se documentan aquí siguiendo formato cronológico inverso.

## [5.0.0-dev] — En desarrollo (rama `develop`)

### Fase 0 — Recuperación de base, repositorio y línea base
- Reconstruido el proyecto compilable `NOVA.Studio` (`net10.0-windows7.0`, `x64`) desde `NOVA.Studio.dll` v4.0.0 sin modificaciones funcionales y etiquetado como `v4.0.0-baseline` en `main` (`b6b25c8`).
- Endurecido `.gitignore` para excluir binarios personales, carpetas `data/`, perfiles `.nova`, credenciales y artefactos temporales.
- Añadida batería inicial `benchmarks/NOVA.Studio.Benchmarks` y ejecutada la línea base real v4.0.0 en [BENCHMARKS.md](BENCHMARKS.md).
- Configurado repositorio privado de GitHub `NOVA-Studio` con ramas `main` y `develop`.
- Creada la documentación viva inicial del proyecto (12 documentos).

## [4.0.0] — Línea base (`v4.0.0-baseline`)
- Versión original compilada con soporte de diseño por capas, sensores `LibreHardwareMonitorLib`, captura ETW, protocolo serie USB Turing Smart Screen `320×480`/`480×320`, modos de rendimiento y empaquetado Inno Setup.
