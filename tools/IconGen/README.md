# IconGen

Regenerates the shipped application icon from the source artwork.

```powershell
dotnet run -c Release -- source.webp `
  ..\..\src\DancingDock\Assets\DancingDock.ico `
  ..\..\src\DancingDock\Assets\DancingDock.png `
  ..\..\src\DancingDock\Assets\DancingDock-Tray.png
```

`source.webp` is the DancingDock artwork (three icons over the bar). The tool decodes
it, crops it to its opaque bounding box, centres it in a square, resamples it with an
area filter and writes:

- `Assets/DancingDock.ico` — 16/24/32/48/64/128/256 px with PNG-compressed entries;
  this is the executable icon (`<ApplicationIcon>` in the project file).
- `Assets/DancingDock.png` — 256 px, framed; the large version of the artwork.
- `Assets/DancingDock-Tray.png` — 48 px, tight; the `AppIcon` resource that the
  notification-area icon (`TrayService`) and the window title bars use.

The framing follows the size, because the shell gives the notification-area icon a
16 px slot at 100% scaling and a 24 px one at 150%: no margin up to 32 px, 2% at
48/64 px, 5.5% at 128/256 px. `TrayService` resamples `AppIcon` to
`GetSystemMetrics(SM_CXSMICON)`; handing `Shell_NotifyIcon` a 256 px HICON instead
makes the shell scale it with a cheap filter and the small icon turns to mush.

The project targets `net10.0-windows10.0.19041.0` so it can use the WinRT image
decoders, which is how WebP gets decoded without external tools. It is deliberately
not part of `DancingDock.slnx`: build and run it on demand.
