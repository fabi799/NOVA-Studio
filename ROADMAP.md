# ROADMAP.md — Plan de ejecución de NOVA Studio 5.0

| Fase | Rama | Alcance principal | Estado |
| --- | --- | --- | --- |
| **Fase 0** | `main` / `develop` | Recuperación v4.0.0, benchmarks iniciales, repo privado GitHub y documentación viva | Completada |
| **Fase 1** | `fix/v5-baseline-stability` | Separación de tests (`NOVA.Studio.Tests`) y corrección de los 9 bugs confirmados | Completada |
| **Fase 2** | `refactor/v5-modular-architecture` | Separación modular (`NOVA.Core`, `NOVA.Rendering`, `NOVA.Studio`) y extracción de `AppRuntime` | Completada |
| **Fase 3** | `feature/simulation-engine` | Simulador completo (`VirtualScreenPort`, `SimulatedSensorSource`, comparador pixel-exacto) | Completada |
| **Fase 4** | `feature/design-system-shell` | Sistema de diseño Dark/Light, tokens XAML y shell principal de navegación | Completada |
| **Fase 5** | `feature/studio-views-editor` | Nuevo Editor profesional de diseños y las 7 vistas completas en MVVM | Completada |
| **Fase 6** | `feature/performance-optimizations` | Optimización extrema (idle, smoothing, ETW O(1), GIF `LockBits`, LRU, Biblioteca virtualizada, USB BandDiff + SIMD) | Completada |
| **Fase 7** | `feature/migrations-security` | Migraciones versionadas v4→v5 con backup, compatibilidad de perfiles y auditoría de seguridad | Completada |
| **Fase 8** | `feature/ci-installer-updates` | GitHub Actions CI/CD, reducción de tamaño self-contained, instalador portable y `UpdateService` | Completada |
| **Fase 9** | `feature/visual-qa-rc` | Capturas reales multi-resolución, auditoría visual crítica, pulido y pruebas de regresión | Completada |
| **Fase 10** | `develop` (`v5.0.0-rc.1`) | Versión candidata v5.0 lista para validación final con hardware físico en PC de sobremesa | Completada (`v5.0.0-rc.1`) |
