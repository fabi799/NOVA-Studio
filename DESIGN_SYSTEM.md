# DESIGN_SYSTEM.md — Sistema de Diseño Visual NOVA 5.0

## 1. Filosofía visual

Inspirada en herramientas profesionales de escritorio (**VS Code, Figma, Blender, Stream Deck, Fan Control**): densidad de información equilibrada, contraste limpio, jerarquía tipográfica nítida, bordes finos de `1 px`, radios contenidos (`4 px`–`6 px`) y cero tarjetas gigantes ni degradados ornamentales sin función.

## 2. Paleta de color (`TokensDark` y `TokensLight`)

| Token | Oscuro (Principal) | Claro (`Light=true`) | Uso |
| --- | --- | --- | --- |
| `BgCanvas` | `#0D1017` | `#F3F5F9` | Fondo de aplicación y marco exterior |
| `BgSurface` | `#141821` | `#FFFFFF` | Paneles, barras laterales y listas |
| `BgElevated` | `#1B202C` | `#F8FAFC` | Controles interactivos, tarjetas compactas y cabeceras |
| `BgHover` | `#242B3A` | `#EDF1F7` | Estados hover / selección suave |
| `BorderSubtle` | `#252C3B` | `#DCE2EC` | Separadores de panel de `1 px` |
| `BorderStrong` | `#343E52` | `#BFC8D8` | Contornos activos y campos enfocados |
| `TextPrimary` | `#E6EAF2` | `#111827` | Títulos y valores principales |
| `TextSecondary` | `#9AA4B8` | `#4B5565` | Etiquetas y descripciones |
| `TextMuted` | `#667085` | `#6B7280` | Metadatos y ayudas discretas |
| `AccentPrimary` | `#4C8DFF` | `#2563EB` | Acción principal, selección de capa y foco |
| `StatusSuccess` | `#2BB673` | `#15803D` | Dispositivo conectado / checks válidos |
| `StatusWarning` | `#E5A93C` | `#B45309` | Avisos de elevación / simulación activa |
| `StatusDanger` | `#E5534B` | `#DC2626` | Errores de puerto / eliminación destructiva |

## 3. Tipografía, escala y espaciado

- **Familia UI:** `Segoe UI Variable Text`, `Segoe UI` (valores numéricos con tabulación fija donde aplique).
- **Familia Monoespacio:** `Cascadia Mono`, `Consolas` (diagnósticos, logs USB, valores numéricos precisos).
- **Escala:** Título de vista `18 px SemiBold`, Cabecera de panel `12 px SemiBold` uppercase/tracking discreto, Cuerpo `12.5 px`, Micro-etiqueta `11 px`.
- **Rejilla de espaciado:** unidad base `4 px` (`4`, `8`, `12`, `16`, `24`); radios `4 px` (botones, inputs), `6 px` (paneles/modales), `2 px` (badges).
- **Adaptabilidad:** diseñado para verse limpio desde `1024×640` / `1280×720` (portátiles con DPI 100–150 %) hasta monitores `1440p`/`4K`.
