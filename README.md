# DancingDock

[![License](https://img.shields.io/badge/License-Apache_2.0-blue.svg)](LICENSE)
![AI Assisted](https://img.shields.io/badge/Development-AI_Assisted-purple)

A native Windows dockbar (dock / launcher bar) with glass 3D theming and Gaussian
icon magnification, inspired by the classic desktop dock concept. Written in C#
with WPF and raw Win32/Shell/DWM interop — no Electron, no web technologies.

**Version:** 0.4.0.0 · **License:** Apache 2.0 · **Platform:** Windows 10/11 (x64, arm64)

## Features

- **Transparent overlay window** — borderless, tool-window style: it never appears
  in the taskbar, never steals focus (Alt+Tab safe), and stays out of your way.
- **Glass 3D theme with dynamic reflections** — icons sit on a glass pedestal with
  edge lighting, soft shadow and a real mirrored reflection that fades with distance.
  The reflection's on/off state, its gap under the icons and its width are dock-wide
  settings shared by every theme, so switching theme never changes the mirror.
- **Continuous wave magnification** — a centralized engine scales icons as a
  smooth function of the cursor distance (raised-cosine, Gaussian or smoothstep
  falloff); the row position is a deterministic function of the scales and a
  fixed anchor, so nothing chases the pointer or jitters. Configurable radius,
  max scale, curves and animation taus.
- **Hover and launch effects** — one dock-wide pair of choices (Settings ▸
  Animations) drives icons and widgets alike: Zoom, Lift, Bounce, Glow, Swing,
  Fade or a halo burst, with the launch effect sized by a 1..10 slider that
  scales the displacement, not the timing.
- **Bar activation** — when another window sits in front of the bar in
  "Always visible" mode, the bar returns to the front on a click (default) or
  already when the pointer moves onto it, depending on Settings ▸ Behaviour.
- **Adaptive background bar** — the translucent bar follows the magnified icons
  frame-by-frame (no ScaleTransform, undistorted corners), with configurable
  padding, fixed/dynamic height and corner radius.
- **High-resolution icons** — shell-native extraction (IShellItemImageFactory,
  SHIL_JUMBO, ≥256 px), .lnk target resolution, lossless PNG cache with a
  regenerate option, and a shortcut-arrow show/hide toggle.
- **Hover tooltips** — a dedicated overlay-safe tooltip service with configurable
  delay, opacity, colours and per-widget live info; toggleable from the tray.
- **6 built-in themes** — Glass 3D, Frosted Glass, Dark Glass, Minimal,
  Aero Glass and Royal Glass. Themes are pure data: create, save, export and
  import custom themes.
- **6 geometric background shapes** — Classic, Capsule, Floating Plate,
  Individual Pods, Chamfered and Floating Icons. Shapes are independent from
  the colour theme (any shape × any theme), generated as parametric vector
  geometry that follows the magnified icons, with per-shape tunable parameters
  and a live preview gallery in Settings.
- **Drag & drop** — drag files, folders and URLs from Explorer onto the dock to
  create items; applications, widgets and separators share one reorderable
  collection, so any element can be dragged between any two others.
- **Context menus & properties** — every element has a right-click menu and a
  properties window (apps/links and widgets), with a full ARGB colour picker,
  custom icons and associated applications for widgets.
- **Running-app detection** — dock items show a running indicator and window count,
  matched by executable path and AppUserModelID (via the Shell property store).
  Clicking a running app activates its window instead of launching a second copy.
- **Auto-hide** — the dock hides itself and reappears when the cursor approaches
  the screen edge, with configurable activation zone and show/hide delays.
  A low-level mouse hook keeps it responsive even while the dock is hidden.
- **Multimonitor & DPI aware** — PerMonitorV2 DPI; the dock can live on any
  monitor, on any of the four edges, with start/center/end alignment.
- **7 widgets** — CPU, RAM, disk, network, digital clock, analog clock and
  recycle bin, each with its own click/right-click behavior.
- **Settings window** — six tabs covering appearance, behavior, dock layout,
  themes, widgets and language, with live preview and reset-to-defaults.
- **Light & dark dialogs** — the *Window theme* option (system / light / dark)
  themes every window, title bar included; the dock itself is painted by its
  own themes and is not affected.
- **Tray icon** — native Shell_NotifyIcon with a right-click menu
  (show/hide, settings, lock, tooltips on/off, restart, exit) and
  double-click to toggle.
- **IT/EN localization** — full Italian and English UI, switchable at runtime
  or following the system language.
- **Atomic JSON configuration** — settings are written tmp → backup → move, so a
  crash can never corrupt your config; a `.bak` copy is kept and used for
  automatic recovery. Export/import supported.
- **Logging** — daily rotating log files (2 MB cap) under the config folder.
- **Single instance** — a named mutex prevents duplicate instances; a `--safe`
  command-line argument resets appearance settings if the dock becomes unusable.
- **Portable mode** — place a `portable.dat` marker (or a `Data` folder) next to
  the executable and everything is stored locally instead of `%APPDATA%`.

## Requirements

- Windows 10 or 11
- [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)
  (only for framework-dependent builds; use `publish.ps1 -SelfContained` for a
  standalone build that needs no runtime)
- No administrator privileges required

## Building from source

```powershell
# Build
dotnet build src\DancingDock\DancingDock.csproj -c Release

# Run the unit tests
dotnet test

# Run the app
dotnet run --project src\DancingDock
```

Or use the publish script (runs tests, then publishes):

```powershell
.\publish.ps1                          # framework-dependent, win-x64
.\publish.ps1 -SelfContained           # standalone build
.\publish.ps1 -Runtime win-arm64       # ARM64 build
```

Output lands in `publish\<Configuration>\<Runtime>\`.

## Usage

- **Add items:** drag files/folders/URLs from Explorer onto the dock, or use the
  dock's right-click menu → *Add item*.
- **Configure an item:** right-click it → *Properties* (name, target, arguments,
  working directory, custom icon, click behavior, hover/launch effects, size,
  run-as-admin).
- **Reorder:** drag items within the dock.
- **Widgets:** right-click the dock → *Add widget*, pick one of the seven.
- **Settings:** tray icon → *Settings*, or right-click the dock → *Settings*.
- **Lock/unlock:** tray menu or dock menu — locking prevents accidental moves.
- **Safe mode:** start with `DancingDock.exe --safe` to reset appearance settings.

## Configuration

Stored in `%APPDATA%\DancingDock\config.json` (or `Data\` next to the executable
in portable mode). The file is plain JSON with a schema version; a `config.json.bak`
backup is maintained automatically. Logs are in `Logs\`, cached icons in `IconCache\`.

## Known limitations

- The dock is a topmost overlay; a few exclusive-fullscreen applications may
  briefly cover it (the dock detects fullscreen and can hide automatically).
- Running-app matching relies on executable paths and AppUserModelIDs; very
  unusual launchers (e.g. some packaged apps with randomized paths) may not be
  matched perfectly.

## Tests

Unit tests cover the pure logic: magnification math, dock geometry, target
classification, configuration save/load/backup/migration/export-import,
localization and the theme library.

```powershell
dotnet test
```

## Release & packaging

Every release ships two win-x64 builds, produced by one script:

```powershell
pwsh -File scripts/release.ps1
```

It runs the tests, publishes both flavours under `dist\`, drops the `.pdb` files
and writes the two archives (the version comes from the project file, so the names
follow automatically):

| Archive | Contents | Requires |
| --- | --- | --- |
| `DancingDock<version>_Windows_x64.zip` | `dist\self-contained\` — the app plus the whole .NET / WPF runtime (~140 MB) | nothing |
| `DancingDock<version>_Windows_x64_no_runtime.zip` | `dist\framework-dependent\` — the app only (~0.8 MB) | .NET Desktop Runtime 10.0 (x64) already installed |

Before running it, bump the version in the three places that carry it:
`src/DancingDock/DancingDock.csproj` (`Version`, `FileVersion`, `AssemblyVersion`),
the version line at the top of this README, and a new section in `CHANGELOG.md` —
and write the release text as `docs/release-notes/<version>.md`, which is the one
file of the release that is versioned. The script copies it to
`dist\release-notes-<version>.md` and prints the matching `gh release create`
command, so publishing the two archives on GitHub is a single copy-paste.
`dist/` is git-ignored; the archives hold the app folder itself, so extracting one
anywhere gives a runnable `DancingDock.exe`.

## AI-Assisted Development

DancingDock was developed with the assistance of Artificial Intelligence (AI).

AI tools were used to support software design, source code generation, debugging, and documentation.

In this project the split was explicit: the specification, design decisions,
feature scope and review were done by the human author, and the AI assistant
(Strata, powered by Claude) generated and refactored code accordingly. All
graphics (icons, themes, widget visuals) are original and generated by the
project's own code — no assets were copied from other applications. Winstep
Nexus served only as a functional reference for what a dockbar should do.

## License

Apache License 2.0 — see [LICENSE](LICENSE).