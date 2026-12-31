# Changelog

All notable changes to DancingDock are documented here.
The format follows [Keep a Changelog](https://keepachangelog.com/), and the
project adheres to [Semantic Versioning](https://semver.org/).

## [0.5.1.0] — Independent-review remediation: running apps, settings honesty and resource discipline

### Fixed

- **Minimized windows are running apps.** The window scan no longer excludes
  minimized windows: the running indicator stays lit while an app is
  minimized, and clicking its icon restores and activates the existing window
  (the previously unreachable `SW_RESTORE` path) instead of launching a second
  instance. `BringToFront` prefers a visible window and falls back to
  restoring a minimized one. (The 0.5.0.0 "running-window matching" fix did
  not cover this case.) Regression-tested with a real minimized window.
- **Displacement limit honored with a single element.** The lateral
  displacement budget skipped its scale-reduction stage when the dock held
  only one element; the budget now applies for any element count. The engine
  also publishes the budget-reduced scales as the rendered scales, so the
  drawn icon size and the computed centers can no longer disagree when the
  budget cuts in.
- **Edge distance range matches the behavior.** The Position slider offered
  negative distances that silently behaved like 0 (the dock is always kept
  inside the work area). The slider and the model range now start at 0 and
  the comments describe the actual behavior; old configurations with a
  negative value load clamped to 0, which is what they already looked like.
- **PowerShell scripts launch.** A `.ps1` dock item is now executed with
  `powershell.exe -NoProfile -ExecutionPolicy Bypass -File <script>`
  (arguments supported, `runas` elevates the host) instead of being opened
  with the default `.ps1` association, which opened the script in an editor.
- **The "Animation duration" slider is gone.** The setting was never read by
  the engine (transition timing is driven by the magnification-engine tau
  sliders). The dead slider and its labels were removed; the
  `AnimationDurationMs` property stays in the model as documented legacy.
- **"Show open apps not on the dock" removed.** The checkbox drove a scan
  branch whose result no UI consumed. The checkbox, the setting and the
  unused event were removed; old configurations load unchanged (unknown
  fields are preserved).
- **Restart hand-off is bounded.** The `--restart-handoff` wait for the
  single-instance mutex now times out after 15 seconds instead of blocking
  forever, and an abandoned mutex (old instance crashed) is treated as a
  successful hand-off instead of quitting with "already running".
- **Drop position respected for URL/text drops**, matching file drops; the
  icon-replacement drop hit-test uses the magnified (rendered) bounds instead
  of the resting size; and the insertion indicator now matches the visible
  geometry because the wave is held off while an external drag hovers the dock.
- **Gaussian influence curve is continuous at the radius.** The raw curve was
  truncated at `exp(-4) ≈ 0.0183`, a small visible step; it is now normalized
  to reach exactly 0 at the edge of the influence.

### Changed

- **The low-level mouse hook is installed only when a mode needs it**
  (auto-hide or always-visible lift tracking) and removed otherwise, instead
  of for the whole process lifetime.
- **Widgets no longer block the UI thread**: disk, network and recycle-bin
  queries run on a background task and apply their result on the dispatcher
  (single-flight, like the GPU widget already did).
- **Widget update timers are suspended while the dock is hidden** (auto-hide,
  tray hide, fullscreen), so hidden widgets stop polling the system and
  rebuilding reflection bitmaps.
- **Shape-parameter sliders coalesce their rebuilds** (150 ms debounce)
  instead of rebuilding the whole dock on every slider step.
- **Tray menu check mark for the lock state**, like the tooltips entry.
- **Shortcut resolution is cached** (bounded, invalidated per item) so the
  running-app scan no longer repeats COM `.lnk` resolution every cycle.
- **The icon disk cache is pruned**: entries untouched for 30 days are
  deleted at startup and the oldest ones beyond 400 files are trimmed.
- `AnyWindowOverBar` ignores the app's own windows, matching
  `SomethingCoversBar`.
- Removed dead code: `MagnificationEngine.LogicalToVisual`/`VisualToLogical`
  (unused since the 0.4 layout rewrite) and the never-read
  `AddEffect`/`RemoveEffect`/`ShowHideEffect` settings. `IconVisual.SetRunning`
  no longer takes an unused window-count parameter (the count is shown in the
  tooltip).

### Added

- Regression tests: minimized-window scan/restore (real window), negative
  edge distance, single-element displacement budget, Gaussian continuity at
  the radius.

## [0.5.0.0] — Static review remediation: geometry, persistence, interop and robustness

### Fixed

- Corrected DPI conversion, vertical axis geometry, tooltip sizing/placement and
  fit-to-screen calculations so layout and hit testing use consistent coordinates.
- Hardened configuration loading/import, backup recovery, atomic saves and restart
  hand-off; invalid or future configurations are rejected without losing state.
- Corrected native `PROPVARIANT`/AUMID handling, COM and Win32 resource cleanup,
  icon invalidation, application launching and running-window matching.
- Improved widget animation, GPU query caching/cancellation, theme updates, event
  cleanup and settings-window snapshot/restore behavior.
- Updated release/publish scripts, tools, tests and documentation for the reviewed
  behavior. The release number is pinned to **0.5.0.0** in the project and manifest.

## [0.4.0.1] — Documentation: project-wide AI-assistance note

### Changed

- **The README's AI-Assisted Development note uses the project-wide wording.** The
  paragraph that named the assistant tool and the model behind it ("Strata, powered
  by Claude") was wrong and is gone; the section now carries the same two sentences
  used by the other projects — developed with the assistance of Artificial
  Intelligence (AI), and AI tools used to support software design, source code
  generation, debugging, and documentation.
- **Version bump only otherwise.** No behaviour or code change since 0.4.0.0; the
  project file pins `0.4.0.1` so every shipped file reports the release number.

## [0.4.0.0] — Bar activation on mouse-over, adjustable launch effect size

### Added

- **The bar can come back to the front on mouse-over.** When a window sits in front
  of the bar in "Always visible" mode, the bar used to raise itself only when a
  click actually landed on it. *Settings ▸ Comportamento* now has **Porta la barra
  in primo piano** with two choices: *Con un click* (the previous, still default
  behaviour) or *Con il passaggio del mouse*, which raises the bar as soon as the
  pointer enters a visible part of it. Hover activation only fires when another
  application really is stacked above the bar's band — the check walks the Z-order
  and ignores the desktop, the taskbar, tool windows and the app's own popups — so
  sweeping the mouse over a bar that is already on top changes nothing. The lift
  still persists until a click elsewhere or a covering foreground window hands the
  front back.
- **Launch effect size.** *Settings ▸ Animazioni* has **Ampiezza dell'effetto
  all'avvio**: a slider from **1 to 10** (1 = smallest) scaling the amplitude of
  the launch effect — lift height, swing angle, zoom amount, fade depth, glow —
  without touching its duration. The multiplier is 0.2× at 1, 1.0× at 5 and **3.5×
  at 10**: the lower half of the slider keeps the old 0.2× per step, the upper half
  opens up to the big throws. 5 is exactly what the effects were drawn with before
  the option existed, so an existing configuration looks unchanged. The value
  applies to icons and widgets alike and is read live: the next click uses it, no
  Apply.

### Changed

- **The release number is in every file now.** `InformationalVersion` is pinned in
  the project file, so the shipped `exe` and `dll` report `0.4.0.0` as their
  product version instead of the SDK default `0.4.0.0+<git commit>`.

### Fixed

- The hover / launch effect pickers listed the launch glow as the raw key
  `Effect_LaunchGlow`; it is labelled *Halo burst* / *Alone luminoso* now.
- The tooltip of *Risolleva la barra sopra le finestre sempre in primo piano* still
  described the pre-0.3.2 click-only behaviour; it now describes bringing the bar
  back to the front, whichever way that is triggered.

## [0.3.3.0] — Dock-wide hover and launch effects, one-colour windows and tray menu

### Changed

- **Hover and launch effects are dock options now, not per-item ones.** The two
  pickers in *Modifica Proprietà* are gone; the *Animazioni* tab of the Settings
  window has a new **Effetti al passaggio e all'avvio** section with one pair of
  choices that applies to the whole bar. This also fixes what the old pickers
  promised: the per-item hover effect was never read by the render loop, so
  changing it did nothing, and the launch effect only existed per icon. The choice
  is applied live — the next hover or click uses it, no restart, no Apply button.
- **Widgets animate like icons.** `WidgetVisual` gained the lift, swing, opacity
  and glow layers the icons already had (both now implement `IDockAnimatable`), and
  takes the same edge-anchored lift direction, so Bounce, Lift, Swing, Fade, Glow
  and Zoom move a clock or a network widget away from the screen edge instead of
  doing nothing. A launch glow on a widget falls back to its glow layer, since a
  widget has no halo.
- **The tray menu is one flat surface.** The notification-area menu was a native
  Win32 `TrackPopupMenu`, so it mixed the system's grey icon gutter and grey hover
  bar with a white background. `TrayService` now builds a WPF `ContextMenu`
  (`Themes/UiMenu.xaml` + `MenuTheme`) that merges the window palette it is opened
  with: one background (`Brush.Popup.Background`), one hairline border, accent
  check mark, hairline separator, accent-tinted hover, in light and dark. It also
  follows the app's language and can be opened while the dock is hidden.
- **The Settings window (and every themed window) is one colour top to bottom.**
  Two things made it look two-tone: Windows painted its own caption (a warm beige
  in light mode, near-black in dark) above the palette-coloured client area, and in
  light mode the `TabControl` still used its default white content panel inside the
  grey window. `WindowTheme.ApplyCaption` now pins `DWMWA_CAPTION_COLOR`,
  `DWMWA_TEXT_COLOR` and `DWMWA_BORDER_COLOR` to the palette brushes (older Windows
  rejects the attributes and keeps the immersive-dark behaviour), and `UiLight.xaml`
  gained the flat `TabControl` style the dark palette already had. The selected tab
  is a soft wash with the accent underline instead of a white card. Measured on
  screen: caption, tab strip, content and button bar all `#F0F0F0` in light, all
  `#2B313A` in dark; input fields stay one step darker/lighter on purpose.

### Compatibility

- `DockItem.HoverEffect` / `LaunchEffect` stay in the model so an older
  `config.json` still loads, but nothing reads them any more.

### Added

- `--debug-effect=<effect>` (or `widget:<effect>`, optional `@<delay ms>`) plays one
  effect on the first icon or widget, which is how the animations above were
  captured frame by frame.
- **`scripts/release.ps1`: one command per release.** It stops the running dock,
  runs the tests, publishes `dist/self-contained` (app + full .NET/WPF runtime) and
  `dist/framework-dependent` (app only, for machines that already have the .NET
  Desktop Runtime), strips the `.pdb` files and writes the two archives
  `DancingDock<version>_Windows_x64.zip` and
  `DancingDock<version>_Windows_x64_no_runtime.zip`, taking `<version>` from the
  project file. Part of every release from now on; `dist/` stays out of git.

## [0.3.2.1] — Shared reflection, readable tooltip opacity, live magnification centring

### Changed

- **The reflection belongs to the dock, not to the theme.** The *Reflection*
  controls (enable, gap under the icons, width) used to be written into the active
  theme as a custom-theme override, so switching theme changed the mirror and its
  distance. They now live in `AppSettings` (`ReflectionEnabled`, `ReflectionGap`,
  `ReflectionWidthScale`) and `MainViewModel.WithSharedReflection` stamps them onto
  every theme the app hands out, so all six themes, and any custom or imported one,
  show the same reflection. The height ratio and the opacity stay per theme, they
  are part of the theme's look. A config written before this keeps its values: the
  shared settings are seeded once from the active theme, which used to carry them.
- **Edge distance range is now -10 to 300 px** (slider and typed value, through
  `AppSettings.EdgeDistanceMin`/`Max`) instead of -500 to 500, which let the dock be
  pushed far off-screen with no way back.
- **The Settings window is 610 px wide** (was 560) and the four buttons of the
  *Widgets* tab sit in a `WrapPanel`: in Italian ("Ripristina tutte le
  impostazioni") a horizontal row ran past the window edge and the last button was
  cut off.

### Fixed

- **The tooltip opacity setting now does something visible.** The tooltip is a
  layered window (per-pixel alpha), and the transparency was set as
  `Window.Opacity`, which the compositor does not honour there: the bubble stayed
  solid at any value, and where it did change it faded the text along with the
  background. The factor now multiplies the alpha of the bubble's background,
  border and shadow, and the label stays fully opaque, so a low opacity gives a
  readable translucent bubble. Measured over a bright test colour: green channel
  245 at 100%, 114 at 25%.
- **The magnification live preview re-places the dock.** Changing *Maximum
  magnification* (or any engine control) before pressing *Apply* resized the dock
  window but left its origin where it was, so at a high scale the bar was no longer
  centred and at a low scale part of it fell outside the new bounds.
  `OnMagnificationPreview` now runs the same `RebuildAndReposition` path that Apply
  uses: dragging the slider from 100% to 200% keeps the window centred on the
  monitor (centre x stays 1720 on a 3440 px screen, width 1712 to 3162).

## [0.3.2.0] — Shared window theme, persistent click lift, wider dialogs

### Added

- **The "Window theme" option really themes the windows.** `AppSettings.UiTheme`
  was stored but never read: every window kept whatever colours its XAML had.
  `Themes/WindowTheme` now resolves it — *System* follows
  `HKCU\...\Themes\Personalize\AppsUseLightTheme`, *Light* and *Dark* force one —
  and merges the matching palette (`Themes/UiLight.xaml`, `Themes/UiDark.xaml`)
  into every dialog: Settings, item properties, the input dialog and the Recycle
  Bin icon editor. The caption follows the client area through
  `DWMWA_USE_IMMERSIVE_DARK_MODE`, so a dark window no longer wears a white
  title bar. Switching the option in the General tab repaints the open windows
  immediately (no Apply needed, and Cancel reverts it); the dark palette brings
  flat templates for the controls whose native Aero chrome is hard-wired to
  light (fields, combos, buttons, checkboxes, radios, sliders). The dock window
  itself is untouched: it is painted by the dock themes.
- **Verification hooks `--debug-settings` and `--debug-props[=N]`.** Like the
  existing `--debug-tooltip`, they open the Settings window and the properties
  dialog of slot *N* shortly after startup, so the window palette can be checked
  without clicking through the tray menu and the bar.

### Changed

- **The item-properties dialog follows the Settings window.** It was hard-coded
  dark (`#2B313A` surface, `#D8DEE6` labels) while the Settings window was
  always light, so the two dialogs looked like different applications. The
  colours now come from the shared palette, and the shape-gallery cards in the
  Appearance tab use palette keys instead of `SystemColors`, so they repaint on
  a theme switch too.
- **No more truncated labels in the dialogs.** The item-properties and Recycle
  Bin icon dialogs sized their label column to a fixed 130 px, which cut off the
  longer Italian strings ("Dimensione personalizzata (opzionale)", "Argomenti
  riga di comando", "Comportamento al clic"). The column is now `Auto` and the
  window sizes to its content, so the width follows the language; the field
  column keeps `MinWidth=220`/`MaxWidth=300` so a long target path cannot stretch
  the dialog and every item still opens at the same size (653 px in Italian).
- **A click lift now persists.** Leaving the bar with the pointer no longer
  drops it: the dock stays above the other windows until the user clicks
  another window or activates one that covers the bar. `DropLiftIfPointerLeftBar`
  and the hover-lift flag are gone; `_lifted` is the only lift state.
- **The tray icon is the full artwork.** `tools/IconGen` used to redraw the small
  sizes as a simplified picture (centre icon + bar), because thin outlines merge
  into a blob at 16 px; that drawing is what the notification area showed. Every
  size is now an area-filtered resample of the source file, so the tray icon, the
  title bars and the executable all show the same three icons over the bar as the
  artwork itself. The tray resource also grew from 48 px to a 64 px tight crop of
  the opaque bounds, which fills the shell's 16/24 px slot instead of shrinking
  inside it, and the `.ico` gained the 20 px entry the shell asks for in a few
  contexts.

## [0.3.1.0] — Tooltip proximity, glass-bar width-only expansion, centred bar

Refinements to the adaptive background bar and the hover tooltips: tooltips
now sit just beyond the hovered icon instead of beyond the whole dock window,
the Aero Glass and Royal Glass bars expand only along the dock axis, and the
bar is vertically centred on the icons with equal top/bottom padding. Added:
an *About* entry in the tray menu and a gray widget colour. Fixed: the dock
claimed mouse input and z-order over its whole window rect instead of only
over the visible bar, so windows behind it could not be clicked beside the bar.

### Added

- **About entry in the tray menu.** The notification-area menu now ends with a
  separator and an *About* / *Informazioni* item that opens the same version and
  AI-statement dialog as the dock's own context menu. When the dock is hidden
  (auto-hide or Mostra/Nascondi) the dialog opens unowned, so it stays clickable
  instead of inheriting the invisible tool window's z-order.
- **Gray in the widget colour palette.** The *Foreground* / *Background*
  submenus of every widget offer **Gray** (`#868E96`) next to the existing
  colours.
- **The application icon is the DancingDock artwork.** `Assets/DancingDock.ico`
  (16/24/32/48/64/128/256 px) is now the supplied logo, the three icons over the bar,
  and the same image ships as the `AppIcon` resource used by the notification-area
  icon and by the Settings and item-properties title bars; until now the tray drew a
  generated placeholder tile, because no `AppIcon` resource existed. The tray bitmap
  is resampled to the shell's small-icon size (`SM_CXSMICON`) instead of handing over
  the 256 px image, which the shell rescaled with a cheap filter. The framing now
  follows the size: no margin at all up to 32 px (the notification area is 16 px at
  100% scaling and 24 px at 150%, so the artwork has to fill the cell), 2% at 48/64
  and the 5.5% breathing room only at 128/256; the tray and the title bars use the
  tight `Assets/DancingDock-Tray.png` for the same reason. `tools/IconGen`
  regenerates all three files from the source artwork.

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

### Fixed

- **The dock owns only what it draws.** The window is deliberately longer and
  thicker than the bar (it reserves room for the magnified row, the reflection
  and the labels), but every foreground/background decision used the *window*
  rect: `WM_NCHITTEST`, the hover lift, the yield-to-covering-window check and
  the overlap watchdog. A shape that paints a plate therefore swallowed clicks
  over the empty window length beside the bar — in a horizontal dock the
  buttons of a window sitting under that strip (e.g. Task Manager's minimise
  button) could not be reached, while points past the window edge worked.
  `RenderShape` now records the rectangle it actually painted, and
  `GetVisibleBarScreenRect` makes that rectangle the single source of truth for
  the hit-test, the lift, the yield and the overlap checks; the rest band used
  when no plate is painted is narrowed along the dock axis too
  (`GetRestAxisSpan`), and it is the same span `UpdateBarGeometry` draws from,
  so what is drawn and what is owned cannot diverge.
- **The invisible hit surface is clipped to the visible row.** The real gate was
  one level lower: the dock is a layered window, and Windows hit-tests it **per
  pixel** before any message is delivered — a pixel with non-zero alpha swallows
  the mouse whatever `WM_NCHITTEST` would answer. The alpha-1 `HitSurface` was
  stretched over the whole window length, so with the dock in the foreground a
  click beside the bar still landed on it (the window behind could not be
  focused), while the same click worked as soon as the dock had yielded.
  `UpdateHitClip` now clips that surface to the area actually painted — the
  shape rectangle when a plate is drawn, otherwise the row (rest geometry union
  with the current animation frame's slot spans) — and it runs on every layout
  change and every animation frame, so the owned area grows and shrinks with
  the bar. Measured on the running dock (21 items, Floating Icons): the window
  spans x 466..2973, the owned range is now x 926..2518, i.e. exactly the row,
  with ~460 px on each side released to the windows behind.
- **The click lift is deterministic.** "Always visible" + "lift above
  always-on-top" was a coin toss: the area that *received* the click (the hit
  surface, following the magnified row) and the area that *kept* the lift (the
  hover check, still using the rest band) disagreed, so clicking an icon at the
  ends of a magnified row lifted the dock and the very next cursor move undid
  it — "it works only if I move the pointer and try again". `VisibleBarRectDip`
  is now the single source of truth for the visible bar, shared by the clip, the
  hit-test, the hover drop and the yield/overlap checks. On top of that: the
  foreground is watched on a timer while the dock is lifted, so activating
  another window hands the front back even when the pointer never moves; a
  500 ms grace period stops the click's own app activation from undoing the lift
  it just applied; and the lift is released when the pointer leaves the bar also
  when the option is off. Verified on the running dock: click the bar →
  `WS_EX_TOPMOST` set; activate another window → cleared; click the bar again →
  set again.
- **The bar hands the front back when a click lands on another window.** With
  the bar lifted, clicking the app window underneath often did nothing: the dock
  never activates, so the window the user clicked was already the foreground one,
  no foreground change was detected, and the lifted bar stayed in the topmost
  band above the app. The low-level mouse hook already sees every click, so
  `YieldToClickedWindow` now resolves the window under the cursor
  (`WindowFromPoint` plus its top-level root) and, unless that window belongs to
  the dock itself (context menus, tooltips and drag adorners share the process),
  drops the lift. Verified with injected real input, five steps in a row: click
  the app, click the bar, click the app, click the bar, click the app; the
  topmost style followed exactly that sequence every time.
- **Task Manager kept the bar on top of it.** Reproduced against the real
  window: clicking the bar lifted it, clicking Task Manager did not put it back
  in front. Two independent causes, both fixed. Leaving the topmost band with
  `HWND_NOTOPMOST` alone puts the dock at the *top* of the normal band, still
  above the app window it covers, so the bar went on swallowing clicks in its own
  row: `DropLift` now also moves the dock below the windows that overlap the
  visible bar (`EnumWindows` plus the visible-bar rect), and when an explicit
  "insert below this window" is refused, which happens when the target runs
  elevated, it falls back to the bottom of the z-order, which is always
  accepted. And the pointer-leave release relied on the low-level mouse hook,
  while a non-elevated process receives no hook events for input landing on an
  elevated window, so with Task Manager in front that release never ran: while
  lifted the dock now polls `GetCursorPos` and `GetForegroundWindow` on a 120 ms
  timer, plain reads that work across integrity levels. Verified against the real
  Task Manager window, three cycles in a row: click the bar, `WS_EX_TOPMOST` set
  and the bar in front; click Task Manager, style cleared and Task Manager in
  front of the bar in the real z-order, not just in the style bits.
- **Settings: "Lift the bar above always-on-top windows" is only enabled in the
  "Always visible" mode**, with a tooltip saying why elsewhere — the other modes
  already own the topmost band or hide the dock, so the option used to sit there
  silently doing nothing. Its hint text now describes what actually happens (a
  *click* on the bar lifts it, not the pointer passing over it).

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