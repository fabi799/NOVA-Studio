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

### Tamaño de despliegue self-contained medido (v4.0.0 vs v5.0.0-rc.2)

| Despliegue (`win-x64` self-contained) | Archivos | Tamaño descomprimido | Instalador / ZIP | Reducción |
| --- | ---: | ---: | ---: | --- |
| NOVA Studio 4.0.0 (`NOVA Studio\`, sin `data\`) | 510 | 190,00 MiB (199.232.999 B) | `Setup.exe`: 57,32 MiB | Base |
| NOVA Studio 5.0.0-rc.2 (`publish\win-x64`, `SatelliteResourceLanguages=es` + recorte seguro) | **285** | **161,16 MiB** (168.990.879 B) | `NOVA-Studio-Setup.exe`: **54,74 MiB** · Portable ZIP: **67,10 MiB** | **−44,1 % archivos / −15,2 % disco / −4,5 % instalador** |

---

## Auditoría profunda en tiempo real: `v5.0.0-pre-opt` vs `v5.0.0-rc.2` (Optimización Extrema)

Medido el **2026-12-05** en el **mismo portátil de referencia** mediante `NOVA.Studio.dll --profile-probe <json> --probe-project "Shinobi · Rojo y violeta.nova"` y `NOVA.Studio.Benchmarks.dll` (`Release x64`, perfil `Equilibrado`, sin pantalla USB física `[SIM]`):

| # | Métrica | Antes (`v5.0.0-pre-opt`) | Después (`v5.0.0-rc.2`) | Mejora medida | Estado / Objetivo |
| ---: | --- | ---: | ---: | ---: | --- |
| 1 | **Tiempo de arranque** (`App.Main` → `MainWindow.Loaded`) | 820,1 ms | **624,1 ms** | **−23,9 % (−196 ms)** | `[TEST]` ✅ `< 2.000 ms` |
| 2 | **CPU en reposo** (oculta en bandeja, 5 s) | 0,156 % | **0,000 %** (`< 0,01 %`) | **−100 %** | `[TEST]` ✅ `< 0,1 %` |
| 3 | **CPU en segundo plano con sensores activos** (5 s, `[SIM]`) | 0,260 % | **0,104 %** | **−60,0 %** | `[SIM]` ✅ `< 0,5 %` |
| 4 | **CPU con diseño complejo visible** (Editor *Shinobi*, 5 s, `[SIM]`) | 5,297 % | **1,558 %** | **−70,6 %** | `[SIM]` (UI WPF activa) |
| 5 | **CPU con UI abierta en Inicio** (incl. apertura inicial LHM) | 5,798 % | **3,472 %** | **−40,1 %** | `[TEST]` |
| 6 | **RAM privada en reposo** (oculta en bandeja) | 77,15 MiB | **60,48 MiB** | **−21,6 % (−16,67 MiB)** | `[TEST]` (~60 MiB objetivo WPF) |
| 7 | **RAM privada en segundo plano con sensores** | 79,54 MiB | **62,37 MiB** | **−21,6 % (−17,17 MiB)** | `[SIM]` |
| 8 | **RAM privada con interfaz abierta** (Inicio / Editor *Shinobi*) | 80,49 / 90,35 MiB | **64,41 / 82,29 MiB** | **−20,0 % / −8,9 %** | `[TEST]` ✅ `< 120 MiB` |
| 9 | **Asignaciones en reposo** (oculta en bandeja) | 4,77 KiB/s | **0,00 KiB/s** | **−100 %** | `[TEST]` ✅ cero churn |
| 10 | **Asignaciones en segundo plano con sensores** | 19,16 KiB/s | **9,50 KiB/s** | **−50,4 %** | `[SIM]` |
| 11 | **Asignaciones y GC con diseño complejo visible** | 314,63 KiB/s (`GC 1/1/0`) | **116,73 KiB/s** (`GC 0/0/0`) | **−62,9 % · 0 GC** | `[SIM]` ✅ |
| 12 | **Escrituras en disco en reposo** (`GetProcessIoCounters`) | 0 B (0 ops) | **0 B (0 ops)** | **0 B/s** | `[TEST]` ✅ |
| 13 | **Render *Shinobi* (`reuse=true`, 200 frames)** | 7,537 ms · 76,94 KiB/op · GC `2/0/0` | **7,400 ms · 59,05 KiB/op · GC `1/0/0`** | **−23,3 % alloc · −50 % GC** | `[TEST]` ✅ |
| 14 | **Tamaño instalador (`NOVA-Studio-Setup.exe`)** | 57,32 MiB (v4.0.0) | **54,74 MiB** | **−4,5 % (−2,58 MiB)** | `[TEST]` (sin firma digital) |

> **Validaciones pendientes en hardware real (`[HW PENDIENTE]`):** impacto en FPS de videojuegos reales (1 % low / 0,1 % low), temperatura/consumo con pantalla Turing Smart Screen conectada por USB físico y prueba prolongada >24 h en el PC de sobremesa (script reproducible en `scripts/run-endurance.ps1`).

---

## Comparativa real Antes vs Después: `v5.0.0-rc.4` (`8b7b6ef`) → candidata `v5.0.0-rc.5` (`2026-12-07`)

Medido en el **mismo equipo** (`Windows NT 10.0.26300.0` · 20 núcleos lógicos · `.NET 10.0.15`, `Release x64`, perfil `Equilibrado`, sin pantalla USB física `[SIM]`) mediante `NOVA.Studio.Benchmarks.dll` y `NOVA.Studio.dll --profile-probe`:

### Perfilado en tiempo real (`--profile-probe`)

| Métrica | Antes (`8b7b6ef` / `rc.4`) | Después (`rc.5` candidata) | Variación medida | Etiqueta |
| --- | ---: | ---: | ---: | --- |
| **Arranque (`App.Main` → `Loaded`)** | 702,3 ms | **537,0 ms** | **−23,5 % (−165,3 ms)** | `[TEST]` |
| **CPU UI abierta en Inicio** | 0,859 % | **0,830 %** | −3,4 % | `[TEST]` |
| **Asignaciones UI abierta en Inicio** | 116,60 KiB/s | **110,91 KiB/s** | −4,9 % (`0 GC`) | `[TEST]` |
| **CPU en reposo oculta en bandeja** | 0,000 % | **0,031 %** | `< 0,1 %` (estable) | `[TEST]` |
| **Asignaciones en reposo oculta** | 1,58 KiB/s | **0,00 KiB/s** | **−100 %** (`0 GC`) | `[TEST]` |
| **Escrituras disco en reposo** | 0 B (0 ops) | **0 B (0 ops)** | **0 B/s** | `[TEST]` |
| **CPU segundo plano con sensores (`[SIM]`)** | 0,156 % | **0,078 %** | **−50,0 %** (`0 GC`) | `[SIM]` |
| **CPU diseño complejo visible (`[SIM]`)** | 0,312 % | **0,265 %** | **−15,1 %** (`0 GC`) | `[SIM]` |
| **Asignaciones diseño complejo visible** | 207,03 KiB/s | **195,34 KiB/s** | −5,6 % (`0 GC`) | `[SIM]` |
| **RAM privada reposo / UI Inicio** | 91,01 / 91,04 MiB | 91,94 / 94,68 MiB | +1,0 % / +4,0 % (estable `< 120 MiB`) | `[TEST]` |
| **Working Set reposo / UI Inicio** | 167,94 / 167,61 MiB | 174,09 / 177,00 MiB | +3,7 % / +5,6 % | `[TEST]` |

### Microbenchmarks STA (`NOVA.Studio.Benchmarks`)

| Escenario | Antes (`8b7b6ef`) | Después (`rc.5` candidata) | Notas |
| --- | ---: | ---: | --- |
| `Library Sync Full-Size Load (20p + 15a)` | 103,978 ms (`p95 107,580 ms`) | **93,944 ms** (`p95 96,072 ms`) | **−9,6 %** |
| `Image Cache Thrash (12 PNGs × 60)` | 4,856 ms · `4,58 KiB/op` | 4,991 ms · **`4,25 KiB/op`** | **−7,2 % alloc** |
| `GifFrames.Decode (50 frames 320×480)` | 67,317 ms · `5.711,33 KiB/op` | 71,947 ms · `5.692,32 KiB/op` | Varianza normal GDI+; `AsyncGifLoading` evita bloqueo UI |
| `Protocol.Rgb565 Full 320×480` | 0,102 ms · `300,11 KiB/op` | 0,105 ms · `300,10 KiB/op` | Paridad exacta |
| `USB Scenario C (2 zonas BandDiff)` | `56.012 B` | **`56.012 B`** (`0,15 ms`) | Paridad exacta |
| `Render Synthetic 31L (reuse=true, 200f)` *(nuevo)* | N/D | **6,303 ms** (`p95 7,103 ms`, `53,08 KiB/op`, `0 GC`) | Escenario sintético reproducible sin `.nova` personal |
| `Render Static Layer Single Edit (100f)` *(nuevo)* | N/D | **5,903 ms** (`p95 6,164 ms`, `62,15 KiB/op`, `0 GC`) | Invalidación selectiva `StaticLayerSignature` (1 de 31 capas) |
| `GIF Playback Cached Stamp+Check (500 ticks)` *(nuevo)* | N/D | **0,001 ms** (`0,05 KiB/op`, `0 GC`) | Bucles indexados sin LINQ |
| `ThumbnailService Cold Load (15 PNGs)` *(nuevo)* | N/D | **13,757 ms** (`51,85 KiB/op`, `GC 2/2/2`) | `DecodePixelWidth = 120` |
| `ThumbnailService Cached Load (15 PNGs)` *(nuevo)* | N/D | **0,498 ms** (`0,02 KiB/op`, `0 GC`) | **27,6× más rápido**, **−99,96 % alloc** |

> **Mediciones no realizables sin hardware/juego real:** FPS efectivos en pantalla USB física, latencia de refresco físico CH340, impacto en 1 % low / 0,1 % low de videojuegos reales y estabilidad térmica/memoria >24 h (`[HW PENDIENTE]`).
