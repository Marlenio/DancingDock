# Changelog

All notable changes to DancingDock are documented here.
The format follows [Keep a Changelog](https://keepachangelog.com/), and the
project adheres to [Semantic Versioning](https://semver.org/).

## [0.3.1.0] — Tooltip proximity, glass-bar width-only expansion, centred bar

Refinements to the adaptive background bar and the hover tooltips: tooltips
now sit just beyond the hovered icon instead of beyond the whole dock window,
the Aero Glass and Royal Glass bars expand only along the dock axis, and the
bar is vertically centred on the icons with equal top/bottom padding.

### Changed

- **Tooltips hug the icon.** `DockTooltipService` now passes the hovered
  element's animated outer edge to `TooltipWindow.ShowAt`, which places the
  tooltip a 6 px gap beyond that edge (previously 10 px beyond the dock
  window edge, far from the icons because the window reserves lift/reflection
  headroom). The tooltip tracks the icon while it magnifies.
- **Glass bars expand in width only.** New `DockTheme.BarFixedHeight` flag,
  set for Aero Glass and Royal Glass, freezes the bar's cross-axis span to the
  rest union: these themes expand only along the dock axis while icons
  magnify, even when dynamic height is selected.
- **Bar centred on the icons.** `ResolveBarPadding` now makes the cross-axis
  padding symmetric (top == bottom for a horizontal dock, left == right for a
  vertical one), so the margin above the icons always equals the margin below
  them and the bar stays vertically centred on the icon row.

## [0.3.0.0] — Adaptive background, high-res icons, tooltips, properties, unified drag & drop

The background bar now follows the magnified icons frame-by-frame, icons are
extracted at shell-native resolution, hover tooltips work on the transparent
overlay, every element has a full context menu with a properties window, and
applications, widgets and separators share one reorderable collection.

### Added

- **Adaptive Background Rendering.** `Rendering/BarGeometryCalculator.cs`
  computes, per animation frame, the rectangle that hugs the union of the
  magnified icon bounds (post-transform coordinates) plus configurable
  per-side padding, so no icon ever overflows the bar. The bar geometry is
  derived from the same engine frame as the icons — no independent
  storyboard, no ScaleTransform (corner radius, border and shadows stay
  undistorted). Settings: adaptive on/off (default on), uniform padding,
  fixed/dynamic height mode (fixed default, anchored to the configured
  screen edge in dynamic mode), corner-radius override.
- **High-resolution icon pipeline.** `IShellItemImageFactory` with
  `SHIL_JUMBO` extracts ≥256 px sources (instead of the old 32 px
  `SHGetFileInfo` large icon); `.lnk` shortcuts are resolved to their real
  target (chained links followed, custom icon index honoured by the shell);
  `SHGetFileInfo` remains the fallback for URLs and non-file targets.
  Drag & drop only identifies the source — the icon is always re-extracted
  at full quality. Cache is lossless PNG, versioned (`v3_`), swept
  automatically on pipeline changes, and can be regenerated from
  Settings → Widgets & data → *Clear icon cache* without removing items.
  New option *Show shortcut arrows* (Appearance tab) controls the link
  arrow overlay and is part of the cache identity.
- **DockTooltipService.** A dedicated tooltip window (not WPF ToolTip, which
  is incompatible with the transparent overlay and custom hit testing):
  appears after a configurable delay (default 400 ms), follows the live
  position of the magnified icon, never intercepts mouse input, never takes
  focus, and is clamped inside the monitor work area. Per-widget info:
  CPU/RAM/disk/network gauges, clock date+time, recycle bin contents.
  Settings: enable/disable, delay, opacity, font size, font colour and
  background colour (hex/ARGB; pure black is a valid opaque colour).
- **Tray toggle.** *Show tooltips on icons* in the tray menu, with a check
  mark reflecting the live state; toggling applies immediately and persists.
- **Context menus for every element** (apps, links, widgets, separators):
  open, change icon, properties, duplicate, remove, plus widget-specific
  entries (disk selection, colours, associated app).
- **Properties windows.** `ItemPropertiesWindow` (name, description, target,
  arguments, working directory, custom icon, custom tooltip, click/hover/
  launch effects, run as admin) and `WidgetPropertiesWindow` (name,
  description, background/foreground/indicator/text/hand colours, opacity,
  custom icon, update interval, associated application with arguments and
  working directory, custom tooltip) — only the options relevant to the
  selected widget kind are shown.
- **Full ARGB colour picker** (`ColorPickerDialog`): RGB + alpha channels,
  hex/ARGB entry, pure black/white, full transparency, custom colours and
  live preview. Opaque black (#FF000000) is distinct from transparent black
  (#00000000).
- **Widget custom icons** (ICO/PNG/JPEG/BMP; WEBP/SVG attempted with shell
  fallback) with three modes: original dynamic indicator, custom icon, or
  custom icon with the indicator overlaid. Data collection keeps running.
- **Associated applications for widgets:** any widget can launch an external
  app on click (e.g. CPU → Task Manager) without changing its internal
  behaviour; default behaviour is kept when unset.
- **Unified drag & drop.** Applications, widgets and separators live in one
  ordered collection (`ObservableCollection<DockItem>`); any element can be
  dragged between any two others, with insertion indicator, live spacing and
  automatic persistence. The lock setting is respected.

### Changed

- Icon rendering uses high-quality scaling from the ≥256 px source;
  reflections are generated from the original high-resolution bitmap.
- Settings JSON schema extended (bar padding/height/corner, tooltip
  appearance, shortcut arrows, per-item widget properties); existing
  configurations load unchanged and new properties fall back to defaults.

## [0.2.0.0] — Widget customization, video-inspired themes, bar geometry

Widget personalisation, two new themes modelled on the reference recording's
royal-blue glass dock, and fixes so the theme background bar hugs the dock
content and is painted at startup.

### Added

- **Per-widget disk selection.** The Disk widget can be pointed at a specific
  drive through a new *Disk* submenu in its context menu (every ready fixed /
  removable drive is listed). The choice is stored per item (`WidgetDisk`).
- **Per-widget foreground and background colours.** Every widget now offers a
  *Foreground* submenu (accent colour used by gauges, clock and disk bar) and a
  *Background* submenu (rounded plate drawn behind the widget), each with a
  palette plus a "default" swatch. Stored as `WidgetColor` /
  `WidgetBackgroundColor`.
- **Two new built-in themes** inspired by the reference recording: **Aero
  Glass** (light periwinkle translucent bar, `#80AAB4F5`) and **Royal Glass**
  (deeper royal blue-violet bar, `#8C465FD7`). Both use the gold run indicator
  (`#FDF16C`) and reflections. Themes are pure `DockTheme` data, so mouse-over
  magnification behaves exactly like every other theme.

### Changed

- **Digital clock enlarged and re-anchored.** The clock widget now draws at
  1.5× the icon size and is bottom-aligned to the icon pedestal, so the larger
  clock rests on the same baseline as the app icons instead of floating above
  them.
- **Theme bar hugs the dock content (≤ 10 px padding).** `UpdateBarGeometry`
  sizes the bar to the union of the icon/widget content bands plus at most 10 px
  on every side, clamped to the window bounds — replacing the previous
  full-window bar that overflowed well beyond the icons.
- **Bar painted at startup.** `ApplyBarTheme` was previously only invoked on
  theme/settings changes, so launching with a bar theme showed an invisible bar
  (geometry set, background brush null). It is now applied during `OnLoaded`.

## [0.1.0.0] — Magnification Engine Redesign

A ground-up rebuild of the mouse-over magnification ("fisheye" / continuous
wave) effect, replacing the previous per-icon `MouseEnter`/`MouseLeave`
storyboard approach with a centralized, distance-driven animation engine.

The most recent pass focused on **geometric stability**: the dock row no longer
"chases" the pointer. The mouse now controls only the influence *peak* (which
icon is enlarged); the row's absolute position is a deterministic function of
the current scales and a fixed anchor, so a stationary pointer produces no
continuous geometry change and the row always returns exactly to rest.

### Added

- **Continuous wave magnification.** Icon scale is now a pure function of the
  pointer's distance from each icon's rest center, producing a smooth macOS-style
  wave instead of discrete per-icon animations. Driven by pointer position, not
  `MouseEnter`/`MouseLeave`, so movement across the dock is continuous and
  resumable.
- **Selectable magnification curves** (`MagnificationCurve`):
  - `RaisedCosine` (default) — raised-cosine falloff.
  - `Gaussian` — Gaussian falloff.
  - `Smoothstep` — smoothstep falloff.
  Core math lives in `Rendering/MagnificationEngine.cs`
  (`Influence`, `CalculateScale`, `Smooth`, `ComputeVisualCenters`,
  `LogicalToVisual`, `VisualToLogical`).
- **Centralized `DockAnimationEngine`** (`Rendering/DockAnimationEngine.cs`):
  a single `CompositionTarget.Rendering` loop with monotonic time and
  frame-rate-independent exponential smoothing
  (`alpha = 1 - exp(-dt/tau)`). Separate taus for tracking (30 ms), activation
  (50 ms) and deactivation (75 ms). Interpolates a logical influence point and
  an activation value, then derives all geometry from them. Snaps at threshold
  and suspends the loop when idle.
- **Dynamic per-frame relayout.** Each frame computes
  `CurrentWidth[i] = BaseWidth[i] * Scale[i]` with centered alignment, so icons
  spread apart as they grow without overlapping and without reserved empty
  space. Anti-oscillation is enforced by keeping logical / rest / physical /
  animated coordinates separate and using a monotonic logical↔visual mapping.
- **Fixed-anchor deterministic layout.** The row is placed by a pure function of
  the current scales and a *fixed* anchor that never depends on the pointer, the
  previous frame, or the animated bounding box:
  `AnimatedWidth = Σ(ItemWidth·Scale) + TotalGaps`, and for a centered dock
  `start = AnchorWin − AnimatedWidth/2`. This preserves the invariant
  `(AnimatedLeft + AnimatedRight)/2 = AnchorWin`, so the row center is pinned
  regardless of where the pointer is. The anchor is derived from the dock's
  alignment (Start / Center / End) and the work area, and is recomputed only on
  layout changes — never per frame.
- **Displacement limit** (`DisplacementLimit`: Minimal / Balanced / Full).
  Caps how far the row may expand laterally. When the budget is exceeded the
  engine first compresses inter-icon gaps (down to a 2 px minimum) and then, if
  still over budget, trims the magnification excess. Budgets: Minimal 0.35,
  Balanced 0.70 (default), Full 1.00. This keeps edge-anchored docks from
  sliding off-screen while preserving the pinned-center invariant.
- **Edge-anchored growth.** Expansion grows away from the screen edge (top dock
  expands downward, bottom upward, left rightward, right leftward) via a per-edge
  `RenderTransformOrigin`, and the row is gently translated/clamped so the dock
  never leaves the monitor. The window size is stable (no per-frame Win32 resize).
- **Whole-element scaling.** Pedestal, shadow, reflection, icon and indicator all
  scale together in one coordinate system (`IconVisual` scale/lift/swing
  transform group with a configurable scale origin).
- **Hit testing follows the visual geometry**, so clicking an enlarged icon
  launches that app, with a small hysteresis at the edges.
- **Tooltip repositioning.** The tooltip follows the hovered icon's horizontal
  center, is placed beyond the maximum-magnification area, keeps a fixed vertical
  position per edge, honours a configurable delay, and hides on fast movement or
  app launch.
- **Optional launch glow** (400–1000 ms, disable-able, independent of
  magnification) as a new `HoverEffect.LaunchGlow`.
- **Settings → "Magnification Engine"** section with a live preview and a
  reset-to-defaults button, exposing: max scale (up to 170%), radius (in items),
  curve, the three taus, scale-bases, scale-reflections, dynamic relayout, edge
  anchoring, launch glow (with duration) and diagnostic mode.
- **Diagnostic overlay** (toggle-able): FPS, average/max frame time, layout
  update time, physical/logical pointer position, per-element scales, animated
  bounding box, and memory usage.
- **Per-widget accent colour (Properties → Colors).** Right-clicking any widget
  and choosing *Properties → Colors* opens a palette (Default, Red, Orange,
  Yellow, Green, Cyan, Blue, Purple, Pink, White). The choice is stored per
  widget (`DockItem.WidgetColor`) and persisted in `config.json`. It tints the
  widget's primary visual element: the value arc of the CPU/RAM/disk gauges, the
  hands and time text of the digital/analog clocks, the network up-arrow, and the
  recycle-bin body (with a darker fill variant). Every colour name is localised
  (EN + IT).

### Changed

- Default magnification parameters: icon 48 DIP base, `MagnificationMaxScale`
  1.55, radius 1.7× the rest center-to-center spacing, displacement limit
  Balanced. With the pointer at a center icon the wave peaks at 1.55 and tapers
  symmetrically (≈1.28 at ±1, ≈1.0 at ±2).
- The pointer no longer translates the dock. The previous implementation shifted
  the whole row to follow the cursor (`ComputeAnchoredShift` / a pointer-driven
  `_left`); that translation has been removed. The row position is now derived
  solely from the fixed anchor and the current scales (see *Fixed-anchor
  deterministic layout* above).
- `AppSettings` gained: `MagnificationMaxScale`, `HorizontalDisplacementLimit`,
  `MagnificationRadiusItems`, `MagnificationCurve`, `TrackTauMs`,
  `ActivateTauMs`, `DeactivateTauMs`, `ScaleBases`, `ScaleReflections`,
  `DynamicRelayout`, `EdgeAnchoredGrowth`, `LaunchGlowEnabled`, `LaunchGlowMs`,
  `DiagnosticMode`. (The older `MagnificationRadius` px, `MagnificationIntensity`
  and `AnimationDurationMs` properties are retained for compatibility but are no
  longer used by the engine.)
- Settings → Magnification Engine gained a **Max scale** slider (100–200 %) and
  a **Displacement limit** combo (Minimal / Balanced / Full); both are wired to
  the engine in real time and included in the reset-to-defaults action.
- Localization (EN + IT) added for every new setting.

### Fixed

- **The dock "chased" the pointer.** The whole row translated to follow the
  cursor because layout consumed a pointer-driven horizontal shift
  (`ComputeAnchoredShift` / a pointer-driven `_left`), so the dock's absolute
  position depended on the mouse. This has been removed: the mouse now influences
  only the scale peak, and the row is placed from a fixed anchor (see *Added*).
  Verified by the acceptance harness — moving the pointer produces zero global
  translation (drift ~1e-13), a stationary pointer produces no oscillation
  (~1e-13), and the row returns exactly to rest (residual 0.00) with no drift
  over 100 hover cycles.
- **Per-icon lift fought the magnification.** `ApplyEngineLayout` applied a
  residual `CurrentLift` that offset icons during the wave; lift is now zeroed
  there so the whole element scales in one coordinate system.
- **Centering drift on scaled icons.** `ApplyEngineLayout` previously positioned
  each element with `center - (BaseSize * scale) / 2`, which drifted left by
  `BaseSize * (scale - 1) / 2` (up to ~18 px at scale 1.6) because the element
  scales around a per-edge `RenderTransformOrigin` that is not always the
  element's center. Layout now solves for the position that lands the rendered
  center exactly on the engine's center for any scale origin.
- **Widget icons sat lower than the app icons.** A widget element was a bare
  `iconSize + 8` square with its content centred, while an app-icon element is
  `iconSize` (pedestal) + reflection + label rows tall with the pedestal at the
  top. Because the dock anchors both to the same cross-axis offset (bottom
  pinned), the widget's centred content landed ~17 px below the icon pedestals.
  Widgets now occupy the same total element height as app icons while keeping
  their drawing area at `iconSize`, so their content is centred exactly on the
  pedestal. The CPU/RAM/disk gauges are also centred within the drawing area
  (previously pinned to the top-left corner) and the network widget's arrows and
  rate labels were shifted to stay inside the icon-sized area.
- **Gauge value arc was drawn as a spoke, not an arc.** The CPU/RAM/disk gauge
  value indicators began their figure at the circle's *centre*, so they rendered
  as radial spokes instead of arcs hugging the circumference. The figure now
  starts at the arc's start angle on the circle
  (`PointOnCircle(center, radius, startAngle)`), so the arc correctly traces the
  ring in proportion to usage.
- **Widgets did not magnify with the pointer.** The circular widgets (CPU/RAM/disk
  gauges, clocks, network, recycle bin) now scale with the magnification wave
  exactly like app icons: `ApplyEngineLayout` drives each widget's
  `CurrentScale`/`ApplyScale()` and the scale origin comes from the same
  `ScaleOriginForEdge()` used by icons, so widgets grow and shrink smoothly on
  mouse-over and return precisely to rest.
- **Recycle bin ignored its accent colour.** The bin's body/lid and fill
  indicator now honour the Properties → Colors choice (falling back to the
  default recycle-bin blue when no colour is set).

### Previously completed (still in effect)

- Work-area anchoring, per-item context menus, and a "Lift above always-on-top
  windows" option (`LiftAboveTopmost`, default on) in the Behavior tab.

### Verification

- Math/regression harness (`WorkspaceTests`, links `MagnificationEngine.cs`,
  `DockAnimationEngine.cs` and `DockItem.cs`): scale table center 1.700 / ±1
  1.376 / ±2 1.004; mapping round-trip error ~2.8e-14; monotonic. All pass.
- **Stability acceptance tests** (n = 5 / 10 / 20 icons), all pass:
  1. Row center stays fixed under magnification (drift ~0).
  2. No global translation when the pointer moves (drift ~1e-13).
  3. Stationary pointer produces no oscillation (~1e-13).
  4. No icon overlaps at any scale.
  5. No clipping at the dock edges.
  6. Exact return to rest (residual 0.00, ~28 frames).
  7. No drift over 100 hover cycles (0.00).
  8. Displacement limit: Full expands wider than Minimal (675.6 > 662.4 px at a
     wide radius); Minimal stays anchored with no overlap/clipping.
  9. Pointer sweep: peak scale 1.550 (> 1.4) and no per-frame jump > 30 px.
- Build: 0 errors, 0 warnings (`net10.0-windows`).
- Visual: `PrintWindow(PW_RENDERFULLCONTENT)` captures with the diagnostic
  overlay confirm, with the pointer over the center icon, a scale wave
  `1.00 1.28 1.55 1.32 1.01`, `animC == restC` (dC 0 — the row center is
  pinned, no chase), symmetric lateral displacement (`-34.7 -26.2 -1.3 +24.7
  +34.5`) and `endErr 0.00`; at rest the overlay reads all scales 1.00 and
  dC 0.

### Known limitations

- Layered/dock windows are not composited into ordinary screen captures in some
  environments; verification uses `PrintWindow` (see `CaptureTool`).
- The diagnostic overlay reports the render-loop rate; when the pointer is
  active the loop runs continuously by design and suspends only when idle.
- In environments where an external agent or remote session moves the hardware
  cursor, synthetic `SetCursorPos` hover can be overridden between the move and
  the capture, making hover screenshots intermittent. The deterministic
  acceptance harness above is the authoritative stability check.
- A saved `config.json` written before this change may still carry an older
  `MagnificationRadiusItems` (e.g. 2.1); the stability fix is radius-independent,
  and the value can be reset from Settings → Magnification Engine.