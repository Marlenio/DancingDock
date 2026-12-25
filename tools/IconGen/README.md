# IconGen

Regenerates the shipped application icon from the source artwork.

```powershell
dotnet run -c Release --project tools\IconGen -- source.png `
  ..\..\src\DancingDock\Assets\DancingDock.ico `
  ..\..\src\DancingDock\Assets\DancingDock.png `
  ..\..\src\DancingDock\Assets\DancingDock-Tray.png
```

`source.png` (kept next to the tool) is the DancingDock artwork: three icons over the
bar. Any format the WinRT
image decoders understand works — PNG, JPEG, GIF, BMP, TIFF and WebP — so the source
file does not have to be a real PNG. The tool decodes it and writes:

- `Assets/DancingDock.ico` — 16/20/24/32/48/64/128/256 px with PNG-compressed
  entries; this is the executable icon (`<ApplicationIcon>` in the project file).
- `Assets/DancingDock.png` — 256 px; the large version of the artwork.
- `Assets/DancingDock-Tray.png` — 64 px, tight; the `AppIcon` resource that the
  notification-area icon (`TrayService`) and the window title bars use.

Every size is an area-filtered resample of the same picture: the tray icon is the
artwork itself, not a simplified redraw of it. The `.ico` and the 256 px PNG keep the
composition (and the internal margins) of the source file. Only the tray resource is
cropped to the opaque bounding box and drawn without margin, so the artwork fills the
small shell slot as much as possible: the notification area is a 16 px slot at 100%
scaling and a 24 px one at 150%. `TrayService` resamples `AppIcon` to
`GetSystemMetrics(SM_CXSMICON)` with a high-quality filter; handing `Shell_NotifyIcon`
a 256 px HICON instead makes the shell scale it with a cheap filter and the small icon
turns to mush.

The project targets `net10.0-windows10.0.19041.0` so it can use the WinRT image
decoders, which is how WebP gets decoded without external tools. It is deliberately
not part of `DancingDock.slnx`: build and run it on demand.
