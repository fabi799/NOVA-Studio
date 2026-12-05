# PROJECT_SPEC.md — Especificación de NOVA Studio 5.0

## 1. Propósito del producto

NOVA Studio es una aplicación de escritorio Windows (`x64`) para diseñar, gestionar y transmitir en tiempo real paneles de monitorización de hardware hacia minipantallas USB (`320×480` vertical / `480×320` horizontal) basadas en el protocolo serie Turing Smart Screen (`VID_1A86&PID_5722`), con un modo de simulación fiel que permite desarrollar y probar diseños sin pantalla física conectada.

## 2. Prioridades del sistema

1. **Estabilidad y seguridad:** tolerancia a desconexiones USB, fallos ETW recuperables, escrituras atómicas `.tmp`/`.bak`, validación estricta de paquetes `.nova`/ZIP/GIF y ausencia total de credenciales embebidas.
2. **Facilidad de uso:** flujo claro en 7 vistas (`Inicio`, `Editor`, `Biblioteca`, `Sensores`, `Dispositivo`, `Configuración`, `Diagnóstico`) orientado a mínimo número de clics.
3. **Consumo mínimo en videojuegos:** perfiles (`Eficiencia`, `Equilibrado`, `Fluidez`, `Personalizado`), Modo Gaming automático, captura bajo demanda y parada automática del renderizado cuando no existen cambios reales ni animaciones activas.
4. **Compatibilidad:** soporte completo de proyectos `.nova`, JSON v1 (`settings.json`, `performance.json`, `projects/*.json`), migraciones versionadas y copias de seguridad recuperables.
5. **Calidad visual:** interfaz comercial moderna en WPF con sistema de diseño coherente Dark/Light adaptable a resoluciones portátiles (`1280×720+`) y escritorio (`1920×1080+`) con escalado DPI.
6. **Mantenibilidad:** arquitectura desacoplada (`Core`, `Rendering`, `UI/MVVM`, `Tests`, `Benchmarks`).

## 3. Capacidades funcionales requeridas

- **Inicio:** resumen de dispositivo/simulación, diseño activo, vista previa en vivo, diseños recientes, pausa/apagado de pantalla y tira discreta de rendimiento.
- **Editor de diseños:** lienzo zoom/pan, selección múltiple, agrupación/desagrupación, alineación y distribución, ajuste a cuadrícula y guías inteligentes, capas con bloqueo/ocultación/reordenación/menú contextual, copiar/pegar/cortar/duplicar/deshacer/rehacer, atajos de teclado, inspector contextual, reglas condicionales por umbral y aviso de elementos fuera de lienzo.
- **Biblioteca:** diseños guardados, plantillas, recursos e imágenes/GIF, búsqueda, filtros, favoritos, miniaturas asíncronas, virtualización, importar/exportar `.nova`, duplicación y borrado seguro.
- **Sensores:** agrupación por hardware y categoría, búsqueda instantánea, valores en vivo, disponibilidad, permisos requeridos e inserción en 1 clic al diseño.
- **Dispositivo y Simulador:** selector COM/AUTO, brillo, orientación, reconexión, consola de simulación completa (pantalla virtual, escenarios de sensores, fallo de comunicación, suspensión/reanudación, log de paquetes USB y verificador de reconstrucción diferencial).
- **Configuración:** inicio automático, bandeja del sistema, tema Oscuro/Claro, perfiles de rendimiento, copias de seguridad/restauración, actualizaciones seguras desde GitHub Releases y diagnóstico intensivo opcional.
- **Diagnóstico:** métricas reales de CPU, RAM, renders/s, envíos USB/s, ahorro diferencial, ETW, estado de cachés LRU y errores recientes, con uptime >24 h correcto.
