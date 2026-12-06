# ARCHITECTURE.md — Arquitectura técnica de NOVA Studio 5.0

## 1. Elección de stack: .NET 10 + WPF (`net10.0-windows7.0`, `x64`)

Tras analizar la base v4.0.0 (`321 KiB` de código propio sobre runtime WPF + .NET 10), se decide **conservar WPF + .NET 10** frente a migraciones web (Electron / WebView2 / Blazor Hybrid) o WinUI 3:

- **Consumo en reposo y jugando:** WPF comparte proceso nativo sin subprocesos Chromium adicionales (`~150-300 MiB` extra evitados) ni puentes IPC para renderizar a `30 FPS`.
- **Paridad de renderizado:** El mismo motor WPF (`Renderer` con `DrawingVisual` + `RenderTargetBitmap` + `FormattedText`) alimenta la vista previa en vivo, el editor, el modo simulación (`VirtualScreenPort`) y el hardware físico (`SerialScreenPort`).
- **Ecosistema:** Integración directa y probada con `LibreHardwareMonitorLib 0.9.6`, `Microsoft.Diagnostics.Tracing.TraceEvent 4.0.2`, `System.IO.Ports 10.0.3` y `System.Management 10.0.2`.
- **Riesgo controlado:** El problema de v4.0.0 no era WPF sino acoplar 3.567 líneas en `MainWindow.cs` junto con pruebas embebidas y asignaciones sin caché.

## 2. Separación modular objetivo (Fase 2)

```
NOVA.Studio.sln
├── src/NOVA.Core          -> Modelos, Store, Migraciones, Protocol/Device, Simulador, Sensores, ETW, Hardware Policy, UpdateService
├── src/NOVA.Rendering     -> Renderer, ImageLruCache, GifFrames (LockBits + async), ThumbnailService, EditorSurface, Commands
├── src/NOVA.Studio        -> Sistema de diseño XAML (Dark/Light), AppRuntime, TrayController, MVVM Views & ViewModels
├── tests/NOVA.Studio.Tests -> MSTest (Protocolo, Simulación, Render, Store, Migraciones, Seguridad, Regresiones)
└── benchmarks/NOVA.Studio.Benchmarks -> Banco STA de rendimiento reproducible
```

## 3. Flujo de renderizado y envío USB (unificado real + simulado)

1. `Sensors` actualiza únicamente las métricas demandadas por capas visibles (o vista Sensores activa) y mantiene historial para gráficas y suavizado (`SmoothMs`).
2. `AppRuntime` evalúa cambios (`Revision`, animaciones, convergencia de suavizado, conexión activa o vista previa). Si nada cambia y el suavizado ya convergió, **no renderiza ni copia píxeles**.
3. `Renderer` produce el fotograma `320×480` / `480×320` reutilizando recursos congelados (`Freeze()`), caché LRU limitada en memoria (`48 MiB`) y caché de textos sin colisiones `Icon`/`Text`.
4. `Device` codifica la diferencia respecto al fotograma anterior usando codificación rápida `unsafe` desenrollada ×4 **BGRA → RGB565** (`Protocol.EncodeRgb565`) y selección adaptativa entre rectángulo único o bandas horizontales (`BandDiff`), enviando por `IScreenPort` (`SerialScreenPort` o `VirtualScreenPort`).
5. En Simulación, `VirtualScreenPort` decodifica exactamente los paquetes recibidos en su framebuffer RGB565 interno y permite comprobar pixel a pixel la fidelidad respecto al renderizado original.
