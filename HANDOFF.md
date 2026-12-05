# HANDOFF.md — Estado exacto para continuidad entre sesiones

- **Última actualización:** 2026-12-05
- **Equipo actual:** Portátil de desarrollo (Windows NT 10.0.26300.0 x64, .NET 10.0.404, sin pantalla USB física)
- **Repositorio remoto (código privado):** `https://github.com/fabi799/NOVA-Studio`
- **Repositorio de binarios públicos (actualizaciones sin token):** `https://github.com/fabi799/NOVA-Studio-Releases`
- **Rama actual:** `develop`
- **Etiquetas publicadas:** `v4.0.0-baseline` (en `main`), `v5.0.0-rc.1`, `v5.0.0-pre-opt`, `v5.0.0-rc.2`, `v5.0.0-rc.3`, `v5.0.0-rc.4` (en `develop`)
- **Pruebas verificadas:** `38/38` MSTest passing (`0 errores, 0 advertencias`, incluyendo suite `StressAndEnduranceTests` y verificación de recursos BAML `EmbeddedWpfThemeAndViewResourcesExist`)
- **Estado de fases:**
  - **Fases 0–10 + Optimización Extrema (`v5.0.0-rc.2`):** Completadas, medidas con `--profile-probe` y `NOVA.Studio.Benchmarks`, empaquetadas (`NOVA-Studio-Setup.exe` 54,74 MiB + portable ZIP 67,10 MiB + `SHA256SUMS.txt`) y publicadas en `fabi799/NOVA-Studio-Releases`.
  - **Siguiente paso en el PC de sobremesa (con pantalla física):**
    1. `git clone https://github.com/fabi799/NOVA-Studio.git` (o `git fetch --all --prune && git checkout develop && git pull --ff-only`).
    2. Ejecutar `dotnet build NOVA.Studio.sln -c Release -p:Platform=x64 -m:1` y `dotnet tests/NOVA.Studio.Tests/bin/x64/Release/net10.0-windows7.0/NOVA.Studio.Tests.dll`.
    3. Ejecutar `scripts/run-endurance.ps1 -Minutes 60` y completar la lista `HW-01`..`HW-08` en [HARDWARE_VALIDATION.md](HARDWARE_VALIDATION.md) con la minipantalla Turing Smart Screen real.
    4. Una vez validada físicamente, fusionar `develop` → `main` y etiquetar `v5.0.0` estable (lo que disparará `.github/workflows/release.yml`).

## Comprobaciones ejecutadas en la última sesión

- `dotnet build NOVA.Studio.sln -c Release -m:1 --no-restore` → `0 errores, 0 advertencias` (5 proyectos).
- `dotnet tests/NOVA.Studio.Tests/bin/x64/Release/net10.0-windows7.0/NOVA.Studio.Tests.dll` → **`37/37` pruebas aprobadas** en `7,01 s` (`[TEST]` + `[SIM]`).
- `--profile-probe` + `NOVA.Studio.Benchmarks` → comparativa completa Antes (`v5.0.0-pre-opt`) vs Después (`v5.0.0-rc.2`) en [BENCHMARKS.md](BENCHMARKS.md): arranque `820,1 → 624,1 ms`, CPU reposo `0,156 % → 0,000 %`, CPU sensores fondo `0,260 % → 0,104 %`, RAM reposo `77,15 → 60,48 MiB`, escrituras disco reposo `0 B`.
- Empaquetado local con Inno Setup 6.7.3 → `NOVA-Studio-Setup.exe` (`54,74 MiB`, sin firma digital) + `NOVA-Studio-5.0.0-rc.2-win-x64-portable.zip` (`67,10 MiB`) + `SHA256SUMS.txt`.

## Archivos locales excluidos intencionadamente de Git

`NOVA Studio/`, `Setup.exe` y el perfil `.nova` personal permanecen únicamente en el disco local para validación de compatibilidad en modo lectura y **no deben subirse al repositorio**.
