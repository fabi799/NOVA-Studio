# BENCHMARKS.md — Mediciones Reales de Rendimiento

> **Política estricta:** Todos los valores mostrados aquí proceden de ejecuciones reales de `NOVA.Studio.Benchmarks`. Los entornos distintos no se comparan como mejora directa sin controlar hardware/carga.

## Entorno de referencia (Portátil de desarrollo)

- **Equipo:** Portátil Windows NT 10.0.26300.0 · 6 núcleos lógicos · x64
- **SDK / Runtime:** .NET 10.0.404 (`Microsoft.NETCore.App 10.0.15`, `Microsoft.WindowsDesktop.App 10.0.15`)
- **Hardware USB:** Sin pantalla física conectada (pruebas USB medidas mediante `BenchPort : IScreenPort`)
- **Proyecto complejo real de prueba:** Perfil de referencia de 31 capas (`320×480`, 11 sensores, 1 imagen de fondo, 5 rectángulos, 12 textos, 2 barras)

---

## Línea base medida: NOVA Studio 4.0.0 (`b6b25c8` / `v4.0.0-baseline`)

Medido el **2026-12-05** sobre el código fuente v4.0.0 reconstruido sin optimizaciones:

| Escenario | Media | p95 | Asignación / op | GC (G0/G1/G2) | Notas |
| --- | ---: | ---: | ---: | --- | --- |
| Render proyecto complejo (200 frames, Render+RentPixels) | 10,970 ms | 13,531 ms | 302,22 KiB | 26 / 26 / 26 | Alta presión GC por capas/recursos no congelados |
| Render proyecto complejo (cambio de sensor / paso, 100 it.) | 10,069 ms | 11,987 ms | 286,98 KiB | 11 / 11 / 11 | Invalida `staticLayers` completo en cambios |
| Caché de imágenes >8 entradas (12 PNGs × 60 renders) | 7,069 ms | 9,270 ms | 10,66 KiB | 33 / 33 / 33 | `images.Clear()` al pasar de 8 genera 33 GC Gen2 |
| `GifFrames.Decode` síncrono (50 fotogramas 320×480) | 191,846 ms | 197,962 ms | 5.878,57 KiB | 16 / 16 / 16 | Bloquea hilo UI; pasa por PNG en `MemoryStream` |
| Carga síncrona Biblioteca (20 proyectos + 15 recursos) | 101,634 ms | 102,712 ms | 5.801,18 KiB | 18 / 18 / 18 | Renderiza a resolución completa `320×480` en hilo UI |
| `Protocol.Rgb565` pantalla completa `320×480` (200 it.) | 0,257 ms | 0,400 ms | 300,12 KiB | 19 / 19 / 14 | Bucle escalar con asignación de `byte[]` |
| `EnvironmentPolicy.Update` (300 it.) | 3,102 ms | 4,680 ms | 4,14 KiB | 0 / 0 / 0 | Ejecuta `Split(',')` y `GetProcessById` en cada tick |
| `ProcessMeter.Read` (sin GPU PDH, 100 it.) | 1,559 ms | 2,472 ms | 5,37 KiB | 0 / 0 / 0 | — |
| `ProcessMeter.Read` (con GPU PDH, 15 it.) | 1,579 ms | 3,458 ms | 5,46 KiB | 0 / 0 / 0 | Medido en escritorio sin juego 3D activo |
| `Sensors.Get + Visual` (11 búsquedas × 500 it.) | 0,001 ms | 0,001 ms | 0,32 KiB | 0 / 0 / 0 | Clona `Reading` en llamadas auxiliares |

### Tráfico USB medido en línea base v4.0.0 (`BenchPort`)

| Escenario USB | Frames enviados | Bytes enviados | Observación |
| --- | ---: | ---: | --- |
| A — Reposo (0 px modificados) | 0 | 0 B | Detecta correctamente ausencia de cambios |
| B — Caja pequeña (`60×30`) | 1 | 3.606 B | Header 6 B + 3.600 B RGB565 |
| C — Dos zonas separadas (superior `y=40..90` + inferior `y=400..450`) | 1 | 229.606 B | **Cuello de botella:** bounding box único envía el 74,7 % de toda la pantalla |
| D — Pantalla completa `320×480` | 1 | 307.206 B | Máximo teórico de trama completa |

### Tamaño de despliegue v4.0.0 (`NOVA Studio\` original, excluyendo `data\`)

- **Archivos:** 510 archivos
- **Tamaño descomprimido:** 190,00 MiB (199.232.999 bytes)
- **Instalador (`Setup.exe`):** 57,32 MiB (60.100.907 bytes)

---

## Comparativa tras optimizaciones NOVA Studio 5.0 (Fase 6)

Medido el **2026-12-05** en el **mismo portátil de referencia** (`Windows NT 10.0.26300.0`, 6 núcleos, `.NET 10.0.404`, configuración `Release x64`):

| Escenario | v4.0.0 (Media) | v5.0 Fase 6 (Media) | Diferencia medida | Notas |
| --- | ---: | ---: | ---: | --- |
| `GifFrames.Decode` (50 fotogramas `320×480`) | 191,846 ms | **77,790 ms** | **−59,5 % (2,47×)** | `Bitmap.LockBits` directo sin PNG intermedio; GC G2 `16 → 9` |
| `Protocol.Rgb565` pantalla completa `320×480` | 0,257 ms | **0,127 ms** | **−50,6 % (2,02×)** | Codificación `unsafe` por `uint` desenrollada ×4 |
| Caché de imágenes (12 PNGs × 60 renders) | 7,069 ms | **4,914 ms** | **−30,5 %** | `ImageLruCache` O(1) 48 MiB; alloc `10,66 → 5,43 KiB/op`; GC G2 `33 → 15` |
| `EnvironmentPolicy.Update` (300 it.) | 3,102 ms | **0,002 ms** | **−99,9 %** | Caché de listas `Split` + guarda `hwnd==0`; alloc `4,14 → 0,01 KiB/op` |
| Render *Shinobi* (200 frames, `reuse:false`) | 10,970 ms | **10,747 ms** | −2,0 % | En producción la app usa `reuse:true` y omite renders en reposo / convergencia |
| Render *Shinobi* (cambio de sensor) | 10,069 ms | **9,774 ms** | −2,9 % | Lápices congelados `Freeze()` en caché |
| Tráfico USB Escenario C (*Shinobi* 2 zonas) | 229.606 B | **56.012 B** | **−75,6 % bytes USB** | `BandDiff` adaptativo; verificado `0 px` diff en `VirtualScreenPort` (`[SIM]` — `[HW PENDIENTE]`) |
| Tráfico USB Escenario B (caja `60×30`) | 3.606 B | **3.606 B** | 0 % (óptimo) | Elige rectángulo único automáticamente cuando es menor |
| Tráfico USB Escenario A (reposo) | 0 B | **0 B** | 0 B | Sin escrituras USB innecesarias |

> **Nota de transparencia:** `Library Sync Full-Size Load` en el banco sigue midiendo el bucle síncrono completo (`104,125 ms`) para paridad directa; en la UI real de `LibraryView` las miniaturas se cargan asíncronamente fuera del hilo UI con `ThumbnailService` (`DecodePixelWidth = 120`) y virtualización `Recycling`.

### Tamaño de despliegue self-contained medido (v4.0.0 vs v5.0.0)

| Despliegue (`win-x64` self-contained) | Archivos | Tamaño descomprimido | Reducción |
| --- | ---: | ---: | ---: |
| NOVA Studio 4.0.0 (`NOVA Studio\`, sin `data\`) | 510 | 190,00 MiB (199.232.999 B) | Base |
| NOVA Studio 5.0.0 (`publish\win-x64`, `SatelliteResourceLanguages=es` + recorte seguro) | **285** | **161,14 MiB** (168.966.815 B) | **−44,1 % archivos / −15,2 % (−28,86 MiB)** |
