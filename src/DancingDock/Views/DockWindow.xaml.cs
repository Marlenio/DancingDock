using System.ComponentModel;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using DancingDock.Interop;
using DancingDock.Models;
using DancingDock.Rendering;
using DancingDock.Services;
using DancingDock.Themes;
using DancingDock.ViewModels;
using DancingDock.Widgets;

namespace DancingDock.Views;

/// <summary>
/// The dockbar window: transparent, borderless overlay hosting the icon
/// visuals, the magnification render loop, drag & drop, context menus,
/// auto-hide and tooltips.
/// </summary>
public partial class DockWindow : Window
{
    private readonly MainViewModel _vm;

    private sealed class DockSlot
    {
        public DockItem? Item;
        public FrameworkElement Element = null!;
        public IconVisual? Icon;
        public WidgetVisual? Widget;
        public double BaseSize;
        /// <summary>Unscaled content size and full axis extent, retained for fit-to-screen.</summary>
        public double NaturalSize;
        public double NaturalAxisExtent;
        public double FixedAxisExtent;
        public bool IsScaled = true;
        public bool IsSeparator;
        /// <summary>Engine magnification scale for this slot; the reset baseline for effect animations.</summary>
        public double EngineScale = 1.0;
    }

    private readonly List<DockSlot> _slots = new();
    private bool _isHorizontal = true;

    // Visual trim applied to the bar background's cross padding: the background
    // sits 10px closer to the content band on each cross side (top/bottom for
    // horizontal docks, left/right for vertical ones).
    private const double BarCrossTrim = 10;

    // Magnification state
    private readonly DockAnimationEngine _engine = new();
    private double[] _baseSizes = Array.Empty<double>();
    private double[] _restCentersWin = Array.Empty<double>();
    private bool _pointerActive;
    private double _pointerWin;          // pointer along the dock axis, window coords
    private bool _renderHooked;
    private readonly System.Diagnostics.Stopwatch _renderClock = System.Diagnostics.Stopwatch.StartNew();
    private double _lastFrameSeconds;
    private double _restOrigin;
    private double _restTotal;
    private double _maxTotal;
    private double _axisLength;   // window length along the dock axis (DIP)
    private double _iconScale = 1.0;   // auto fit-to-screen icon shrink factor
    private double _effectiveSpacing;  // spacing after fit-to-screen reduction (DIP)
    private double _thickness;    // window thickness perpendicular (DIP)
    private double _maxBand;      // widest element band (pedestal/widget area) across the dock (DIP)
    private double _reflectionReserve; // mirror space below the widest band, kept inside the window (DIP)
    private bool _finalLayoutApplied;
    private double _lastDiagUpdateSeconds = double.NegativeInfinity;

    // Diagnostics: distinguish rendering-callback rate, algorithm update rate and
    // measurable FPS (callbacks per second over a 1s window), plus geometry stats.
    private int _diagFrames;
    private int _diagUpdates;
    private double _diagWindowStartSeconds;
    private double _measuredFps;
    private double _updateHz;
    private double _endError;

    // Per-icon effect animations
    private sealed class EffectAnim
    {
        public DockSlot Slot = null!;
        public HoverEffect Kind;
        public double StartSeconds;
        public double DurationMs;
        /// <summary>
        /// Amplitude multiplier (Settings ▸ Animations ▸ launch effect size).
        /// 1.0 is the size the effects were always drawn with.
        /// </summary>
        public double Strength = 1.0;
    }
    private readonly List<EffectAnim> _effects = new();

    // Auto-hide
    private bool _autoHideVisible = true;
    // True when the user deliberately hid the dock from the tray menu. The
    // fullscreen timer must not resurrect it in that state (the bar kept
    // reappearing on its own right after being hidden).
    private bool _userHidden;
    private double _pendingShowAt = -1;
    private double _pendingHideAt = -1;
    private bool _menuOpen;

    // Timers
    private DispatcherTimer? _overlapTimer;
    private DispatcherTimer? _fullscreenTimer;
    private DockTooltipService? _tooltipService;

    // Internal drag & drop
    private DockSlot? _dragSlot;
    private Point _dragStartPos;
    private bool _dragging;
    private int _insertionIndex = -1;
    // True while an external drag (Explorer/Desktop) hovers the dock: the wave
    // is held off so the insertion indicator matches the visible geometry.
    private bool _externalDragOver;

    private bool _loaded;
    private SettingsWindow? _settingsWindow;

    public DockWindow(MainViewModel vm)
    {
        _vm = vm;
        InitializeComponent();

        Loaded += OnLoaded;
        SourceInitialized += OnSourceInitialized;
        Closing += OnClosing;
        // The cached hit-test band is only valid for a given window rect + layout;
        // any move/resize invalidates it.
        LocationChanged += (_, _) => InvalidateBandCache();
        SizeChanged += (_, _) => InvalidateBandCache();

        RootGrid.AllowDrop = true;
        RootGrid.DragOver += OnDragOver;
        RootGrid.DragLeave += (_, _) =>
        {
            DropIndicator.Visibility = Visibility.Collapsed;
            _externalDragOver = false;
            EnsureRenderLoop();
        };
        RootGrid.Drop += OnDrop;
        RootGrid.MouseMove += OnRootMouseMove;
        RootGrid.MouseLeave += OnRootMouseLeave;
        RootGrid.MouseRightButtonUp += OnDockContextMenu;

        _tooltipService = new DockTooltipService(_vm);
        _tooltipService.SetAnchor(this);
    }

    // ------------------------------------------------------------------
    // Initialization
    // ------------------------------------------------------------------

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        WindowService.ApplyOverlayStyle(hwnd);
        // The window rect is thicker than the visible bar (inner headroom for
        // magnification, reflection and labels). Those transparent pixels still
        // swallow mouse input on a layered window, so a click "near" the dock but
        // over the covering window never reaches it. Route WM_NCHITTEST outside the
        // visible band to HTTRANSPARENT so the click falls through to the window
        // behind (e.g. Chrome) instead of being eaten by the dock's rect.
        HwndSource.FromHwnd(hwnd)?.AddHook(NcHitTestHook);
        // The lift-on-click decision is made from the OS dispatch itself (see
        // MouseDispatchHook), not from a global hook guessing at coordinates.
        HwndSource.FromHwnd(hwnd)?.AddHook(MouseDispatchHook);
    }

    private const int WM_NCHITTEST = 0x0084;
    private const int HTTRANSPARENT = -1;
    private const int WM_LBUTTONDOWN = 0x0201;
    private const int WM_RBUTTONDOWN = 0x0204;

    /// <summary>
    /// Lifts the dock only when a click is actually dispatched to it. The OS
    /// delivers WM_LBUTTONDOWN/WM_RBUTTONDOWN to the topmost window owning the
    /// point: a click on a covering window (e.g. Chrome) never reaches the dock,
    /// and clicks on the transparent headroom are routed away by
    /// <see cref="NcHitTestHook"/>, so neither can steal focus from it.
    /// </summary>
    private IntPtr MouseDispatchHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_LBUTTONDOWN || msg == WM_RBUTTONDOWN)
            RaiseForReceivedClick();
        return IntPtr.Zero;
    }

    private IntPtr NcHitTestHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_NCHITTEST)
        {
            // lParam packs the screen coordinates: x in the low word, y in the high
            // word, both signed 16-bit.
            int x = unchecked((short)(lParam.ToInt64() & 0xFFFF));
            int y = unchecked((short)((lParam.ToInt64() >> 16) & 0xFFFF));

            if (!IsDockOwnedPixel(x, y))
            {
                handled = true;
                return new IntPtr(HTTRANSPARENT);
            }
        }
        return IntPtr.Zero;
    }

    /// <summary>
    /// True when a screen pixel belongs to the dock for hit-testing purposes. The dock
    /// captures input only where it actually draws something: the rectangle the shape
    /// painted on the current frame when it paints a background plate, otherwise the
    /// visible row (the icons and the gaps between them, following the magnification).
    /// Everything else — the reflection strip of a background-less shape, the inner
    /// headroom and, above all, the window length beside the bar (the window is
    /// sized for the *magnified* row, so it is far longer than the visible bar) —
    /// is click-through, so windows behind the dock (title bars, content) can be
    /// clicked and focused there.
    /// </summary>
    private bool IsDockOwnedPixel(int screenX, int screenY)
    {
        // An empty dock keeps its whole window clickable: the discoverability hint
        // and the drag&drop target live there and there are no elements to test.
        if (_slots.Count == 0) return true;

        // A shape that paints a surface owns exactly the surface it painted on the
        // current frame (padding + content band + mirror/resting strip), so the
        // owned area follows the bar while it grows with magnification and stops
        // dead at its edges.
        if (BarSurface.Visibility == Visibility.Visible)
            return _hasDrawnBar && ToScreenPixels(_drawnBarRect).Contains(screenX, screenY);

        // No plate: the visible row owns its pixels — the icons AND the gaps between
        // them, because the row is the bar (the dock context menu has to stay reachable
        // when the shape paints no background). Everything outside the row stays
        // click-through: the inner headroom, the reflection strip and the empty window
        // length beside the bar, so windows behind the dock can still be grabbed there.
        return GetVisibleBarScreenRect().Contains(screenX, screenY);
    }

    /// <summary>
    /// Opens a context menu for the dock. The dock window is a non-activating
    /// overlay, and a WPF menu only takes mouse input while its owner window is
    /// active, so the overlay flag is lifted for the lifetime of the menu and the
    /// previous foreground window gets the focus back when the menu closes.
    /// </summary>
    private void OpenContextMenu(ContextMenu menu, double x, double y)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        var foreground = WindowService.BeginMenuInput(hwnd);
        Activate();

        // The dock window carries no window palette (the dock themes paint it), so
        // the menu brings its own: one flat surface instead of the system menu's
        // grey gutter over a white panel.
        MenuTheme.Apply(menu);

        menu.PlacementTarget = this;
        menu.Placement = PlacementMode.Relative;
        menu.HorizontalOffset = x;
        menu.VerticalOffset = y;
        _menuOpen = true;
        menu.Closed += (_, _) =>
        {
            _menuOpen = false;
            WindowService.EndMenuInput(hwnd, foreground);
        };
        menu.IsOpen = true;
    }

    private void OnLoaded(object? sender, RoutedEventArgs e)
    {
        _loaded = true;
        BuildVisuals();
        // Position first, commit the layout, then draw the bar so the background is
        // visible immediately on launch (not only after a mouse hover).
        PositionDock();
        UpdateLayout();
        ApplyBarTheme();
        EnsureRenderLoop();
        ApplyDisplayMode();
        StartTimers();

        _vm.ItemsChanged += OnItemsChanged;
        _vm.ThemeChanged += OnThemeChanged;
        _vm.RunningStateChanged += UpdateIndicators;
        _vm.SettingsChanged += OnSettingsChanged;
        _vm.MagnificationPreviewChanged += OnMagnificationPreview;
        _vm.ExitRequested += OnExitRequested;
        _vm.ShowHideRequested += ToggleShowHide;
        _vm.ShowSettingsRequested += OpenSettings;
        _vm.AboutRequested += ShowAbout;
        // The tray icon has no visual tree of its own, so its menu is anchored here.
        _vm.TrayService.ContextMenuRequested += ShowTrayMenu;

        try { _vm.TrayService.Install(); }
        catch (Exception ex) { Logger.Error("Tray icon install failed", ex); }

        _vm.RunningAppService.SetItems(_vm.Items);
        _vm.StartMonitoring();

        if (_vm.Settings.DisplayMode == DisplayMode.AutoHide)
        {
            HideDockInstant();
        }
        SyncCursorHook();

        Logger.Info("Dock window loaded.");
    }

    private bool _cursorHooked;

    /// <summary>
    /// Subscribes to the global cursor stream when a display mode needs it:
    /// auto-hide (reveal at the screen edge) and always-visible (lift the dock
    /// back above whatever window happens to sit on it).
    /// </summary>
    private void SyncCursorHook()
    {
        var mode = _vm.Settings.DisplayMode;
        bool want = mode == DisplayMode.AutoHide || mode == DisplayMode.AlwaysVisible;
        if (want && !_cursorHooked)
        {
            // Install the global low-level hook only while a mode needs it.
            _vm.MouseService.EnsureHook();
            _vm.MouseService.CursorMoved += OnGlobalCursorMoved;
            _vm.MouseService.MouseClicked += OnGlobalMouseClicked;
            _cursorHooked = true;
        }
        else if (!want && _cursorHooked)
        {
            _vm.MouseService.CursorMoved -= OnGlobalCursorMoved;
            _vm.MouseService.MouseClicked -= OnGlobalMouseClicked;
            _cursorHooked = false;
            _vm.MouseService.ReleaseHook();
        }
    }

    private void OnExitRequested() => Dispatcher.BeginInvoke(() => Close());

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        try
        {
            _vm.Save();
        }
        catch
        {
            // Save reports the error; keep the old instance alive rather than
            // closing after a failed persistence operation.
            e.Cancel = true;
            return;
        }

        _vm.ItemsChanged -= OnItemsChanged;
        _vm.ThemeChanged -= OnThemeChanged;
        _vm.RunningStateChanged -= UpdateIndicators;
        _vm.SettingsChanged -= OnSettingsChanged;
        _vm.MagnificationPreviewChanged -= OnMagnificationPreview;
        _vm.ExitRequested -= OnExitRequested;
        _vm.ShowHideRequested -= ToggleShowHide;
        _vm.ShowSettingsRequested -= OpenSettings;
        _vm.AboutRequested -= ShowAbout;
        _vm.TrayService.ContextMenuRequested -= ShowTrayMenu;
        if (_cursorHooked)
        {
            _vm.MouseService.CursorMoved -= OnGlobalCursorMoved;
            _vm.MouseService.MouseClicked -= OnGlobalMouseClicked;
            _cursorHooked = false;
        }
        // Detach the render loop explicitly: CompositionTarget.Rendering is a static
        // event, so a closed window whose handler is still attached stays rooted in
        // memory (whole visual tree leak) and keeps running OnRendering.
        if (_renderHooked)
        {
            CompositionTarget.Rendering -= OnRendering;
            _renderHooked = false;
        }
        _loaded = false;
        _dragSlot = null;
        _dragging = false;
        _overlapTimer?.Stop();
        _fullscreenTimer?.Stop();
        _liftWatch?.Stop();
        _tooltipService?.Hide();
        _tooltipService = null;
        foreach (var slot in _slots) slot.Widget?.StopTimer();
        _slots.Clear();
        _effects.Clear();
        if (Application.Current is App app) app.ShutdownFromDock();
    }

    // ------------------------------------------------------------------
    // Visual construction
    // ------------------------------------------------------------------

    private void BuildVisuals()
    {
        // Stop the outgoing widgets' update timers before dropping them: a
        // DispatcherTimer roots its Tick closure, so a widget removed without
        // StopTimer keeps polling (disk/GPU/recycle bin) and holding its
        // reflection bitmaps forever.
        foreach (var slot in _slots) slot.Widget?.StopTimer();

        IconsCanvas.Children.Clear();
        _slots.Clear();
        _effects.Clear();

        // Resolve the orientation BEFORE building any visual so orientation-dependent
        // elements (e.g. the separator line) use the current edge, not the previous one.
        _isHorizontal = _vm.Settings.Edge == DockEdge.Top || _vm.Settings.Edge == DockEdge.Bottom;

        // The icon size is scaled by the fit-to-screen factor so a dock with many
        // items can shrink to fit the screen and stay centred.
        double iconSize = _vm.Settings.IconSize * _iconScale;
        var theme = _vm.ActiveTheme;

        foreach (var item in _vm.Items)
        {
            DockSlot slot;

            if (item.Kind == DockItemType.Separator)
            {
                // The separator must occupy the SAME cross-axis extent as an app icon so
                // the shared edge-anchoring (CrossAxisOffset) places the line on the icon
                // pedestal instead of below the bar. We reserve the icon's
                // pedestal+reflection+label height and centre the 2px line on the
                // pedestal row (top iconSize band).
                double sepReflection = theme.ReflectionEnabled
                    ? Math.Max(0, iconSize * theme.ReflectionHeightRatio) : 0;
                double sepLabel = theme.LabelsVisible ? theme.LabelFontSize + 6 : 0;
                double sepTotal = iconSize + sepReflection + sepLabel;

                // The line runs across the dock axis: vertical for horizontal docks
                // (top/bottom), horizontal for vertical docks (left/right).
                var line = _isHorizontal
                    ? new Border
                    {
                        Width = 2,
                        Height = iconSize * 0.8,
                        Background = new SolidColorBrush(Color.FromArgb(0x60, 0xFF, 0xFF, 0xFF)),
                        CornerRadius = new CornerRadius(1),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Top,
                        Margin = new Thickness(0, iconSize * 0.1, 0, 0),
                    }
                    : new Border
                    {
                        Width = iconSize * 0.8,
                        Height = 2,
                        Background = new SolidColorBrush(Color.FromArgb(0x60, 0xFF, 0xFF, 0xFF)),
                        CornerRadius = new CornerRadius(1),
                        HorizontalAlignment = HorizontalAlignment.Left,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(iconSize * 0.1, 0, 0, 0),
                    };
                var sepGrid = _isHorizontal
                    ? new Grid { Width = 10, Height = sepTotal }
                    : new Grid { Width = sepTotal, Height = 10 };
                sepGrid.Children.Add(line);

                slot = new DockSlot { Item = item, Element = sepGrid, BaseSize = 10, NaturalSize = 10, IsScaled = false, IsSeparator = true };

                // Separators join the unified drag/reorder machinery and get a
                // context menu so they can be moved and removed like any other item.
                sepGrid.MouseLeftButtonDown += (_, e) => BeginDrag(slot, e);
                sepGrid.MouseMove += OnIconMouseMove;
                sepGrid.MouseLeftButtonUp += OnIconMouseUp;
                sepGrid.MouseRightButtonUp += (_, e) => OnSeparatorContextMenu(slot, e);
            }
            else if (item.Kind == DockItemType.Widget)
            {
                // Every widget keeps the standard icon size so the clock no longer
                // towers over its neighbours (user request). The element reserves
                // reflection/label space below the drawing area; the dock centres each
                // element's drawing band on the bar's cross centre.
                double widgetSize = iconSize;

                // The widget mirrors its own content bounds (not the whole drawing
                // band), so the element box reserves exactly the space its reflection
                // reaches below the band plus the label row.
                double labelHeight = theme.LabelsVisible ? theme.LabelFontSize + 6 : 0;

                var widget = WidgetFactory.Create(item.WidgetKind, item, widgetSize, _vm.IconService);
                if (widget == null) continue;
                widget.ApplyTheme(theme);
                // Per-widget update interval override (spec §12.3): when the item carries
                // its own interval, it wins over the global setting.
                widget.UpdateIntervalMs = item.WidgetUpdateIntervalMs ?? _vm.Settings.WidgetUpdateIntervalMs;
                // While the dock is hidden the timers stay suspended; the
                // ResumeWidgetTimers call on show restarts them.
                if (!_widgetsSuspended) widget.StartTimer();
                widget.MouseLeftButtonUp += (_, _) => OnWidgetClick(widget);
                widget.MouseRightButtonUp += (_, e) => OnWidgetContextMenu(widget, e);
                widget.MouseEnter += (_, _) => ScheduleWidgetTooltip(widget);
                widget.MouseLeave += (_, _) => HideTooltip();
                // Drag & drop reorder (spec §13): widgets share the icon drag machinery.
                widget.MouseLeftButtonDown += (_, e) => OnWidgetMouseDown(widget, e);
                widget.MouseMove += OnIconMouseMove;
                widget.MouseLeftButtonUp += OnIconMouseUp;
                widget.Height = widgetSize + Math.Max(0, widget.GetReflectionExtentBelowBand()) + labelHeight;
                slot = new DockSlot { Item = item, Element = widget, Widget = widget, BaseSize = widgetSize, NaturalSize = _vm.Settings.IconSize, IsScaled = true };
            }
            else
            {
                double size = item.CustomSize ?? iconSize;
                ImageSource? icon = null;
                try { icon = _vm.IconService.GetIcon(item, size); }
                catch (Exception ex) { Logger.Error($"Icon load failed for {item.Name}", ex); }

                var visual = new IconVisual(item, theme, icon, size);
                visual.MouseLeftButtonUp += (_, _) => OnIconClick(visual);
                visual.MouseRightButtonUp += (_, e) => OnItemContextMenu(visual, e);
                visual.MouseEnter += (_, _) => ScheduleTooltip(visual);
                visual.MouseLeave += (_, _) => HideTooltip();
                visual.MouseLeftButtonDown += (_, e) => OnIconMouseDown(visual, e);
                visual.MouseMove += OnIconMouseMove;
                visual.MouseLeftButtonUp += OnIconMouseUp;

                slot = new DockSlot { Item = item, Element = visual, Icon = visual, BaseSize = size, NaturalSize = item.CustomSize ?? _vm.Settings.IconSize, IsScaled = item.CustomSize == null };

                // Async icon refresh (cache may be cold).
                LoadIconAsync(item, visual, size);
            }

            SetNaturalMetrics(slot, theme);

            // Hover effect (Settings ▸ Animazioni): fires once as the pointer enters,
            // on icons and widgets alike.
            slot.Element.MouseEnter += (_, _) => TriggerHoverEffect(slot);

            _slots.Add(slot);
            Canvas.SetZIndex(slot.Element, 0);
            IconsCanvas.Children.Add(slot.Element);
        }

        _engine.Configure(_slots.Count);

        ComputeLayoutMetrics();
        ApplyRestLayout();
        ApplyEdgeAnchoringToVisuals();
        UpdateIndicators();
        UpdateEmptyHint();
    }

    /// <summary>
    /// Applies the edge-anchoring options (scale origin, lift direction,
    /// pedestal/reflection scaling) to every icon visual.
    /// </summary>
    private void ApplyEdgeAnchoringToVisuals()
    {
        var settings = _vm.Settings;
        var origin = ScaleOriginForEdge();
        var lift = settings.EdgeAnchoredGrowth
            ? settings.Edge switch
            {
                DockEdge.Bottom => new Point(0, -1),
                DockEdge.Top => new Point(0, 1),
                DockEdge.Left => new Point(1, 0),
                _ => new Point(-1, 0),
            }
            : new Point(0, -1);

        foreach (var slot in _slots)
        {
            if (slot.Icon != null)
            {
                slot.Icon.SetScaleOrigin(origin);
                slot.Icon.LiftDirection = lift;
                slot.Icon.ScaleBases = settings.ScaleBases;
                slot.Icon.ScaleReflections = settings.ScaleReflections;
                // Shape-level reflection intensity (spec "Forme geometriche" §6).
                slot.Icon.ApplyReflectionIntensity(settings.ShapeParams.ReflectionIntensity);
            }
            else if (slot.Widget != null)
            {
                // Widgets magnify like icons: scale around the same edge-anchored
                // origin so they grow away from the screen edge on mouse-over.
                slot.Widget.SetScaleOrigin(origin);
                // Same lift direction as the icons, so a bounce or lift effect moves
                // the widget away from the edge instead of into it.
                slot.Widget.LiftDirection = lift;
                slot.Widget.ReflectionIntensity = Math.Clamp(settings.ShapeParams.ReflectionIntensity, 0, 1);
            }
        }
    }

    private async void LoadIconAsync(DockItem item, IconVisual visual, double size)
    {
        try
        {
            var icon = await _vm.IconService.GetIconAsync(item, size);
            if (icon != null && visual.Item == item)
                visual.SetIcon(icon);
        }
        catch { /* keep shell-less visual */ }
    }

    /// <summary>Full rest extent along the current dock axis (DIP).</summary>
    private double AxisExtent(DockSlot slot)
    {
        double extent = slot.Icon != null
            ? slot.Icon.GetAxisExtent(_isHorizontal)
            : slot.Widget != null
                ? slot.Widget.GetAxisExtent(_isHorizontal)
                : _isHorizontal ? slot.BaseSize : CrossExtent(slot.Element);
        if (!double.IsFinite(extent) || extent <= 0) extent = slot.BaseSize;
        return Math.Max(0, extent);
    }

    /// <summary>
    /// Keeps the unscaled geometry of each slot. Custom sizes and separators are
    /// fixed during fit-to-screen; for vertical docks the full IconVisual.Height
    /// (including reflection and label rows) is the axis extent.
    /// </summary>
    private void SetNaturalMetrics(DockSlot slot, DockTheme theme)
    {
        if (slot.IsSeparator)
        {
            slot.NaturalAxisExtent = 10;
            slot.FixedAxisExtent = 10;
            return;
        }

        if (_isHorizontal)
        {
            slot.NaturalAxisExtent = slot.NaturalSize;
            slot.FixedAxisExtent = slot.IsScaled ? 0 : slot.NaturalSize;
            return;
        }

        double fixedExtent = (theme.LabelsVisible ? theme.LabelFontSize + 6 : 0)
            + (theme.ReflectionEnabled ? Math.Max(0, theme.ReflectionGap) : 0);
        if (!slot.IsScaled)
        {
            slot.NaturalAxisExtent = Math.Max(slot.BaseSize, AxisExtent(slot));
            slot.FixedAxisExtent = slot.NaturalAxisExtent;
            return;
        }

        double fullExtent = Math.Max(slot.BaseSize, AxisExtent(slot));
        double extra = Math.Max(0, fullExtent - slot.BaseSize);
        double scalableExtra = Math.Max(0, extra - fixedExtent);
        double scale = slot.NaturalSize > 0 ? slot.BaseSize / slot.NaturalSize : 1.0;
        if (!double.IsFinite(scale) || scale <= 0) scale = 1.0;
        slot.NaturalAxisExtent = slot.NaturalSize + scalableExtra / scale + fixedExtent;
        slot.FixedAxisExtent = fixedExtent;
    }

    private void ComputeLayoutMetrics()
    {
        // Band inputs (_maxBand, _thickness, reflection reserve, cross centre) are
        // recomputed here, so the cached hit-test band is stale from now on.
        InvalidateBandCache();
        _isHorizontal = _vm.Settings.Edge == DockEdge.Top || _vm.Settings.Edge == DockEdge.Bottom;

        double spacing = Math.Max(0, _vm.Settings.IconSpacing);
        double maxScale = _vm.Settings.MagnificationEnabled
            ? Math.Max(1.0, _vm.Settings.MagnificationMaxScale) : 1.0;

        _restTotal = 0;
        _maxTotal = 0;
        double contentNoSpacing = 0;
        foreach (var slot in _slots)
        {
            double extent = AxisExtent(slot);
            contentNoSpacing += extent;
            _restTotal += extent;
            _maxTotal += extent * maxScale;
        }
        if (_slots.Count > 0)
        {
            _restTotal += spacing * (_slots.Count - 1);
            _maxTotal += spacing * (_slots.Count - 1);
        }

        double maxIcon = _vm.Settings.MaxIconSize;
        double margin = Math.Max(24, maxIcon * 0.35);
        double reflectionSpace = _vm.ActiveTheme.ReflectionEnabled
            ? maxIcon * _vm.ActiveTheme.ReflectionHeightRatio + Math.Max(0, _vm.ActiveTheme.ReflectionGap)
            : 0;
        double labelSpace = _vm.ActiveTheme.LabelsVisible ? _vm.ActiveTheme.LabelFontSize + 8 : 0;

        double availAxis = GetAvailableAxisLength();

        // Fit-to-screen: shrink spacing first, then scale only the slots whose
        // natural size is actually scalable. Custom sizes and separators stay fixed.
        double restLen = _restTotal + 2 * margin;
        if (_slots.Count > 1 && restLen > availAxis)
        {
            double needed = (availAxis - 2 * margin - contentNoSpacing) / (_slots.Count - 1);
            if (needed < spacing)
            {
                spacing = Math.Max(0, needed);
                _restTotal = contentNoSpacing + spacing * (_slots.Count - 1);
                _maxTotal = 0;
                foreach (var s in _slots) _maxTotal += AxisExtent(s) * maxScale;
                _maxTotal += spacing * (_slots.Count - 1);
                restLen = _restTotal + 2 * margin;
            }
        }
        _effectiveSpacing = spacing;

        // NaturalAxisExtent/FixedAxisExtent retain the unscaled size of every
        // slot. This avoids dividing custom sizes and separators by _iconScale.
        if (_slots.Count > 0)
        {
            double natural = 0, fixedContent = 0;
            foreach (var s in _slots)
            {
                natural += s.NaturalAxisExtent;
                fixedContent += s.FixedAxisExtent;
            }
            double scalable = Math.Max(0, natural - fixedContent);
            double availContent = availAxis - 2 * margin - spacing * (_slots.Count - 1);
            double scale = scalable > 0 ? (availContent - fixedContent) / scalable : 1.0;
            if (!double.IsFinite(scale)) scale = 1.0;
            scale = Math.Clamp(scale, 0.4, 1.0);
            if (Math.Abs(scale - _iconScale) > 0.01)
            {
                _iconScale = scale;
                BuildVisuals(); // rebuild once with the new icon size
                return;
            }
        }

        // Window length: the magnified total so hover growth fits, but clamped to the
        // available axis so the dock never overflows the screen and stays centred.
        _axisLength = Math.Min(Math.Max(_maxTotal, _restTotal) + 2 * margin, availAxis);
        // An empty dock would otherwise collapse to a thin, invisible sliver; keep a
        // minimum footprint so the discoverability hint (and drop target) stays visible.
        if (_slots.Count == 0) _axisLength = Math.Min(availAxis, Math.Max(_axisLength, 320));

        _thickness = maxIcon + 2 * margin + _vm.Settings.LiftAmount + reflectionSpace + labelSpace;

        // Make sure the cross dimension is wide enough for the widest element (e.g.
        // the digital clock) plus padding, so the bar never clips a wide icon.
        double maxCross = 0, maxBand = 0, mirrorReach = 0;
        foreach (var s in _slots)
        {
            double ext = _isHorizontal ? CrossExtent(s.Element) : CrossWidth(s.Element);
            maxCross = Math.Max(maxCross, ext);
            // The band the bar hugs: the icon pedestal / widget drawing area (the top
            // of the element box) for horizontal docks, the full element width for
            // vertical docks.
            double band = s.IsSeparator
                ? _vm.Settings.IconSize
                : (_isHorizontal ? s.BaseSize : ext);
            maxBand = Math.Max(maxBand, band);
            // How far this slot's reflection reaches from the shared band centre:
            // half its own band plus the space it needs below it.
            mirrorReach = Math.Max(mirrorReach, band / 2.0 + ReflectionExtentForSlot(s));
        }
        _maxBand = maxBand;
        // The mirror reflection of every band must stay inside the window: the bar's
        // outer edge is pinned to the screen edge, so without this reserve the
        // tallest element (e.g. the digital clock) has its reflection cut off by the
        // window bounds while shorter elements still show theirs.
        _reflectionReserve = Math.Max(0, mirrorReach - maxBand / 2.0);
        // Resting shapes (Floating Plate, Individual Pods) draw their surface
        // below the band; keep enough room for it inside the window so the
        // surface is not clipped by the window bounds.
        _reflectionReserve = Math.Max(_reflectionReserve, RestingSurfaceReserve());
        if (maxCross > 0) _thickness = Math.Max(_thickness, maxCross + 2 * margin);
        _thickness = Math.Max(_thickness, maxBand + _reflectionReserve + 2 * margin + _vm.Settings.LiftAmount);

        // Rebuild the per-frame engine inputs BEFORE resizing the window. Setting
        // Width/Height can synchronously trigger a render pass (HwndTarget.OnResize
        // -> MediaContext.Resize -> CompositionTarget.Rendering -> ApplyEngineLayout),
        // and that render must never observe _slots and _baseSizes/_restCentersWin in
        // different states: the engine arrays would be sized for the old element count
        // while the layout loop iterates the new one (IndexOutOfRangeException).
        _restOrigin = (_axisLength - _restTotal) / 2.0;
        _baseSizes = new double[_slots.Count];
        _restCentersWin = new double[_slots.Count];
        for (int i = 0; i < _slots.Count; i++)
        {
            _baseSizes[i] = AxisExtent(_slots[i]);
            _restCentersWin[i] = _restOrigin + GetRestCenterRow(i, _effectiveSpacing);
        }

        if (_isHorizontal)
        {
            Width = _axisLength;
            Height = _thickness;
        }
        else
        {
            Width = _thickness;
            Height = _axisLength;
        }

        // Engine parameters from settings. The influence radius is expressed
        // in icon units: radius = MagnificationRadiusItems x average rest
        // center-to-center distance.
        double avgSpacing = Math.Max(1, _vm.Settings.IconSize);
        if (_slots.Count > 1)
        {
            double sum = 0;
            for (int i = 1; i < _slots.Count; i++)
                sum += Math.Abs(_restCentersWin[i] - _restCentersWin[i - 1]);
            avgSpacing = sum / (_slots.Count - 1);
        }
        _engine.MaxScale = maxScale;
        _engine.Radius = Math.Max(20, _vm.Settings.MagnificationRadiusItems * avgSpacing);
        _engine.Curve = _vm.Settings.MagnificationCurve;
        _engine.TrackTau = _vm.Settings.TrackTauMs / 1000.0;
        _engine.ActivateTau = _vm.Settings.ActivateTauMs / 1000.0;
        _engine.DeactivateTau = _vm.Settings.DeactivateTauMs / 1000.0;
        _engine.DynamicRelayout = _vm.Settings.DynamicRelayout;
        _engine.DisplacementBudget = DisplacementBudgetFor(_vm.Settings.HorizontalDisplacementLimit);

        // Fixed anchor (spec section 2): a permanent point independent of the
        // pointer and of the animated geometry. Centered alignment pins the row
        // center; other alignments pin the configured edge.
        switch (_vm.Settings.Alignment)
        {
            case DockAlignment.Start:
                _engine.AnchorCentered = false; _engine.AnchorRight = false;
                _engine.AnchorWin = _restOrigin;
                break;
            case DockAlignment.End:
                _engine.AnchorCentered = false; _engine.AnchorRight = true;
                _engine.AnchorWin = _restOrigin + _restTotal;
                break;
            default:
                _engine.AnchorCentered = true; _engine.AnchorRight = false;
                _engine.AnchorWin = _axisLength / 2.0;
                break;
        }

        UpdateHitSurface();
        RefreshBar();
    }

    private string _lastClipStamp = string.Empty;
    private DateTime _lastClipStampAt;

    /// <summary>
    /// Clips the alpha-1 hit surface to the area the dock actually paints. Windows
    /// hit-tests a layered window per pixel <em>before</em> any message reaches it:
    /// every pixel with non-zero alpha swallows the mouse, whatever WM_NCHITTEST would
    /// answer afterwards. So the surface must be limited not only across the bar
    /// (headroom, reflection, labels) but also ALONG it: the window is sized for the
    /// magnified row and is therefore much longer than the visible bar, and that empty
    /// length belongs to the windows behind the dock. Recomputed whenever the layout
    /// changes and on every animation frame, so the owned area grows and shrinks with
    /// the bar instead of lagging behind it.
    /// </summary>
    private void UpdateHitClip()
    {
        // Null clip: nothing is laid out yet (or the dock is empty, which stays fully
        // clickable so the hint and the drop target remain reachable).
        var dip = VisibleBarRectDip();
        Geometry? clip = dip.HasValue ? new RectangleGeometry(dip.Value) : null;
        HitSurface.Clip = clip;

        // Throttled diagnostic (Debug level): the owned area is otherwise invisible and
        // unverifiable from the outside.
        string stamp = clip == null
            ? "null"
            : $"{clip.Bounds.Left:F1},{clip.Bounds.Top:F1} {clip.Bounds.Width:F1}x{clip.Bounds.Height:F1}";
        if (stamp != _lastClipStamp && (DateTime.UtcNow - _lastClipStampAt).TotalSeconds > 1.0)
        {
            _lastClipStamp = stamp;
            _lastClipStampAt = DateTime.UtcNow;
            var (cs, ce) = GetBarCrossSpan(includeReflection: false);
            Logger.Debug($"Hit clip {stamp} | drawnBar={_hasDrawnBar} {_drawnBarRect} | cross {cs:F1}..{ce:F1} | axisLen {_axisLength:F1} | slots {_slots.Count}");
        }
    }

    /// <summary>
    /// Restricts the invisible hit surface to the visible bar band. The window is
    /// thicker than the bar (inner headroom for magnification, reflection and labels);
    /// if the alpha-1 hit surface covered the whole window rect those transparent areas
    /// would still swallow mouse input, so windows behind the dock (e.g. a title bar just
    /// below it) could not be grabbed. Keeping the surface on the band leaves the rest at
    /// alpha 0, which a layered window passes through per pixel.
    /// Along the dock axis the surface is stretched, and <see cref="UpdateHitClip"/> then
    /// clips it to the visible row: the clip has to follow the magnified icons, so it is
    /// recomputed on every animation frame instead of being baked into the layout.
    /// </summary>
    private void UpdateHitSurface()
    {
        if (_maxBand <= 0)
        {
            HitSurface.HorizontalAlignment = HorizontalAlignment.Stretch;
            HitSurface.VerticalAlignment = VerticalAlignment.Stretch;
            HitSurface.Width = double.NaN;
            HitSurface.Height = double.NaN;
            HitSurface.Margin = new Thickness(0);
            return;
        }

        var (start, end) = GetBarCrossSpan(includeReflection: false);
        double span = Math.Max(1, end - start);
        if (_isHorizontal)
        {
            HitSurface.HorizontalAlignment = HorizontalAlignment.Stretch;
            HitSurface.VerticalAlignment = VerticalAlignment.Top;
            HitSurface.Width = double.NaN;
            HitSurface.Height = span;
            HitSurface.Margin = new Thickness(0, start, 0, 0);
        }
        else
        {
            HitSurface.HorizontalAlignment = HorizontalAlignment.Left;
            HitSurface.VerticalAlignment = VerticalAlignment.Stretch;
            HitSurface.Width = span;
            HitSurface.Height = double.NaN;
            HitSurface.Margin = new Thickness(start, 0, 0, 0);
        }
    }

    /// <summary>Maps the displacement-limit setting to a 0..1 expansion budget.</summary>
    private static double DisplacementBudgetFor(DisplacementLimit limit) => limit switch
    {
        DisplacementLimit.Minimal => 0.35,
        DisplacementLimit.Full => 1.0,
        _ => 0.7,
    };

    /// <summary>Rest center (row coordinates, 0-based) of slot <paramref name="i"/>.</summary>
    private double GetRestCenterRow(int i, double spacing)
    {
        double pos = 0;
        for (int k = 0; k < i; k++) pos += AxisExtent(_slots[k]) + spacing;
        return pos + AxisExtent(_slots[i]) / 2.0;
    }

    /// <summary>Shows a discoverability hint while the dock has no items.</summary>
    private void UpdateEmptyHint()
    {
        EmptyHintText.Text = L.Current.Get("Dock_EmptyHint");
        EmptyHint.Visibility = _vm.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Places every slot at its rest position (no magnification).</summary>
    private void ApplyRestLayout()
    {
        double spacing = _effectiveSpacing;
        double pos = _restOrigin;

        for (int i = 0; i < _slots.Count; i++)
        {
            var slot = _slots[i];
            if (_isHorizontal)
            {
                Canvas.SetLeft(slot.Element, pos);
                Canvas.SetTop(slot.Element, CrossAxisOffset(slot));
            }
            else
            {
                Canvas.SetTop(slot.Element, pos);
                Canvas.SetLeft(slot.Element, CrossAxisOffset(slot));
            }
            pos += AxisExtent(slot) + spacing;
        }

        // The owned (alpha-1) area follows the layout: best effort here, refined by
        // the bar refresh and the render loop once the new positions are arranged.
        UpdateHitClip();
    }

    /// <summary>
    /// Cross-axis offset (perpendicular to the dock edge) that keeps the magnified
    /// icon fully inside the window. Slots are anchored toward the screen edge so the
    /// enlarged icon grows into the headroom reserved by the thickness formula instead
    /// of being clipped by the window bounds.
    /// </summary>
    private double CrossAxisOffset(DockSlot slot)
    {
        // The cross axis is vertical for horizontal docks (use element height) and
        // horizontal for vertical docks (use element width). Using the height for a
        // vertical dock mis-placed the icons away from the screen edge.
        double elementExtent = _isHorizontal
            ? CrossExtent(slot.Element)
            : CrossWidth(slot.Element);
        if (elementExtent <= 0) elementExtent = slot.BaseSize;

        // Concentric band placement: the bar hugs the widest element band (icon
        // pedestal / widget drawing area) with equal padding on both sides, and every
        // element is placed so its own band is centred on the bar's cross centre
        // (see BarCrossCentre, which also reserves the mirror strip on the inner
        // side). A taller/wider element (the digital clock) therefore sits centred in
        // the bar instead of sticking out past it, and the remaining thickness stays
        // as headroom on the inner side for the magnified icon to grow into.
        // Separators draw their line centred on the icon pedestal band, so their
        // placement band is the pedestal (iconSize), not the 10px along-axis size.
        double band = slot.IsSeparator
            ? _vm.Settings.IconSize
            : (_isHorizontal ? slot.BaseSize : elementExtent);
        return BarCrossCentre() - band / 2.0;
    }

    /// <summary>
    /// How far a slot's mirror reflection reaches below its content band (DIP).
    /// Icons mirror their pedestal, so the space follows the band size; widgets
    /// mirror their own content bounds, which can be smaller than the band (the
    /// digital clock's text block) and therefore need less space. Vertical docks
    /// need none: their element box already spans the reflection along the dock axis.
    /// </summary>
    private double ReflectionExtentForSlot(DockSlot slot)
    {
        if (!_isHorizontal || slot.IsSeparator) return 0;
        var theme = _vm.ActiveTheme;
        if (!theme.ReflectionEnabled) return 0;
        if (slot.Widget != null) return slot.Widget.GetReflectionExtentBelowBand();
        return Math.Max(0, slot.BaseSize * theme.ReflectionHeightRatio) + Math.Max(0, theme.ReflectionGap);
    }

    /// <summary>
    /// Space that must stay inside the window below the icon band for the
    /// selected shape's resting surface (Floating Plate, Individual Pods): the
    /// icon-to-surface distance plus the surface height. Returns 0 for shapes
    /// that hug the band instead of resting under it, so their layout is
    /// unchanged.
    /// </summary>
    private double RestingSurfaceReserve()
    {
        var p = _vm.Settings.ShapeParams;
        double surface = _vm.Settings.ActiveShape switch
        {
            DockShape.FloatingPlate => p.BackgroundHeight > 0 ? p.BackgroundHeight : 12,
            DockShape.IndividualPods => p.BackgroundHeight > 0 ? p.BackgroundHeight : 10,
            _ => 0,
        };
        if (surface <= 0) return 0;
        return Math.Max(0, p.IconBaseDistance) + surface;
    }

    /// <summary>
    /// Cross-axis centre of the element bands (the bar's content centre). For an
    /// edge-anchored dock (bottom/right) the bands are shifted inward by the
    /// reflection reserve so the widest band's reflection stays inside the window and
    /// the bar's outer edge remains flush with the screen edge.
    /// </summary>
    private double BarCrossCentre()
    {
        double pad = ResolveBarPadding().CrossStart;
        bool atEnd = _vm.Settings.Edge == DockEdge.Bottom || _vm.Settings.Edge == DockEdge.Right;
        return atEnd
            ? _thickness - pad - _reflectionReserve - _maxBand / 2.0
            : pad + _maxBand / 2.0;
    }

    /// <summary>
    /// Cross-axis span of the visible bar background at rest: the widest element band
    /// plus its padding, extended on the inner side by the reflection reserve so the
    /// glass covers the mirror strip. Clamped to the window bounds.
    /// </summary>
    private (double Start, double End) GetBarCrossSpan(bool includeReflection = true)
    {
        if (_maxBand <= 0) return (0, _thickness);
        double pad = ResolveBarPadding().CrossStart;
        bool atEnd = _vm.Settings.Edge == DockEdge.Bottom || _vm.Settings.Edge == DockEdge.Right;
        double centre = BarCrossCentre();
        double start = centre - _maxBand / 2.0 - pad;
        double end = centre + _maxBand / 2.0 + pad;
        if (includeReflection)
        {
            if (atEnd) start -= _reflectionReserve;
            else end += _reflectionReserve;
        }
        return (Math.Max(0, start), Math.Min(_thickness, end));
    }

    /// <summary>
    /// Scale origin (relative point) for an element on the current dock edge:
    /// magnification grows away from the screen edge.
    /// </summary>
    private Point ScaleOriginForEdge()
    {
        var settings = _vm.Settings;
        if (!settings.EdgeAnchoredGrowth) return new Point(0.5, 0.5);
        return settings.Edge switch
        {
            DockEdge.Bottom => new Point(0.5, 1.0),
            DockEdge.Top => new Point(0.5, 0.0),
            DockEdge.Left => new Point(0.0, 0.5),
            _ => new Point(1.0, 0.5),
        };
    }

    /// <summary>Rest (unscaled) cross-axis extent of a slot element.</summary>
    private static double CrossExtent(FrameworkElement element)
    {
        double h = element.Height;
        if (!double.IsNaN(h) && h > 0) return h;
        h = element.ActualHeight;
        return double.IsNaN(h) ? 0 : h;
    }

    // ------------------------------------------------------------------
    // Positioning
    // ------------------------------------------------------------------

    /// <summary>
    /// Available length (DIP) of the monitor work area along the dock axis: the
    /// width for horizontal docks, the height for vertical ones. Used to shrink the
    /// dock so it fits on screen and can be centred.
    /// </summary>
    private double GetAvailableAxisLength()
    {
        try
        {
            var monitor = _vm.MonitorService.ResolveMonitor(_vm.Settings.MonitorName);
            double scale = monitor.Scale;
            var wa = monitor.WorkArea;
            return _isHorizontal ? wa.Width / scale : wa.Height / scale;
        }
        catch
        {
            return double.MaxValue;
        }
    }

    private void PositionDock()
    {
        try
        {
            var monitor = _vm.MonitorService.ResolveMonitor(_vm.Settings.MonitorName);
            var wa = monitor.WorkArea;
            double scale = monitor.Scale;
            if (!double.IsFinite(scale) || scale <= 0) scale = GetDpi() / 96.0;

            int pxLength = Math.Max(1, (int)Math.Ceiling(_axisLength * scale));
            int pxThick = Math.Max(1, (int)Math.Ceiling(_thickness * scale));
            int maxThick = _isHorizontal ? wa.Height : wa.Width;
            pxThick = Math.Clamp(pxThick, 1, Math.Max(1, maxThick));
            int distance = Math.Clamp(_vm.Settings.EdgeDistance,
                AppSettings.EdgeDistanceMin, AppSettings.EdgeDistanceMax);
            int offset = Math.Clamp(_vm.Settings.Offset, -4000, 4000);

            // ComputeDockRect expects (dockWidth, dockHeight) in window terms. For a
            // horizontal dock the width is the axis length; for a vertical dock the
            // width is the thickness and the height is the axis length. Passing the
            // raw (length, thickness) for both orientations swapped them for vertical
            // docks, mis-placing the window mid-screen and clipping the icons.
            int pxWidth = _isHorizontal ? pxLength : pxThick;
            int pxHeight = _isHorizontal ? pxThick : pxLength;

            var (x, y, w, h) = DockLayoutCalculator.ComputeDockRect(
                pxWidth, pxHeight,
                _vm.Settings.Edge, _vm.Settings.Alignment,
                distance, offset,
                // The work area: where a taskbar is present its height/width is already
                // subtracted, so the value 0 sits just above it (0 + taskbar size). On
                // edges without a taskbar the work area equals the bounds, so 0 is flush.
                monitor.WorkArea);

            var (dx, dy, dw, dh) = DockLayoutCalculator.ToDip(x, y, w, h, scale);
            Left = dx;
            Top = dy;
        }
        catch (Exception ex)
        {
            Logger.Error("PositionDock failed", ex);
        }
    }

    // ------------------------------------------------------------------
    // Magnification render loop
    // ------------------------------------------------------------------

    private void EnsureRenderLoop()
    {
        if (_renderHooked) return;
        _renderHooked = true;
        _finalLayoutApplied = false;
        _lastFrameSeconds = _renderClock.Elapsed.TotalSeconds;
        CompositionTarget.Rendering += OnRendering;
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        if (!_loaded) return;

        double now = _renderClock.Elapsed.TotalSeconds;
        double dt = Math.Max(0, now - _lastFrameSeconds);
        _lastFrameSeconds = now;
        if (dt > 0.1) dt = 0.1; // clamp after suspend/resume

        _diagFrames++;

        var settings = _vm.Settings;
        // The insertion indicator and the drop hit-test use the rest geometry,
        // so the wave is also held off while an external drag hovers the dock
        // (same reason as for the internal drag).
        bool magEnabled = settings.MagnificationEnabled && !_dragging && !_externalDragOver;

        // Advance the centralized animation engine (monotonic dt, exponential
        // smoothing, deterministic anchored layout). Returns false once settled.
        bool animating = _engine.Update(
            dt, _pointerWin, magEnabled && _pointerActive,
            _restCentersWin, _baseSizes, _effectiveSpacing, _axisLength);
        if (animating) _diagUpdates++;

        // Residual repositioning error once the wave has fully faded out.
        if (!animating && _engine.Activation <= 0) _endError = ComputeEndError();

        if (animating || !_finalLayoutApplied || _effects.Count > 0)
        {
            ApplyEngineLayout(settings);
            _finalLayoutApplied = !animating;

            // Adaptive background: follow the animated icon geometry every frame.
            // Without the adaptive bar the clip still has to track the moving icons.
            if (settings.AdaptiveBarEnabled) RefreshBar();
            else UpdateHitClip();
        }

        // Per-icon effect animations.
        EvaluateEffects(now);

        // Diagnostics overlay (throttled to ~4 Hz).
        if (settings.DiagnosticMode) UpdateDiagnostics(now, dt);

        // Stop the loop when everything is idle.
        if (!animating && _effects.Count == 0 && !_dragging)
        {
            CompositionTarget.Rendering -= OnRendering;
            _renderHooked = false;
        }
    }

    /// <summary>Pushes the engine's current scales/centers onto the visuals.</summary>
    private void ApplyEngineLayout(AppSettings settings)
    {
        var scales = _engine.Scales;
        var centers = _engine.Centers;

        // The element scales around its RenderTransformOrigin (set per edge by
        // ScaleOriginForEdge). A point at relative origin `o` along the axis maps to
        // layoutPos + extent*(o + scale*(0.5 - o)) after scaling, so the rendered
        // center only stays put when o = 0.5. Solve for layoutPos so the rendered
        // center lands exactly on the engine's center for any origin.
        var origin = ScaleOriginForEdge();
        double o = _isHorizontal ? origin.X : origin.Y;

        for (int i = 0; i < _slots.Count; i++)
        {
            var slot = _slots[i];
            double scale = i < scales.Count ? scales[i] : 1.0;
            double center = i < centers.Count ? centers[i] : (i < _restCentersWin.Length ? _restCentersWin[i] : 0);

            // Extent along the magnification axis: Width for horizontal docks,
            // Height for vertical docks (Height includes reflection + label rows).
            double axisExtent = AxisExtent(slot);
            double axisPos = center - axisExtent * (o + scale * (0.5 - o));
            if (_isHorizontal)
            {
                Canvas.SetLeft(slot.Element, axisPos);
                Canvas.SetTop(slot.Element, CrossAxisOffset(slot));
            }
            else
            {
                Canvas.SetTop(slot.Element, axisPos);
                Canvas.SetLeft(slot.Element, CrossAxisOffset(slot));
            }

            slot.EngineScale = scale;
            var target = AnimatableOf(slot);
            if (target != null)
            {
                // Reset the common baseline for icons and widgets on every
                // layout pass; active effects are applied afterwards.
                target.CurrentScale = scale;
                target.CurrentLift = 0;
                target.CurrentGlow = 0;
                target.CurrentSwing = 0;
                target.CurrentOpacity = 1;
                if (target is IconVisual iconVisual) iconVisual.CurrentLaunchGlow = 0;
                target.ApplyAnimationState();
            }
        }
    }

    /// <summary>
    /// Refreshes the diagnostic overlay. Distinguishes the rendering-callback
    /// rate, the algorithm update rate and the measurable FPS (callbacks per
    /// second over a 1s window), plus frame/geometry times and the anchor /
    /// center stability readouts required by the spec (section 10).
    /// </summary>
    private void UpdateDiagnostics(double nowSeconds, double dt)
    {
        // Frame time (how long a frame took), EMA + decaying max.
        if (dt > 0)
            _engine.AvgFrameMs = _engine.AvgFrameMs <= 0 ? dt * 1000 : _engine.AvgFrameMs * 0.9 + dt * 1000 * 0.1;
        _engine.MaxFrameMs = Math.Max(_engine.MaxFrameMs * 0.995, dt * 1000);

        // Measurable FPS and algorithm update rate over a 1s window.
        double windowSec = nowSeconds - _diagWindowStartSeconds;
        if (windowSec >= 1.0)
        {
            _measuredFps = _diagFrames / windowSec;
            _updateHz = _diagUpdates / windowSec;
            _diagFrames = 0;
            _diagUpdates = 0;
            _diagWindowStartSeconds = nowSeconds;
        }

        if (nowSeconds - _lastDiagUpdateSeconds < 0.25) return;
        _lastDiagUpdateSeconds = nowSeconds;

        var scales = _engine.Scales;
        var centers = _engine.Centers;
        var sb = new System.Text.StringBuilder();
        sb.Append($"FPS {_measuredFps:F0}  upd {_updateHz:F0}/s  avg {_engine.AvgFrameMs:F1}ms  max {_engine.MaxFrameMs:F1}ms  layout {_engine.LayoutMs:F2}ms\n");
        sb.Append($"ptr phys {_pointerWin:F0}  logical {_engine.LogicalPos:F0}  act {_engine.Activation:F2}\n");

        // Anchor / center stability: the anchor is fixed; the animated center
        // must coincide with the rest center for a centered dock.
        double anchorWin = _engine.AnchorWin;
        double anchorScreen = Left + anchorWin;
        double restCenter = _engine.AnchorCentered ? anchorWin : _restOrigin + _restTotal / 2.0;
        double animCenter = double.IsNaN(_engine.AnimatedCenter) ? restCenter : _engine.AnimatedCenter;
        sb.Append($"anchor {anchorScreen:F0}  restC {restCenter:F0}  animC {animCenter:F0}  dC {(animCenter - restCenter).ToString("+0.0;-0.0;0")}\n");

        string bboxLo = "0", bboxHi = "0";
        if (centers.Count > 0 && _baseSizes.Length > 0)
        {
            bboxLo = (centers[0] - _baseSizes[0] * scales[0] / 2).ToString("F0");
            bboxHi = (centers[^1] + _baseSizes[^1] * scales[^1] / 2).ToString("F0");
        }
        sb.Append($"bbox [{bboxLo}..{bboxHi}]  w {_engine.TotalWidth:F0}  endErr {_endError:F2}\n");

        sb.Append("scales: ");
        for (int i = 0; i < scales.Count && i < 12; i++) sb.Append($"{scales[i]:F2} ");
        sb.Append("\ndisp: ");
        for (int i = 0; i < centers.Count && i < 12 && i < _restCentersWin.Length; i++)
            sb.Append($"{(centers[i] - _restCentersWin[i]).ToString("+0.0;-0.0;0")} ");
        try
        {
            using var proc = System.Diagnostics.Process.GetCurrentProcess();
            sb.Append($"\nmem {proc.WorkingSet64 / 1048576.0:F0}MB");
        }
        catch { }

        DiagText.Text = sb.ToString();
        DiagBorder.Visibility = Visibility.Visible;
    }

    /// <summary>Max residual |center - restCenter| once the wave has faded out.</summary>
    private double ComputeEndError()
    {
        double err = 0;
        var centers = _engine.Centers;
        for (int i = 0; i < centers.Count && i < _restCentersWin.Length; i++)
            err = Math.Max(err, Math.Abs(centers[i] - _restCentersWin[i]));
        return err;
    }



    private void OnRootMouseMove(object sender, MouseEventArgs e)
    {
        // One activation attempt per pointer entry (the flag is cleared when the
        // pointer leaves): the bar may be sitting behind another window, and the
        // user can have chosen to bring it to the front with the mouse-over.
        if (!_hoverRaiseChecked)
        {
            _hoverRaiseChecked = true;
            RaiseForHoverEntry();
        }

        if (!_vm.Settings.MagnificationEnabled) return;
        _pointerActive = true;
        var p = e.GetPosition(this);
        _pointerWin = _isHorizontal ? p.X : p.Y;
        EnsureRenderLoop();
    }

    private void OnRootMouseLeave(object sender, MouseEventArgs e)
    {
        _pointerActive = false;
        _hoverRaiseChecked = false;
        EnsureRenderLoop();
    }

    // Set while the pointer is inside the bar, so hover activation fires once per
    // entry instead of on every mouse move.
    private bool _hoverRaiseChecked;

    // ------------------------------------------------------------------
    // Effects (bounce, glow, swing, fade, lift, zoom)
    // ------------------------------------------------------------------

    private void TriggerEffect(DockSlot slot, HoverEffect kind, double durationMs = 600, double strength = 1.0)
    {
        if (kind == HoverEffect.None || AnimatableOf(slot) == null) return;
        _effects.Add(new EffectAnim
        {
            Slot = slot,
            Kind = kind,
            StartSeconds = _renderClock.Elapsed.TotalSeconds,
            DurationMs = durationMs,
            Strength = strength
        });
        EnsureRenderLoop();
    }

    /// <summary>
    /// The animated face of a slot: its icon or its widget. Both implement
    /// IDockAnimatable, so the hover and launch effects picked in
    /// Settings ▸ Animazioni drive either kind of element.
    /// </summary>
    private static IDockAnimatable? AnimatableOf(DockSlot slot)
        => slot.Icon is IDockAnimatable icon ? icon : slot.Widget;

    /// <summary>
    /// Fires the global hover effect as the pointer enters an icon or a widget
    /// (Settings ▸ Animazioni). It used to be a per-item choice that nothing read.
    /// </summary>
    private void TriggerHoverEffect(DockSlot slot)
    {
        if (slot.IsSeparator) return;
        TriggerEffect(slot, _vm.Settings.DefaultHoverEffect);
    }

    private void EvaluateEffects(double nowSeconds)
    {
        for (int i = _effects.Count - 1; i >= 0; i--)
        {
            var eff = _effects[i];
            var target = AnimatableOf(eff.Slot);
            if (target == null) { _effects.RemoveAt(i); continue; }

            double t = Math.Max(0, nowSeconds - eff.StartSeconds) * 1000.0 / eff.DurationMs;
            if (t >= 1)
            {
                ResetAnimatedState(eff.Slot);
                _effects.RemoveAt(i);
                continue;
            }

            double wave = Math.Sin(t * Math.PI); // 0 → 1 → 0
            double amp = eff.Strength;           // launch effect size picked in Settings

            switch (eff.Kind)
            {
                // Effects assign ABSOLUTE animated values. ApplyEngineLayout resets
                // the baseline before this method whenever effects are active, so
                // values cannot accumulate across frames.
                case HoverEffect.Bounce:
                    target.CurrentLift = Math.Abs(Math.Sin(t * Math.PI * 3)) * 14 * amp * (1 - t);
                    break;
                case HoverEffect.Glow:
                    target.CurrentGlow = Math.Min(1.0, wave * amp);
                    break;
                case HoverEffect.Swing:
                    target.CurrentSwing = Math.Sin(t * Math.PI * 4) * 10 * amp * (1 - t);
                    break;
                case HoverEffect.Fade:
                    target.CurrentOpacity = 1 - Math.Min(0.9, wave * 0.5 * amp);
                    break;
                case HoverEffect.Lift:
                    target.CurrentLift = 10 * amp * wave;
                    break;
                case HoverEffect.Zoom:
                    target.CurrentScale = eff.Slot.EngineScale * (1 + 0.12 * amp * wave);
                    break;
                case HoverEffect.LaunchGlow:
                    // Fast attack, smooth decay halo burst.
                    double env = t < 0.25 ? t / 0.25 : Math.Pow(1.0 - (t - 0.25) / 0.75, 1.6);
                    env = Math.Min(1.0, env * amp);
                    if (target is IconVisual iconVisual)
                        iconVisual.CurrentLaunchGlow = env;
                    else
                        // A widget has no halo layer; the strength drives its glow.
                        target.CurrentGlow = env;
                    break;
            }
            target.ApplyAnimationState();
        }
    }

    private void ResetAnimatedState(DockSlot slot)
    {
        var target = AnimatableOf(slot);
        if (target == null) return;
        target.CurrentScale = slot.EngineScale;
        target.CurrentLift = 0;
        target.CurrentGlow = 0;
        target.CurrentSwing = 0;
        target.CurrentOpacity = 1;
        if (target is IconVisual iconVisual) iconVisual.CurrentLaunchGlow = 0;
        target.ApplyAnimationState();
    }

    // ------------------------------------------------------------------
    // Click handling
    // ------------------------------------------------------------------

    private void OnIconClick(IconVisual visual)
    {
        if (_dragging || visual.Item == null) return;
        if (_vm.Settings.Locked) return;

        HideTooltip();
        _vm.HandleItemClick(visual.Item);

        var slot = _slots.FirstOrDefault(s => s.Icon == visual);
        if (slot != null)
        {
            // The launch effect is a dock-wide choice now (Settings ▸ Animazioni),
            // so icons and widgets behave the same and the bar stays consistent.
            // Its amplitude is the "launch effect size" step picked there.
            double amp = AppSettings.LaunchEffectAmplitude(_vm.Settings.LaunchEffectStrength);
            TriggerEffect(slot, _vm.Settings.DefaultLaunchEffect, 600, amp);
            // Optional colored halo burst, independent of the magnification wave.
            if (_vm.Settings.LaunchGlowEnabled)
                TriggerEffect(slot, HoverEffect.LaunchGlow, _vm.Settings.LaunchGlowMs, amp);
        }
    }

    private void OnWidgetClick(WidgetVisual widget)
    {
        // Suppress the click when it is the tail of a drag-and-drop reorder (spec §13).
        // The drag MouseUp handler runs after this one and resets the flag.
        if (_dragging) return;

        // Widgets take the same launch effect as icons (Settings ▸ Animazioni),
        // including its amplitude step.
        var effectSlot = _slots.FirstOrDefault(s => s.Widget == widget);
        if (effectSlot != null)
            TriggerEffect(effectSlot, _vm.Settings.DefaultLaunchEffect, 600,
                AppSettings.LaunchEffectAmplitude(_vm.Settings.LaunchEffectStrength));

        // Spec §12.4: when the widget is associated with an application, a click
        // launches it (respecting arguments, working directory and the run-as-admin
        // flag). The built-in Recycle Bin behaviour stays as the fallback.
        string appPath = widget.Item.WidgetAppPath?.Trim() ?? string.Empty;
        if (appPath.Length > 0)
        {
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = appPath,
                    Arguments = widget.Item.WidgetAppArguments ?? string.Empty,
                    WorkingDirectory = string.IsNullOrWhiteSpace(widget.Item.WidgetAppWorkingDir)
                        ? null
                        : widget.Item.WidgetAppWorkingDir,
                    UseShellExecute = true,
                    Verb = widget.Item.RunAsAdmin ? "runas" : null,
                    ErrorDialog = false
                };
                System.Diagnostics.Process.Start(psi);
            }
            catch (Exception ex) { Logger.Error($"Launch widget app failed: {appPath}", ex); }
            return;
        }

        if (widget is RecycleBinWidget bin)
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "shell:RecycleBinFolder")
                { UseShellExecute = true });
            }
            catch (Exception ex) { Logger.Error("Open recycle bin failed", ex); }
        }
    }

    private void OnWidgetContextMenu(WidgetVisual widget, MouseButtonEventArgs e)
    {
        var menu = new ContextMenu();
        if (widget is RecycleBinWidget bin && !bin.IsEmpty)
        {
            var empty = new MenuItem { Header = L.Current.Get("Item_EmptyRecycleBin") };
            empty.Click += async (_, _) =>
            {
                if (Confirm(L.Current.Get("Confirm_EmptyRecycleBin")))
                    bin.Empty();
            };
            menu.Items.Add(empty);
        }

        // Recycle Bin widget: let the user supply one icon per state (empty / full).
        // Stored on the item, persisted with the config and applied immediately.
        if (widget is RecycleBinWidget)
        {
            var binIcons = new MenuItem { Header = L.Current.Get("Widget_BinIconMenu") };
            binIcons.Click += (_, _) => Dispatcher.BeginInvoke(new Action(() =>
            {
                // Deferred until the context menu has fully closed: the menu popup
                // holds the mouse capture, and a modal dialog opened on top of it
                // never receives the clicks (same fix as ChangeIconDialog).
                var dlg = new BinIconDialog(widget.Item, _vm) { Owner = this };
                if (dlg.ShowDialog() == true)
                {
                    widget.RefreshAppearance();
                    RefreshBar();
                }
            }), DispatcherPriority.ApplicationIdle);
            menu.Items.Add(binIcons);
        }

        // Disk widget: when more than one disk is available, let the user pick which
        // one to monitor (user request). The choice is stored on the item (WidgetDisk),
        // persisted with the config and applied immediately.
        if (widget is DiskWidget disk)
        {
            var drives = DiskWidget.GetAvailableDrives();
            if (drives.Count > 1)
            {
                var diskMenu = new MenuItem { Header = L.Current.Get("Widget_DiskSelect") };
                string currentDisk = widget.Item.WidgetDisk ?? string.Empty;
                foreach (var drive in drives)
                {
                    var driveItem = new MenuItem
                    {
                        Header = drive,
                        IsChecked = string.Equals(currentDisk, drive, StringComparison.OrdinalIgnoreCase),
                    };
                    driveItem.Click += (_, _) => ApplyWidgetDisk(disk, drive);
                    diskMenu.Items.Add(driveItem);
                }
                menu.Items.Add(diskMenu);
            }
        }

        // GPU widget: when more than one graphics adapter is present, let the user
        // pick which one to monitor (same pattern as the disk menu). The choice is
        // stored on the item (WidgetGpu), persisted with the config and applied
        // immediately.
        if (widget is GpuWidget gpu)
        {
            MenuItem? gpuMenu = null;

            void PopulateGpuMenu(IReadOnlyList<string> gpus)
            {
                if (gpus.Count <= 1)
                {
                    if (gpuMenu != null)
                    {
                        menu.Items.Remove(gpuMenu);
                        gpuMenu = null;
                    }
                    return;
                }

                if (gpuMenu == null)
                {
                    gpuMenu = new MenuItem { Header = L.Current.Get("Widget_GpuSelect") };
                    menu.Items.Add(gpuMenu);
                }

                gpuMenu.Items.Clear();
                string currentGpu = widget.Item.WidgetGpu ?? string.Empty;
                for (int i = 0; i < gpus.Count; i++)
                {
                    string g = gpus[i];
                    var gpuItem = new MenuItem
                    {
                        Header = "GPU " + i,
                        IsChecked = string.Equals(currentGpu, g, StringComparison.OrdinalIgnoreCase),
                    };
                    gpuItem.Click += (_, _) => ApplyWidgetGpu(gpu, g);
                    gpuMenu.Items.Add(gpuItem);
                }
            }

            void UpdateGpuMenu(IReadOnlyList<string> gpus)
            {
                if (!Dispatcher.CheckAccess())
                {
                    Dispatcher.BeginInvoke(new Action(() => UpdateGpuMenu(gpus)));
                    return;
                }
                if (menu.IsOpen) PopulateGpuMenu(gpus);
            }

            var cachedGpus = GpuWidget.GetAvailableGpus(UpdateGpuMenu);
            PopulateGpuMenu(cachedGpus);
            Logger.Info($"GPU widget menu opened: {cachedGpus.Count} cached adapter(s) available.");
        }

        // Properties → Foreground / Background: let the user pick the widget's accent
        // (foreground) color and the background card color. Both choices are stored on
        // the item, persisted with the config and applied immediately by repainting.
        var properties = new MenuItem { Header = L.Current.Get("Item_Properties") };

        var foreground = new MenuItem { Header = L.Current.Get("Widget_Foreground") };
        string currentFg = widget.Item.WidgetColor ?? string.Empty;
        foreach (var (key, value) in WidgetColorPalette)
        {
            var colorItem = new MenuItem
            {
                Header = L.Current.Get(key),
                IsChecked = string.Equals(currentFg, value, StringComparison.OrdinalIgnoreCase),
            };
            colorItem.Click += (_, _) => ApplyWidgetColor(widget, value);
            foreground.Items.Add(colorItem);
        }
        properties.Items.Add(foreground);

        var background = new MenuItem { Header = L.Current.Get("Widget_Background") };
        string currentBg = widget.Item.WidgetBackgroundColor ?? string.Empty;
        foreach (var (key, value) in WidgetColorPalette)
        {
            var colorItem = new MenuItem
            {
                Header = L.Current.Get(key),
                IsChecked = string.Equals(currentBg, value, StringComparison.OrdinalIgnoreCase),
            };
            colorItem.Click += (_, _) => ApplyWidgetBackgroundColor(widget, value);
            background.Items.Add(colorItem);
        }
        properties.Items.Add(background);

        menu.Items.Add(properties);

        // Remove: widgets live in the same item collection as icons, so the
        // shared removal flow (confirm + RemoveItem) applies here too.
        menu.Items.Add(new Separator());
        var remove = new MenuItem { Header = L.Current.Get("Item_Remove") };
        remove.Click += async (_, _) =>
        {
            if (Confirm(string.Format(L.Current.Get("Confirm_RemoveItem"), widget.Item.Name)))
                _vm.RemoveItem(widget.Item);
        };
        menu.Items.Add(remove);

        var widgetPos = e.GetPosition(this);
        OpenContextMenu(menu, widgetPos.X, widgetPos.Y);
        e.Handled = true;
    }

    /// <summary>
    /// Accent color palette offered by the widget Properties → Colors menu, as
    /// (localization key, color value) pairs. An empty value means "use the widget's
    /// default palette". Values are hex strings parsed by ColorConverter.
    /// </summary>
    private static readonly (string Key, string Value)[] WidgetColorPalette =
    {
        ("Widget_ColorDefault", ""),
        ("Widget_ColorRed",     "#FF6B6B"),
        ("Widget_ColorOrange",  "#FFA94D"),
        ("Widget_ColorYellow",  "#FFD43B"),
        ("Widget_ColorGreen",   "#51CF66"),
        ("Widget_ColorCyan",    "#22B8CF"),
        ("Widget_ColorBlue",    "#339AF0"),
        ("Widget_ColorPurple",  "#7950F2"),
        ("Widget_ColorPink",    "#F06595"),
        ("Widget_ColorGray",    "#868E96"),
        ("Widget_ColorBlack",   "#000000"),
        ("Widget_ColorWhite",   "#FFFFFF"),
    };

    /// <summary>Applies a widget accent color, repaints the widget and persists it.</summary>
    private void ApplyWidgetColor(WidgetVisual widget, string color)
    {
        string old = widget.Item.WidgetColor;
        widget.Item.WidgetColor = color;
        try { _vm.Save(); }
        catch
        {
            widget.Item.WidgetColor = old;
            throw;
        }
        widget.InvalidateVisual();
    }

    /// <summary>Applies a widget background color, repaints the widget and persists it.</summary>
    private void ApplyWidgetBackgroundColor(WidgetVisual widget, string color)
    {
        string old = widget.Item.WidgetBackgroundColor;
        widget.Item.WidgetBackgroundColor = color;
        try { _vm.Save(); }
        catch
        {
            widget.Item.WidgetBackgroundColor = old;
            throw;
        }
        widget.InvalidateVisual();
    }

    /// <summary>Selects the disk the Disk widget monitors, repaints and persists it.</summary>
    private void ApplyWidgetDisk(DiskWidget widget, string drive)
    {
        string old = widget.Item.WidgetDisk;
        widget.Item.WidgetDisk = drive;
        try { _vm.Save(); }
        catch
        {
            widget.Item.WidgetDisk = old;
            throw;
        }
        widget.Update();
        widget.InvalidateVisual();
    }

    /// <summary>Selects the GPU the GPU widget monitors, repaints and persists it.</summary>
    private void ApplyWidgetGpu(GpuWidget widget, string gpu)
    {
        string old = widget.Item.WidgetGpu;
        widget.Item.WidgetGpu = gpu;
        try { _vm.Save(); }
        catch
        {
            widget.Item.WidgetGpu = old;
            throw;
        }
        widget.Update();
        widget.InvalidateVisual();
    }

    // ------------------------------------------------------------------
    // Internal drag to reorder
    // ------------------------------------------------------------------

    private void OnIconMouseDown(IconVisual visual, MouseButtonEventArgs e)
    {
        var slot = _slots.FirstOrDefault(s => s.Icon == visual);
        if (slot != null) BeginDrag(slot, e);
    }

    /// <summary>
    /// Starts a drag for a widget slot (spec §13: widgets join the unified
    /// reorderable collection). Shares the icon drag machinery below.
    /// </summary>
    private void OnWidgetMouseDown(WidgetVisual widget, MouseButtonEventArgs e)
    {
        var slot = _slots.FirstOrDefault(s => s.Widget == widget);
        if (slot != null) BeginDrag(slot, e);
    }

    /// <summary>
    /// Common drag start for any slot (icon, widget or separator). Captures the
    /// mouse on the slot element so move/up events keep arriving during the drag.
    /// </summary>
    private void BeginDrag(DockSlot slot, MouseButtonEventArgs e)
    {
        if (_vm.Settings.Locked || e.ChangedButton != MouseButton.Left) return;
        _dragSlot = slot;
        _dragStartPos = e.GetPosition(IconsCanvas);
        _dragging = false;
        slot.Element.CaptureMouse();
        // If capture is stolen (window switch, system dialog, a rebuild detaching the
        // element) MouseUp never runs: end the drag here, otherwise _dragging stays
        // true forever, permanently disabling magnification and the render-loop
        // unsubscribe and leaving the element stuck at ZIndex 100 / faded.
        slot.Element.LostMouseCapture += OnDragLostCapture;
    }

    /// <summary>Cancels an interrupted drag (mouse capture lost before MouseUp).</summary>
    private void OnDragLostCapture(object sender, MouseEventArgs e)
    {
        if (sender is UIElement el) el.LostMouseCapture -= OnDragLostCapture;
        if (_dragSlot == null) return;

        if (_dragging)
        {
            Canvas.SetZIndex(_dragSlot.Element, 0);
            if (_dragSlot.Widget != null) _dragSlot.Widget.RefreshAppearance();
            else if (_dragSlot.Icon != null) _dragSlot.Icon.Opacity = 1;
        }
        _dragSlot = null;
        _dragging = false;
        _insertionIndex = -1;
        DropIndicator.Visibility = Visibility.Collapsed;
        ApplyRestLayout();
        EnsureRenderLoop();
    }

    private void OnIconMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragSlot == null || e.LeftButton != MouseButtonState.Pressed) return;
        var pos = e.GetPosition(IconsCanvas);

        if (!_dragging)
        {
            double delta = _isHorizontal ? pos.X - _dragStartPos.X : pos.Y - _dragStartPos.Y;
            if (Math.Abs(delta) < 6) return;
            _dragging = true;
            Canvas.SetZIndex(_dragSlot.Element, 100);
            _dragSlot.Element.Opacity = 0.85;
        }

        // Move the dragged visual with the pointer.
        if (_isHorizontal) Canvas.SetLeft(_dragSlot.Element, pos.X - AxisExtent(_dragSlot) / 2);
        else Canvas.SetTop(_dragSlot.Element, pos.Y - AxisExtent(_dragSlot) / 2);

        // Compute insertion index.
        _insertionIndex = ComputeInsertionIndex(_isHorizontal ? pos.X : pos.Y);
        ShowDropIndicatorAt(_insertionIndex);
        EnsureRenderLoop();
    }

    private void OnIconMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragSlot == null) return;
        // Unhook the interruption guard BEFORE releasing capture, otherwise the
        // ReleaseMouseCapture call itself fires LostMouseCapture and cancels the
        // completed drag before the drop is processed below.
        _dragSlot.Element.LostMouseCapture -= OnDragLostCapture;
        _dragSlot.Element.ReleaseMouseCapture();

        if (_dragging)
        {
            Canvas.SetZIndex(_dragSlot.Element, 0);
            // Restore the element opacity: widgets carry a user opacity (spec §12.2),
            // icons go back to fully opaque.
            if (_dragSlot.Widget != null) _dragSlot.Widget.RefreshAppearance();
            else if (_dragSlot.Icon != null) _dragSlot.Icon.Opacity = 1;

            if (_insertionIndex >= 0 && _dragSlot.Item != null)
            {
                int target = _insertionIndex;
                int current = _vm.Items.IndexOf(_dragSlot.Item);
                if (target > current) target--; // account for removal shift
                _vm.MoveItem(_dragSlot.Item, target);
            }
        }

        _dragSlot = null;
        _dragging = false;
        _insertionIndex = -1;
        DropIndicator.Visibility = Visibility.Collapsed;
        ApplyRestLayout();
        EnsureRenderLoop();
    }

    private int ComputeInsertionIndex(double axisPos)
    {
        double spacing = _effectiveSpacing;
        double pos = _restOrigin;
        for (int i = 0; i < _slots.Count; i++)
        {
            double center = pos + AxisExtent(_slots[i]) / 2;
            if (axisPos < center) return i;
            pos += AxisExtent(_slots[i]) + spacing;
        }
        return _slots.Count;
    }

    private void ShowDropIndicatorAt(int index)
    {
        double spacing = _effectiveSpacing;
        double pos = _restOrigin;
        for (int i = 0; i < index && i < _slots.Count; i++)
            pos += AxisExtent(_slots[i]) + spacing;

        if (_isHorizontal)
        {
            DropIndicator.Width = 3;
            DropIndicator.Height = _vm.Settings.IconSize;
            Canvas.SetLeft(DropIndicator, pos - spacing / 2);
            Canvas.SetTop(DropIndicator, (_thickness - _vm.Settings.IconSize) / 2);
        }
        else
        {
            DropIndicator.Width = _vm.Settings.IconSize;
            DropIndicator.Height = 3;
            Canvas.SetLeft(DropIndicator, (_thickness - _vm.Settings.IconSize) / 2);
            Canvas.SetTop(DropIndicator, pos - spacing / 2);
        }
        DropIndicator.Visibility = Visibility.Visible;
    }

    // ------------------------------------------------------------------
    // External drag & drop (from Explorer / Desktop)
    // ------------------------------------------------------------------

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (_vm.Settings.Locked) { e.Effects = DragDropEffects.None; return; }

        bool hasFiles = e.Data.GetDataPresent(DataFormats.FileDrop);
        bool hasText = e.Data.GetDataPresent(DataFormats.Text) || e.Data.GetDataPresent(DataFormats.UnicodeText);
        bool hasUri = e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent("UniformResourceLocator");

        if (hasFiles || hasText || hasUri)
        {
            e.Effects = DragDropEffects.Copy;
            if (!_externalDragOver)
            {
                _externalDragOver = true;
                EnsureRenderLoop(); // let the wave settle out of the way
            }
            var p = e.GetPosition(IconsCanvas);
            int index = ComputeInsertionIndex(_isHorizontal ? p.X : p.Y);
            _insertionIndex = index;
            ShowDropIndicatorAt(index);
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        DropIndicator.Visibility = Visibility.Collapsed;
        if (_vm.Settings.Locked) return;

        try
        {
            // 1) Image dropped onto an existing icon → replace icon (with confirmation).
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                var files = (string[])e.Data.GetData(DataFormats.FileDrop)!;
                if (files.Length == 1 && IsImageFile(files[0]))
                {
                    var targetSlot = FindSlotAtDropPoint(e);
                    if (targetSlot?.Icon != null && targetSlot.Item != null)
                    {
                        if (Confirm(string.Format(L.Current.Get("Confirm_ReplaceIcon"), targetSlot.Item.Name, files[0])))
                        {
                            string oldPath = targetSlot.Item.CustomIconPath;
                            targetSlot.Item.CustomIconPath = files[0];
                            _vm.IconService.InvalidateItem(targetSlot.Item);
                            try { _vm.Save(); }
                            catch
                            {
                                targetSlot.Item.CustomIconPath = oldPath;
                                _vm.IconService.InvalidateItem(targetSlot.Item);
                                throw;
                            }
                            var icon = _vm.IconService.GetIcon(targetSlot.Item, targetSlot.BaseSize);
                            if (icon != null) targetSlot.Icon.SetIcon(icon);
                            Logger.Info("Icon replaced for " + targetSlot.Item.Name);
                        }
                        return;
                    }
                }

                // 2) Add dropped files as dock items.
                int insertAt = _insertionIndex >= 0 ? _insertionIndex : _vm.Items.Count;
                foreach (var file in files.Reverse().ToList())
                {
                    var item = _vm.CreateItemFromPath(file);
                    _vm.AddItem(item, Math.Min(insertAt, _vm.Items.Count));
                }
                return;
            }

            // 3) URL / text drop.
            if (e.Data.GetDataPresent("UniformResourceLocator"))
            {
                string url = (string)e.Data.GetData("UniformResourceLocator") ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(url))
                {
                    var item = _vm.CreateItemFromPath(url);
                    int insertAt = _insertionIndex >= 0 ? _insertionIndex : _vm.Items.Count;
                    _vm.AddItem(item, Math.Min(insertAt, _vm.Items.Count));
                }
            }
            else if (e.Data.GetDataPresent(DataFormats.Text))
            {
                string text = ((string)e.Data.GetData(DataFormats.Text)!).Trim();
                if (!string.IsNullOrWhiteSpace(text) && (text.StartsWith("http") || File.Exists(text)))
                {
                    var item = _vm.CreateItemFromPath(text);
                    int insertAt = _insertionIndex >= 0 ? _insertionIndex : _vm.Items.Count;
                    _vm.AddItem(item, Math.Min(insertAt, _vm.Items.Count));
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Error("Drop handling failed", ex);
        }
        finally
        {
            _insertionIndex = -1;
            _externalDragOver = false;
            EnsureRenderLoop();
        }
    }

    private DockSlot? FindSlotAtDropPoint(DragEventArgs e)
    {
        var p = e.GetPosition(IconsCanvas);
        foreach (var slot in _slots)
        {
            if (slot.Icon == null) continue;
            // The icon may be magnified by the engine's RenderTransform at drop
            // time: hit-test the transformed bounds, not the resting size.
            var bounds = new Rect(0, 0, slot.Element.Width, slot.Element.Height);
            var transform = slot.Element.RenderTransform;
            if (transform != null)
            {
                var gt = transform.Value;
                Point min = new(double.MaxValue, double.MaxValue);
                Point max = new(double.MinValue, double.MinValue);
                foreach (var corner in new[]
                {
                    gt.Transform(new Point(bounds.Left, bounds.Top)),
                    gt.Transform(new Point(bounds.Right, bounds.Top)),
                    gt.Transform(new Point(bounds.Left, bounds.Bottom)),
                    gt.Transform(new Point(bounds.Right, bounds.Bottom)),
                })
                {
                    min.X = Math.Min(min.X, corner.X);
                    min.Y = Math.Min(min.Y, corner.Y);
                    max.X = Math.Max(max.X, corner.X);
                    max.Y = Math.Max(max.Y, corner.Y);
                }
                bounds = new Rect(min, max);
            }
            bounds.Offset(Canvas.GetLeft(slot.Element), Canvas.GetTop(slot.Element));
            if (bounds.Contains(p)) return slot;
        }
        return null;
    }

    private static bool IsImageFile(string path)
    {
        string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
        return ext is ".png" or ".ico" or ".jpg" or ".jpeg" or ".bmp" or ".webp" or ".svg";
    }

    // ------------------------------------------------------------------
    // Context menus
    // ------------------------------------------------------------------

    private void OnDockContextMenu(object sender, MouseButtonEventArgs e)
    {
        var menu = new ContextMenu();
        var loc = L.Current;

        void Add(string key, Action action)
        {
            var mi = new MenuItem { Header = loc.Get(key) };
            mi.Click += (_, _) => action();
            menu.Items.Add(mi);
        }

        Add("Menu_AddItem", AddItemDialog);
        Add("Menu_AddApp", AddApplicationDialog);
        Add("Menu_AddFolder", AddFolderDialog);
        Add("Menu_AddUrl", AddUrlDialog);
        Add("Menu_AddSeparator", () => _vm.AddItem(new DockItem { Name = "—", Kind = DockItemType.Separator, Target = "" }));

        // Widgets submenu
        var widgetMenu = new MenuItem { Header = loc.Get("Menu_AddWidget") };
        foreach (WidgetKind kind in Enum.GetValues<WidgetKind>())
        {
            var mi = new MenuItem { Header = loc.Get("Widget_" + kind) };
            mi.Click += (_, _) =>
            {
                var item = new DockItem
                {
                    Name = loc.Get("Widget_" + kind),
                    Kind = DockItemType.Widget,
                    WidgetKind = kind,
                    Target = "widget:" + kind
                };
                _vm.AddItem(item);
            };
            widgetMenu.Items.Add(mi);
        }
        menu.Items.Add(widgetMenu);

        menu.Items.Add(new Separator());

        var lockItem = new MenuItem { Header = _vm.Settings.Locked ? loc.Get("Menu_Unlock") : loc.Get("Menu_Lock") };
        lockItem.Click += (_, _) => _vm.ToggleLock();
        menu.Items.Add(lockItem);

        // Position submenu
        var posMenu = new MenuItem { Header = loc.Get("Menu_Position") };
        foreach (DockEdge edge in Enum.GetValues<DockEdge>())
        {
            var mi = new MenuItem { Header = loc.Get("Edge_" + edge), IsCheckable = true, IsChecked = _vm.Settings.Edge == edge };
            mi.Click += (_, _) =>
            {
                var oldEdge = _vm.Settings.Edge;
                _vm.Settings.Edge = edge;
                try { _vm.Save(); }
                catch
                {
                    _vm.Settings.Edge = oldEdge;
                    OnSettingsChanged();
                    throw;
                }
                OnSettingsChanged();
            };
            posMenu.Items.Add(mi);
        }
        menu.Items.Add(posMenu);

        // Theme submenu
        var themeMenu = new MenuItem { Header = loc.Get("Menu_Theme") };
        foreach (var theme in _vm.GetAllThemes())
        {
            var mi = new MenuItem
            {
                Header = theme.DisplayName,
                IsCheckable = true,
                IsChecked = theme.Name == _vm.Settings.ActiveTheme
            };
            mi.Click += (_, _) => _vm.SetTheme(theme.Name);
            themeMenu.Items.Add(mi);
        }
        menu.Items.Add(themeMenu);

        menu.Items.Add(new Separator());
        Add("Menu_Settings", OpenSettings);
        Add("Menu_About", ShowAbout);
        Add("Menu_Exit", () => _vm.RequestExit());

        var dockPos = e.GetPosition(this);
        OpenContextMenu(menu, dockPos.X, dockPos.Y);
        e.Handled = true;
    }

    /// <summary>
    /// Context menu for a separator slot: duplicate and remove. Separators are
    /// first-class items, so they get the same right-click affordances as icons.
    /// </summary>
    private void OnSeparatorContextMenu(DockSlot slot, MouseButtonEventArgs e)
    {
        if (slot?.Item == null) return;
        var item = slot.Item;
        var menu = new ContextMenu();
        var loc = L.Current;

        var dup = new MenuItem { Header = loc.Get("Item_Duplicate") };
        dup.Click += (_, _) => _vm.DuplicateItem(item);
        menu.Items.Add(dup);

        menu.Items.Add(new Separator());
        var remove = new MenuItem { Header = loc.Get("Item_Remove") };
        remove.Click += async (_, _) =>
        {
            if (Confirm(string.Format(loc.Get("Confirm_RemoveItem"), item.Name)))
                _vm.RemoveItem(item);
        };
        menu.Items.Add(remove);

        var itemPos = e.GetPosition(this);
        OpenContextMenu(menu, itemPos.X, itemPos.Y);
        e.Handled = true;
    }

    private void OnItemContextMenu(IconVisual visual, MouseButtonEventArgs e)
    {
        if (visual.Item == null) return;
        var item = visual.Item;
        _lastContextVisual = visual;
        var menu = new ContextMenu();
        var loc = L.Current;

        void Add(string key, Action action)
        {
            var mi = new MenuItem { Header = loc.Get(key) };
            mi.Click += (_, _) => action();
            menu.Items.Add(mi);
        }

        Add("Item_Open", () => _vm.HandleItemClick(item));
        Add("Item_NewInstance", () => AppLauncher.Launch(item, forceNewInstance: true));
        Add("Item_RunAsAdmin", () =>
        {
            var adminItem = item.Clone();
            adminItem.RunAsAdmin = true;
            AppLauncher.Launch(adminItem);
        });
        Add("Item_OpenLocation", () => AppLauncher.OpenFolder(item));
        // Deferred like ChangeIconDialog: the open context menu holds the mouse
        // capture, and a modal dialog opened on top of it never receives clicks.
        Add("Item_Properties", () => Dispatcher.BeginInvoke(
            new Action(() => OpenProperties(item)), DispatcherPriority.ApplicationIdle));
        // Defer until the context menu has fully closed: while the menu popup is
        // open it holds the mouse capture, and a modal dialog opened on top of it
        // never receives the clicks (it appears but nothing is selectable). Opening
        // it after the menu closed — and with a proper owner — fixes the dialog.
        Add("Item_ChangeIcon", () => Dispatcher.BeginInvoke(
            new Action(ChangeIconDialog), DispatcherPriority.ApplicationIdle));
        Add("Item_ResetIcon", () =>
        {
            string oldPath = item.CustomIconPath;
            item.CustomIconPath = string.Empty;
            _vm.IconService.InvalidateItem(item);
            try { _vm.Save(); }
            catch
            {
                item.CustomIconPath = oldPath;
                _vm.IconService.InvalidateItem(item);
                throw;
            }
            var icon = _vm.IconService.GetIcon(item, visual.BaseSize);
            if (icon != null) visual.SetIcon(icon);
        });
        Add("Item_Duplicate", () => _vm.DuplicateItem(item));

        menu.Items.Add(new Separator());
        var remove = new MenuItem { Header = loc.Get("Item_Remove") };
        remove.Click += async (_, _) =>
        {
            if (Confirm(string.Format(loc.Get("Confirm_RemoveItem"), item.Name)))
                _vm.RemoveItem(item);
        };
        menu.Items.Add(remove);

        var itemPos = e.GetPosition(this);
        OpenContextMenu(menu, itemPos.X, itemPos.Y);
        e.Handled = true;
    }

    // ------------------------------------------------------------------
    // Add dialogs
    // ------------------------------------------------------------------

    private void AddItemDialog()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = L.Current.Get("Dlg_SelectFile"),
            Filter = "All files (*.*)|*.*|Executables (*.exe)|*.exe|Documents (*.doc;*.docx;*.pdf;*.txt)|*.doc;*.docx;*.pdf;*.txt"
        };
        if (dlg.ShowDialog() == true)
            _vm.AddItem(_vm.CreateItemFromPath(dlg.FileName));
    }

    private void AddApplicationDialog()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = L.Current.Get("Dlg_SelectFile"),
            Filter = "Applications (*.exe)|*.exe|All files (*.*)|*.*"
        };
        if (dlg.ShowDialog() == true)
        {
            var item = _vm.CreateItemFromPath(dlg.FileName);
            item.Kind = DockItemType.Application;
            _vm.AddItem(item);
        }
    }

    private void AddFolderDialog()
    {
        // Folder selection via a file dialog trick is not available in pure WPF;
        // use the folder picker from the Windows Forms assembly is not allowed,
        // so we open Explorer-style selection through a simple text input.
        AddPathDialog(DockItemType.Folder, true);
    }

    private void AddUrlDialog()
    {
        AddPathDialog(DockItemType.Url, false);
    }

    private void AddPathDialog(DockItemType kind, bool isFolder)
    {
        var dialog = new InputDialog(L.Current.Get(isFolder ? "Dlg_SelectFolder" : "Dlg_SelectFile"),
            isFolder ? @"C:\Users\" + Environment.UserName : "https://")
        { Owner = this };

        if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.ResultText))
        {
            var item = _vm.CreateItemFromPath(dialog.ResultText.Trim());
            item.Kind = kind;
            _vm.AddItem(item);
        }
    }

    private void ChangeIconDialog()
    {
        var visual = _lastContextVisual;
        if (visual?.Item == null) return;

        // The dock is a non-activating overlay (WS_EX_NOACTIVATE). For the modal file
        // dialog to receive clicks it needs an activatable owner in the foreground, so
        // lift the flag for the duration of the dialog (the same mechanism the context
        // menu uses) and hand the previous foreground window back when it closes.
        var hwnd = new WindowInteropHelper(this).Handle;
        var foreground = WindowService.BeginMenuInput(hwnd);
        Activate();

        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = L.Current.Get("Dlg_SelectIcon"),
            Filter = "Icons & images (*.ico;*.png;*.jpg;*.jpeg;*.bmp;*.webp;*.svg)|*.ico;*.png;*.jpg;*.jpeg;*.bmp;*.webp;*.svg|All files (*.*)|*.*"
        };
        bool? ok = dlg.ShowDialog();

        WindowService.EndMenuInput(hwnd, foreground);

        if (ok == true)
        {
            string oldPath = visual.Item.CustomIconPath;
            visual.Item.CustomIconPath = dlg.FileName;
            _vm.IconService.InvalidateItem(visual.Item);
            try { _vm.Save(); }
            catch
            {
                visual.Item.CustomIconPath = oldPath;
                _vm.IconService.InvalidateItem(visual.Item);
                throw;
            }
            var icon = _vm.IconService.GetIcon(visual.Item, visual.BaseSize);
            if (icon != null) visual.SetIcon(icon);
        }
    }

    private IconVisual? _lastContextVisual;

    // ------------------------------------------------------------------
    // Properties / settings / about
    // ------------------------------------------------------------------

    private void OpenProperties(DockItem item)
    {
        var window = new ItemPropertiesWindow(item, _vm) { Owner = this };
        window.ShowDialog();
        // Refresh icon/label if changed.
        var slot = _slots.FirstOrDefault(s => s.Item == item);
        if (slot?.Icon != null)
        {
            var icon = _vm.IconService.GetIcon(item, slot.BaseSize);
            if (icon != null) slot.Icon.SetIcon(icon);
            slot.Icon.ApplyTheme(_vm.ActiveTheme, icon, slot.BaseSize);
        }
    }

    private void OpenSettings()
    {
        if (_settingsWindow != null)
        {
            if (_settingsWindow.WindowState == WindowState.Minimized)
                _settingsWindow.WindowState = WindowState.Normal;
            _settingsWindow.Activate();
            return;
        }

        var window = new SettingsWindow(_vm) { Owner = this };
        _settingsWindow = window;
        window.Closed += (_, _) => _settingsWindow = null;
        window.Show();
    }

    /// <summary>
    /// Opens the notification-area menu at the cursor. A Shell notification icon has
    /// no visual tree to host a popup, so the menu is anchored to this window and
    /// the cursor position is converted from screen pixels to window-relative DIPs.
    /// </summary>
    private void ShowTrayMenu()
    {
        if (!NativeMethods.GetCursorPos(out var pt)) return;

        Point anchor;
        try
        {
            anchor = PointFromScreen(new Point(pt.x, pt.y));
        }
        catch (Exception ex)
        {
            // Window not rendered (hidden dock): fall back to its own placement.
            Logger.Warn($"Tray menu anchor fallback: {ex.Message}");
            double scale = GetDpi() / 96.0;
            anchor = new Point(pt.x / scale - Left, pt.y / scale - Top);
        }

        OpenContextMenu(_vm.TrayService.BuildContextMenu(), anchor.X, anchor.Y);
    }

    /// <summary>
    /// Debug/verification hook (launched with --debug-settings): opens the
    /// Settings window at startup so the window palette (light/dark) and the
    /// dialogs can be checked without clicking through the tray menu.
    /// </summary>
    public void DebugOpenSettings() => OpenSettings();

    /// <summary>
    /// Debug/verification hook (launched with --debug-traymenu): shows the
    /// notification-area menu at the cursor, so its colours can be checked without
    /// right-clicking the tray icon (Windows often hides it in the overflow flyout).
    /// </summary>
    public void DebugShowTrayMenu() => ShowTrayMenu();

    /// <summary>
    /// Debug/verification hook (launched with --debug-props[=N]): opens the
    /// properties dialog of the item in slot N (default 0) at startup, so the
    /// dialog palette can be checked without a right-click on the bar.
    /// </summary>
    public void DebugOpenItemProperties(int index)
    {
        if (index < 0 || index >= _slots.Count) return;
        var item = _slots[index].Item;
        if (item != null) OpenProperties(item);
    }

    /// <summary>
    /// Debug/verification hook (launched with --debug-effect=&lt;name&gt;): plays one
    /// effect on the first icon, or on the first widget with the "widget:" prefix, so
    /// the animation can be captured without hovering a dock that other windows sit
    /// on top of. The "launch:" prefix (bare "launch" uses the configured effect)
    /// replays the launch effect with the amplitude step from Settings, which is how
    /// the Min / Medium / Max sizes were measured.
    /// </summary>
    public void DebugPlayEffect(string spec)
    {
        bool onWidget = spec.StartsWith("widget:", StringComparison.OrdinalIgnoreCase);
        string rest = onWidget ? spec["widget:".Length..] : spec;

        bool asLaunch = rest.Equals("launch", StringComparison.OrdinalIgnoreCase)
                     || rest.StartsWith("launch:", StringComparison.OrdinalIgnoreCase);
        string name = asLaunch
            ? (rest.Length > "launch:".Length ? rest["launch:".Length..] : string.Empty)
            : rest;

        var slot = onWidget
            ? _slots.FirstOrDefault(s => s.Widget != null)
            : _slots.FirstOrDefault(s => s.Icon != null);
        if (slot == null)
        {
            Logger.Warn($"debug-effect: nessuna {(onWidget ? "icona" : "icona/widget")} disponibile per '{spec}'.");
            return;
        }

        if (!Enum.TryParse<HoverEffect>(name, true, out var effect) || effect == HoverEffect.None)
        {
            if (asLaunch && name.Length == 0) effect = _vm.Settings.DefaultLaunchEffect;
            else { Logger.Warn($"debug-effect: specifica '{spec}' non utilizzabile."); return; }
        }

        double amplitude = asLaunch ? AppSettings.LaunchEffectAmplitude(_vm.Settings.LaunchEffectStrength) : 1.0;
        TriggerEffect(slot, effect, 1400, amplitude);
        var face = AnimatableOf(slot);
        var screenOrigin = slot.Element.PointToScreen(new Point(0, 0));
        Logger.Info(
            $"debug-effect: {effect} su {(onWidget ? "widget" : "icona")} (durata 1400 ms, " +
            $"ampiezza {amplitude:0.00}), slot {_slots.IndexOf(slot)}, tipo {face?.GetType().Name}, " +
            $"elemento {slot.Element.ActualWidth:0}x{slot.Element.ActualHeight:0} a schermo " +
            $"({screenOrigin.X:0},{screenOrigin.Y:0}).");
    }

    private void ShowAbout()
    {
        // The version is read from the running assembly instead of being typed into
        // the localized string: the About dialog can no longer drift from the version
        // stamped in the project file / changelog.
        string version = typeof(DockWindow).Assembly.GetName().Version?.ToString() ?? "0.0.0.0";
        string text = string.Format(L.Current.Get("About_Text"), version)
                    + "\n\n" + L.Current.Get("About_AIStatement");
        string title = L.Current.Get("About");
        // The tray can raise this while the dock is hidden (auto-hide or the
        // Show/Hide tray command): a message box owned by an invisible, non-activating
        // tool window would be unclickable, so fall back to an unowned dialog.
        if (IsVisible)
            MessageBox.Show(this, text, title, MessageBoxButton.OK, MessageBoxImage.Information);
        else
            MessageBox.Show(text, title, MessageBoxButton.OK, MessageBoxImage.Information);
    }

    // ------------------------------------------------------------------
    // Display modes / auto-hide
    // ------------------------------------------------------------------

    private void ApplyDisplayMode()
    {
        // Each mode owns the topmost band, so any click lift is forgotten here.
        _lifted = false;
        _liftWatch?.Stop();
        var mode = _vm.Settings.DisplayMode;
        switch (mode)
        {
            case DisplayMode.AlwaysVisible:
                WindowService.SetTopmost(new WindowInteropHelper(this).Handle, false);
                ShowDockInstant();
                break;
            case DisplayMode.AlwaysOnTop:
                WindowService.SetTopmost(new WindowInteropHelper(this).Handle, true);
                ShowDockInstant();
                break;
            case DisplayMode.AutoHide:
                WindowService.SetTopmost(new WindowInteropHelper(this).Handle, true);
                break;
            case DisplayMode.HideOnOverlap:
                WindowService.SetTopmost(new WindowInteropHelper(this).Handle, true);
                ShowDockInstant();
                break;
        }
    }

    private void StartTimers()
    {
        if (_vm.Settings.DisplayMode == DisplayMode.HideOnOverlap)
        {
            _overlapTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
            _overlapTimer.Tick += (_, _) => CheckOverlap();
            _overlapTimer.Start();
        }

        if (_vm.Settings.HideOnFullscreen)
        {
            _fullscreenTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
            _fullscreenTimer.Tick += (_, _) => CheckFullscreen();
            _fullscreenTimer.Start();
        }
    }

    private void CheckOverlap()
    {
        try
        {
            IntPtr fg = NativeMethods.GetForegroundWindow();
            if (fg == IntPtr.Zero || fg == new WindowInteropHelper(this).Handle) return;
            if (!NativeMethods.GetWindowRect(fg, out var rect)) return;

            // Compare against the visible bar, not the window rect: the window is much
            // longer/thicker than the bar, and a window that only covers the invisible
            // margin must not hide the dock.
            var band = GetVisibleBarScreenRect();
            var dockRect = new NativeMethods.RECT
            {
                Left = (int)Math.Round(band.Left),
                Top = (int)Math.Round(band.Top),
                Right = (int)Math.Round(band.Right),
                Bottom = (int)Math.Round(band.Bottom)
            };

            bool intersects = !(rect.Right < dockRect.Left || rect.Left > dockRect.Right ||
                                rect.Bottom < dockRect.Top || rect.Top > dockRect.Bottom);

            if (intersects && _autoHideVisible) HideDockAnimated();
            else if (!intersects && !_autoHideVisible) ShowDockAnimated();
        }
        catch { /* ignore */ }
    }

    private void CheckFullscreen()
    {
        try
        {
            if (WindowService.IsForegroundFullscreen())
            {
                if (_autoHideVisible && !_userHidden)
                {
                    HideDockAnimated();
                    Logger.Info($"Dock hidden by fullscreen detection (foreground: {DescribeForeground()}).");
                }
            }
            else if (!_autoHideVisible && !_userHidden && _vm.Settings.DisplayMode != DisplayMode.AutoHide)
            {
                ShowDockAnimated();
                Logger.Info($"Dock shown again, no fullscreen window (foreground: {DescribeForeground()}).");
            }
        }
        catch { /* ignore */ }
    }

    /// <summary>Title of the current foreground window, for the hide/show diagnostics.</summary>
    private static string DescribeForeground()
    {
        try
        {
            IntPtr fg = NativeMethods.GetForegroundWindow();
            if (fg == IntPtr.Zero) return "none";
            int len = NativeMethods.GetWindowTextLength(fg);
            var sb = new System.Text.StringBuilder(len + 2);
            NativeMethods.GetWindowText(fg, sb, sb.Capacity);
            string title = sb.ToString().Trim();
            return string.IsNullOrEmpty(title) ? $"hwnd {fg}" : $"\"{title}\"";
        }
        catch { return "?"; }
    }

    private double GetDpi()
    {
        try
        {
            // TransformToDevice maps DIPs to physical pixels; TransformFromDevice
            // is the inverse and would invert every screen/DIP conversion.
            var dpi = VisualTreeHelper.GetDpi(this);
            double scale = dpi.DpiScaleX;
            if (double.IsFinite(scale) && scale > 0) return scale * 96;

            var source = PresentationSource.FromVisual(this);
            double transformScale = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
            return double.IsFinite(transformScale) && transformScale > 0 ? transformScale * 96 : 96;
        }
        catch { return 96; }
    }

    private void OnGlobalCursorMoved(NativeMethods.POINT pt)
    {
        if (_menuOpen) return;

        // The low-level hook runs on the thread that installed it (the UI thread),
        // but the yield/hover checks make Win32 calls (GetForegroundWindow,
        // GetWindowRect) and layout/DPI queries. Keep them OFF the hook path: a
        // slow handler there adds input latency for every application and can get
        // the hook silently dropped by Windows (LowLevelHooksTimeout). Marshal all
        // of it to a normal dispatcher frame.
        Dispatcher.BeginInvoke(() =>
        {
            // Safety net for the click-through margin: pixels clipped out of the hit
            // surface stop delivering mouse input to the dock, so WPF can miss the
            // MouseLeave that would end the hover. If the cursor is outside the window
            // rect the hover is definitively over, and the magnification wave must be
            // allowed to fade out instead of freezing on the last known position.
            if (_pointerActive)
            {
                var (scale, wl, wt) = ScreenOrigin();
                if (!(pt.x >= wl && pt.x < wl + Width * scale && pt.y >= wt && pt.y < wt + Height * scale))
                {
                    _pointerActive = false;
                    // Same reason as OnRootMouseLeave: the next entry must be allowed
                    // to try hover activation again.
                    _hoverRaiseChecked = false;
                    EnsureRenderLoop();
                }
            }

            CheckForegroundYield();
            if (_vm.Settings.DisplayMode == DisplayMode.AutoHide)
                EvaluateAutoHide(pt.x, pt.y);
        });
    }

    /// <summary>
    /// A click anywhere on the screen, from the low-level mouse hook. While the dock is
    /// lifted this is the decisive signal that the user moved on to another window: the
    /// foreground frequently does NOT change (the dock never activates, so the window the
    /// user clicks was already the foreground one), so watching foreground changes alone
    /// never hands the front back and the lifted dock keeps covering the app window.
    /// </summary>
    private void OnGlobalMouseClicked(NativeMethods.POINT pt)
    {
        if (!_lifted || _menuOpen) return;
        // Same rule as the cursor stream: no Win32 work on the hook path.
        Dispatcher.BeginInvoke(() => YieldToClickedWindow(pt));
    }

    private void YieldToClickedWindow(NativeMethods.POINT pt)
    {
        if (!_lifted) return;   // the display mode may have changed while this was queued

        IntPtr hit = NativeMethods.WindowFromPoint(pt);
        if (hit == IntPtr.Zero) return;
        IntPtr root = WindowService.TopLevelRoot(hit);

        IntPtr handle = new WindowInteropHelper(this).Handle;
        if (root == handle) { Logger.Debug("Yield: the click landed on the dock itself."); return; }

        // Our own popups (context menus, tooltips, drag adorners) are separate top-level
        // windows of this process: interacting with them keeps the lift.
        NativeMethods.GetWindowThreadProcessId(root, out uint pid);
        if (pid == (uint)Environment.ProcessId)
        {
            Logger.Debug("Yield: the click landed on one of our own windows.");
            return;
        }

        // Yield below the window that was clicked: the foreground may not have caught up
        // with the click yet when this runs, and a foreground-based target can then pick the
        // wrong window. Caption-less windows (the desktop shell, a fullscreen game) are left
        // to the generic path so the dock is never pushed behind the wallpaper.
        bool hasCaption = (NativeMethods.GetWindowLongPtr(root, NativeMethods.GWL_STYLE).ToInt64()
                           & NativeMethods.WS_CAPTION) != 0;
        Logger.Debug($"Yield: click on hwnd={root} (hit={hit}, pid={pid}, caption={hasCaption}).");
        DropLift(hasCaption ? root : IntPtr.Zero);
        Logger.Info("Dock yielded: the click landed on another window.");
    }

    /// <summary>True while the dock has been lifted above its resting z-order (click lift).</summary>
    private bool _lifted;
    /// <summary>Last foreground window seen by the yield check, to detect foreground changes.</summary>
    private IntPtr _lastFg = IntPtr.Zero;

    /// <summary>
    /// The bar rectangle the dock can actually own, in window DIP coordinates: the
    /// rectangle the background shape painted on the current frame, or — when no shape
    /// is painted — the icon row (rest geometry unioned with the slot spans of the
    /// CURRENT animation frame, plus the bar padding) crossed with the visible band.
    /// Null when nothing is laid out.
    /// This is the single source of truth for the visible area: the hit-surface clip,
    /// the click-through hit-test, the hover lift and the yield/overlap checks all read
    /// it. They used to disagree — the clip followed the magnified row while the hover
    /// check used the rest band — and that made a click on a magnified icon lift the
    /// dock only for the next cursor move to undo the lift, which is exactly the
    /// "sometimes it comes to the front, sometimes it does not" symptom.
    /// </summary>
    private Rect? VisibleBarRectDip()
    {
        // A shape that paints a surface owns exactly the surface it painted.
        if (BarSurface.Visibility == Visibility.Visible)
            return _hasDrawnBar && _drawnBarRect.Width > 0 && _drawnBarRect.Height > 0
                ? _drawnBarRect
                : (Rect?)null;

        if (_maxBand <= 0) return null;

        // Across the axis: the visible band, without the click-through reflection strip.
        var (crossStart, crossEnd) = GetBarCrossSpan(includeReflection: false);
        if (crossEnd <= crossStart) return null;

        // Along the axis: the rest row is always owned; the engine spans add what the
        // icons have grown to on this frame. Before the engine has run its centers are
        // all 0, so it must never be the only source. The spans come from the layout
        // data, never from the arranged visuals: this also runs right after a rebuild,
        // when ActualWidth of the new elements is still 0 and a bounds-based span would
        // collapse onto the first element only.
        double lo = _restOrigin, hi = _restOrigin + _restTotal;
        var scales = _engine.Scales;
        var centers = _engine.Centers;
        if (_slots.Count > 0 && _engine.Activation > 0
            && scales.Count == _slots.Count && centers.Count == _slots.Count)
        {
            for (int i = 0; i < _slots.Count; i++)
            {
                double ext = AxisExtent(_slots[i]);
                var (a, b) = BarGeometryCalculator.AxisSpan(centers[i], ext, scales[i]);
                lo = Math.Min(lo, a);
                hi = Math.Max(hi, b);
            }
        }

        var pad = ResolveBarPadding();
        lo = Math.Max(0, lo - pad.Start);
        hi = Math.Min(_axisLength, hi + pad.End);
        if (hi <= lo) return null;

        return _isHorizontal
            ? new Rect(lo, crossStart, hi - lo, crossEnd - crossStart)
            : new Rect(crossStart, lo, crossEnd - crossStart, hi - lo);
    }

    /// <summary>
    /// <see cref="VisibleBarRectDip"/> in physical screen pixels. Falls back to the
    /// cached rest band while nothing is laid out, so the checks stay sane during
    /// startup.
    /// </summary>
    private Rect GetVisibleBarScreenRect()
    {
        var dip = VisibleBarRectDip();
        return dip.HasValue ? ToScreenPixels(dip.Value) : GetBarBandScreenRect();
    }

    /// <summary>
    /// Rectangle painted by the shape builder in window DIP coordinates, plus the flag
    /// saying whether anything is painted at all. Written by <see cref="RenderShape"/>
    /// on the rest pass and on every animation frame, so it is always exactly what the
    /// user sees on screen.
    /// </summary>
    private bool _hasDrawnBar;
    private Rect _drawnBarRect;

    // Cached hit-test band (physical screen pixels). WM_NCHITTEST fires on every
    // mouse move over the window rect, and computing the band means a DPI query +
    // cross-span math; the result only changes when the window moves/resizes or the
    // layout is rebuilt, so cache it and invalidate on those events.
    private bool _bandCacheValid;
    private Rect _bandCache;

    // Cached window origin + DPI scale (physical pixels): PresentationSource.FromVisual
    // walks the visual tree, so it must not run on every hit-test.
    private bool _screenCacheValid;
    private double _screenScale = 1, _screenLeftPx, _screenTopPx;

    private void InvalidateBandCache()
    {
        _bandCacheValid = false;
        _screenCacheValid = false;
    }

    private (double Scale, double LeftPx, double TopPx) ScreenOrigin()
    {
        if (!_screenCacheValid)
        {
            _screenScale = GetDpi() / 96.0;
            _screenLeftPx = Left * _screenScale;
            _screenTopPx = Top * _screenScale;
            _screenCacheValid = true;
        }
        return (_screenScale, _screenLeftPx, _screenTopPx);
    }

    /// <summary>Converts a rectangle in window DIP coordinates to screen pixels.</summary>
    private Rect ToScreenPixels(Rect dip)
    {
        var (scale, left, top) = ScreenOrigin();
        return new Rect(left + dip.X * scale, top + dip.Y * scale, dip.Width * scale, dip.Height * scale);
    }

    private Rect GetBarBandScreenRect()
    {
        if (!_bandCacheValid)
        {
            _bandCache = ComputeBarBandScreenRect();
            _bandCacheValid = true;
        }
        return _bandCache;
    }

    /// <summary>
    /// Along-axis span of the bar at rest: the icon row plus the bar padding, clamped
    /// to the window. The window itself is sized for the magnified row
    /// (<see cref="_maxTotal"/> plus margins), so without this the hit-test band would
    /// stretch over the empty window length beside the bar and swallow clicks that
    /// belong to the window behind the dock.
    /// </summary>
    private (double Start, double End) GetRestAxisSpan()
    {
        if (_slots.Count == 0) return (0, _axisLength);
        var pad = ResolveBarPadding();
        double start = Math.Max(0, _restOrigin - pad.Start);
        double end = Math.Min(_axisLength, _restOrigin + _restTotal + pad.End);
        return end > start ? (start, end) : (0, _axisLength);
    }

    private Rect ComputeBarBandScreenRect()
    {
        var (scale, leftPx, topPx) = ScreenOrigin();
        double left = leftPx, top = topPx;
        double right = leftPx + Width * scale, bottom = topPx + Height * scale;
        if (_maxBand > 0)
        {
            // Hit-testing follows the visible icon strip on BOTH axes: the reflection
            // strip and the inner headroom are click-through across the bar, and the
            // empty window length beside it is click-through along the bar, so windows
            // behind the dock (e.g. a title bar next to or below it) can still be
            // grabbed and focused. Shapes that paint a surface own their painted
            // rectangle instead (see IsDockOwnedPixel / GetVisibleBarScreenRect).
            var (crossStart, crossEnd) = GetBarCrossSpan(includeReflection: false);
            var (axisStart, axisEnd) = GetRestAxisSpan();
            if (_isHorizontal)
            {
                left = leftPx + axisStart * scale;
                right = leftPx + axisEnd * scale;
                top = topPx + crossStart * scale;
                bottom = topPx + crossEnd * scale;
            }
            else
            {
                top = topPx + axisStart * scale;
                bottom = topPx + axisEnd * scale;
                left = leftPx + crossStart * scale;
                right = leftPx + crossEnd * scale;
            }
        }
        return new Rect(left, top, right - left, bottom - top);
    }

    /// <summary>
    /// In "Always visible" mode the dock is a plain window, so another app can end
    /// up on top of it. The dock lifts itself back to the front (without activating
    /// it) when the user asks for it: by clicking a visible part of the bar, or —
    /// with <see cref="AppSettings.BarActivationMode"/> set to OnHover — by moving
    /// the pointer onto it. A click on a covering window never reaches the dock, so
    /// it can never steal focus from it. If the covering window is itself
    /// always-on-top, the lift goes into the topmost band instead (optional, see
    /// <see cref="AppSettings.LiftAboveTopmost"/>). The lift persists: it is handed
    /// back only when the user clicks another window or activates one that overlaps
    /// the bar, not when the pointer merely leaves it.
    /// </summary>
    private void RaiseForReceivedClick() => RaiseToFront("a click reached the dock");

    private void RaiseToFront(string reason)
    {
        if (_vm.Settings.DisplayMode != DisplayMode.AlwaysVisible) return;
        if (_dragging) return;

        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        // When the user opted into lifting above always-on-top windows, go
        // straight into the topmost band. Deciding via PointCoveredByTopmostWindow
        // is unreliable here: the dock is a layered window and WindowFromPoint sees
        // through its transparent pixels, so the hit-test can report the (non-topmost)
        // window behind instead of the always-on-top window really covering the dock.
        // That flipped the lift into the normal band, leaving the dock stuck underneath
        // the coverer. Lifting topmost unconditionally is the only reliable way to get
        // over whatever is on top; the yield paths (click elsewhere / foreground
        // overlap) hand it back later.
        bool aboveTopmost = _vm.Settings.LiftAboveTopmost;
        WindowService.RaiseToTop(hwnd, aboveTopmost);
        // The lift persists (user request): it is handed back only when the user clicks
        // another window (OnGlobalMouseClicked) or activates a window that overlaps the
        // bar (CheckForegroundYield) — NOT when the pointer merely leaves the bar.
        _lifted = true;
        _liftedAt = DateTime.UtcNow;
        // Anchor the yield check to the foreground at lift time: without this the
        // first cursor move after the lift sees a stale _lastFg (from before the
        // lift) and immediately undoes the lift the click just applied.
        _lastFg = NativeMethods.GetForegroundWindow();
        StartLiftWatch();
        Logger.Info(aboveTopmost
            ? $"Dock lifted above the always-on-top window covering it ({reason})."
            : $"Dock lifted above the window covering it ({reason}).");
    }

    /// <summary>
    /// Hover activation (Settings ▸ Behaviour ▸ "Bring the bar to the front" set to
    /// "On mouse-over"): moving the pointer onto a visible part of a bar that is
    /// currently behind a window raises it, so the user does not have to click it
    /// first. It only fires when something really is in front of the bar: with the
    /// bar already on top, sweeping the mouse across it must not touch the Z-order.
    /// </summary>
    private void RaiseForHoverEntry()
    {
        if (_lifted || _dragging || _menuOpen) return;
        if (_vm.Settings.DisplayMode != DisplayMode.AlwaysVisible) return;
        if (_vm.Settings.BarActivationMode != BarActivationMode.OnHover) return;
        if (!SomethingCoversBar()) return;   // the bar is already the topmost thing there

        RaiseToFront("the pointer entered the bar");
    }

    /// <summary>
    /// True when a window of another application is stacked in front of the bar and
    /// overlaps its visible band. The Z-order walk (top-most window first) stops at
    /// the bar itself, so a window that is merely behind it never counts. Shell
    /// windows (desktop, taskbar, notification overflow), tool windows and our own
    /// popups are ignored: they are always around and would make the bar think it is
    /// covered. The foreground window is deliberately not used here — the window
    /// that visually covers the bar is not necessarily the focused one.
    /// </summary>
    private bool SomethingCoversBar()
    {
        IntPtr handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return false;
        uint ownPid = (uint)Environment.ProcessId;
        bool covered = false;

        NativeMethods.EnumWindowsProc callback = (hwnd, _) =>
        {
            if (hwnd == handle) return false;   // reached the bar: nothing above it covers it
            if (!NativeMethods.IsWindowVisible(hwnd)) return true;
            if (NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid) == ownPid) return true;
            int exStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt32();
            if ((exStyle & NativeMethods.WS_EX_TOOLWINDOW) != 0) return true;   // tooltips and small helpers
            var className = new StringBuilder(64);
            NativeMethods.GetClassName(hwnd, className, className.Capacity);
            if (IsShellWindowClass(className.ToString())) return true;
            if (WindowOverlapsBand(hwnd)) { covered = true; return false; }
            return true;
        };
        NativeMethods.EnumWindows(callback, IntPtr.Zero);
        return covered;
    }

    private static bool IsShellWindowClass(string className) => className switch
    {
        "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"
            or "NotifyIconOverflowWindow" or "TopLevelWindowForOverflowXamlIsland" => true,
        _ => false
    };

    // While the dock is lifted, a timer re-checks what can end the lift: a foreground
    // change. The low-level hooks cannot be the only source: a non-elevated process does
    // not receive hook events for input that lands on an elevated window (Task Manager
    // runs as administrator), so with such a window in front the click path never fires
    // and the lift is never released — the reported "the app does not come back to the
    // front". GetForegroundWindow is a plain read and works across integrity levels, so
    // the timer covers what the hook cannot see. Note that the pointer leaving the bar
    // deliberately does NOT end the lift anymore (user request): once raised by a click,
    // the dock stays in front until the user clicks another window or activates one that
    // overlaps the bar.
    private DispatcherTimer? _liftWatch;

    private void StartLiftWatch()
    {
        _liftWatch ??= CreateLiftWatch();
        if (!_liftWatch.IsEnabled) _liftWatch.Start();
    }

    private DispatcherTimer CreateLiftWatch()
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        timer.Tick += (_, _) => LiftWatchTick();
        return timer;
    }

    private void LiftWatchTick()
    {
        if (!_lifted) { _liftWatch?.Stop(); return; }
        if (_menuOpen) return;   // the pointer is over the menu, not over the bar
        CheckForegroundYield();
    }

    /// <summary>
    /// In "Always visible" mode the dock must yield to a covering app window: once the
    /// user activates a window that overlaps the visible bar, the dock drops its lift and
    /// is placed <em>below</em> that window so the window can take focus even in the
    /// overlapping zone (the user asked for "the bar must step aside"). Without this the
    /// lifted dock sits at the top of the normal band and keeps swallowing clicks there.
    /// Driven both by the global cursor stream and by <see cref="LiftWatchTick"/>, so a
    /// foreground change is noticed even when the pointer never moves.
    /// </summary>
    private void CheckForegroundYield()
    {
        if (_vm.Settings.DisplayMode != DisplayMode.AlwaysVisible) return;
        if (!_lifted) return;

        IntPtr fg = NativeMethods.GetForegroundWindow();
        if (fg == _lastFg) return;   // only react to an actual foreground change
        _lastFg = fg;

        IntPtr handle = new WindowInteropHelper(this).Handle;
        if (fg == IntPtr.Zero || fg == handle) return;

        // A click on the dock can itself change the foreground (launching or raising an
        // app), and that must not undo the lift the very same click applied: without the
        // grace period "click the bar, the bar comes to the front" is a race the user
        // loses half of the time.
        if ((DateTime.UtcNow - _liftedAt).TotalMilliseconds < LiftGraceMs) return;

        if (!WindowOverlapsBand(fg)) return;

        DropLift(below: fg);
        Logger.Info("Dock yielded to the covering foreground window (placed below it).");
    }

    // Moment of the last click lift and how long a foreground change right after it is
    // treated as caused by that click.
    private DateTime _liftedAt;
    private const int LiftGraceMs = 500;

    /// <summary>True if <paramref name="hwnd"/>'s window rect intersects the visible bar.</summary>
    private bool WindowOverlapsBand(IntPtr hwnd)
    {
        if (!NativeMethods.GetWindowRect(hwnd, out var r)) return false;
        var band = GetVisibleBarScreenRect();
        return !(r.Right <= band.Left || r.Left >= band.Right ||
                 r.Bottom <= band.Top || r.Top >= band.Bottom);
    }

    /// <summary>
    /// Drops the click lift. When <paramref name="below"/> is given the dock is placed just
    /// below that window (so it no longer blocks it); otherwise it simply leaves the topmost
    /// band.
    /// </summary>
    private void DropLift(IntPtr below = default)
    {
        _lifted = false;
        _liftWatch?.Stop();
        IntPtr handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;

        // Leaving the topmost band must be explicit: inserting below a non-topmost window
        // does NOT clear WS_EX_TOPMOST, which would leave the dock above every window with
        // nothing left to undo it. HWND_NOTOPMOST alone, on the other hand, puts the dock at
        // the TOP of the normal band — above the window the user has just clicked — so the
        // bar keeps covering the app window and swallows its clicks: that is the reported
        // "the app does not come back to the front".
        WindowService.SetTopmost(handle, false);

        bool covered = AnyWindowOverBar();
        Logger.Debug($"DropLift: target={below} covered={covered} topmostAfter={IsTopmostWindow(handle)}");

        if (below != IntPtr.Zero && below != handle && !IsTopmostWindow(below))
        {
            // Explicit target (the window the user clicked): sit just below it, then verify.
            NativeMethods.SetWindowPos(handle, below, 0, 0, 0, 0, SwpZOrder);
            if (!IsBelow(handle, below))
            {
                // The insertion can be refused: the target belongs to a higher-integrity
                // process (Task Manager runs as administrator) or it vanished in between.
                // Moving to the bottom of the z-order references no other window, so it is
                // always accepted and still hands the front back.
                NativeMethods.SetWindowPos(handle, NativeMethods.HWND_BOTTOM, 0, 0, 0, 0, SwpZOrder);
                Logger.Info("Dock: inserting below the target window failed, moved to the bottom of the z-order instead.");
            }
        }
        else if (covered)
        {
            // No usable single target, but the bar visually covers other windows: go under
            // all of them. Picking one window to sit below is not enough — the bar would
            // still be on top of the app windows underneath it.
            NativeMethods.SetWindowPos(handle, NativeMethods.HWND_BOTTOM, 0, 0, 0, 0, SwpZOrder);
        }
    }

    private const uint SwpZOrder = NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE
        | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOOWNERZORDER;

    /// <summary>
    /// True when <paramref name="hwnd"/> sits below <paramref name="other"/> in the
    /// z-order: walking up the z-order from the window has to reach it.
    /// </summary>
    private static bool IsBelow(IntPtr hwnd, IntPtr other)
    {
        IntPtr cur = hwnd;
        for (int i = 0; i < 500 && cur != IntPtr.Zero; i++)
        {
            cur = NativeMethods.GetWindow(cur, NativeMethods.GW_HWNDPREV);
            if (cur == other) return true;
        }
        return false;
    }

    private static bool IsTopmostWindow(IntPtr hwnd)
    {
        long ex = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        return (ex & NativeMethods.WS_EX_TOPMOST) != 0;
    }

    /// <summary>
    /// True when a window that is not ours, is visible, is not itself always-on-top and
    /// overlaps the visible bar exists: exactly the situation in which the dock, having just
    /// left the topmost band, would still sit on top of something the user can see and click.
    /// Always-on-top windows are skipped because leaving the topmost band already puts the
    /// dock below them. EnumWindows is used because it visits top-level windows in z-order
    /// (GetWindow from HWND_TOP is not usable: it returns NULL).
    /// </summary>
    private bool AnyWindowOverBar()
    {
        IntPtr handle = new WindowInteropHelper(this).Handle;
        uint ownPid = (uint)Environment.ProcessId;
        bool found = false;
        NativeMethods.EnumWindows((IntPtr hWnd, IntPtr _) =>
        {
            if (hWnd == handle) return true;
            if (!NativeMethods.IsWindowVisible(hWnd)) return true;
            // Our own windows (settings, dialogs, tooltips) must not count as
            // "another app stacked above the bar" (same rule as SomethingCoversBar).
            if (NativeMethods.GetWindowThreadProcessId(hWnd, out uint pid) == ownPid) return true;
            if (IsTopmostWindow(hWnd)) return true;
            if (!WindowOverlapsBand(hWnd)) return true;
            found = true;
            return false;
        }, IntPtr.Zero);
        return found;
    }

    private void EvaluateAutoHide(int px, int py)
    {
        // This runs via Dispatcher.BeginInvoke, so the display mode may have changed
        // between queueing and running (e.g. the user switched to "always visible" in
        // the settings window). In any non-auto-hide mode the dock must stay visible,
        // so bail out instead of hiding it on a stale cursor position.
        if (_vm.Settings.DisplayMode != DisplayMode.AutoHide) return;
        try
        {
            double scale = GetDpi() / 96.0;
            var dockRect = new Rect(Left * scale, Top * scale, Width * scale, Height * scale);
            int zone = _vm.Settings.AutoHideActivationZone;
            var cursor = new Point(px, py);

            // Activation zone: within `zone` pixels of the dock's outer edge
            // (the dock sits EdgeDistance px from the screen edge).
            bool nearEdge = _vm.Settings.Edge switch
            {
                DockEdge.Bottom => cursor.Y >= dockRect.Bottom - zone,
                DockEdge.Top => cursor.Y <= dockRect.Top + zone,
                DockEdge.Left => cursor.X <= dockRect.Left + zone,
                DockEdge.Right => cursor.X >= dockRect.Right - zone,
                _ => false
            };

            bool overDock = dockRect.Contains(cursor);
            bool shouldShow = nearEdge || overDock;

            double now = _renderClock.Elapsed.TotalSeconds;
            if (shouldShow)
            {
                _pendingHideAt = -1;
                if (!_autoHideVisible)
                {
                    if (_pendingShowAt < 0) _pendingShowAt = now;
                    if ((now - _pendingShowAt) * 1000 >= _vm.Settings.AutoHideShowDelayMs)
                        ShowDockAnimated();
                }
            }
            else
            {
                _pendingShowAt = -1;
                if (_autoHideVisible && !overDock)
                {
                    if (_pendingHideAt < 0) _pendingHideAt = now;
                    if ((now - _pendingHideAt) * 1000 >= _vm.Settings.AutoHideHideDelayMs)
                        HideDockAnimated();
                }
            }
        }
        catch { /* ignore */ }
    }

    // While the dock is hidden (auto-hide, tray hide, fullscreen) the widget
    // update timers are suspended: Visibility.Hidden does not unload the
    // widgets, so without this they keep polling the system and rebuilding
    // reflection bitmaps for an invisible bar.
    private bool _widgetsSuspended;

    private void SuspendWidgetTimers()
    {
        if (_widgetsSuspended) return;
        _widgetsSuspended = true;
        foreach (var slot in _slots) slot.Widget?.StopTimer();
    }

    private void ResumeWidgetTimers()
    {
        if (!_widgetsSuspended) return;
        _widgetsSuspended = false;
        foreach (var slot in _slots) slot.Widget?.StartTimer();
    }

    private void ShowDockInstant()
    {
        _autoHideVisible = true;
        _userHidden = false; // a display-mode change always brings the dock back
        ResumeWidgetTimers();
        // A previous auto-hide may have left a completed opacity animation holding
        // the window at 0 (FillBehavior.HoldEnd outranks a local value), so clear it
        // before setting Opacity, otherwise the dock stays invisible after a mode
        // switch out of auto-hide.
        BeginAnimation(OpacityProperty, null);
        Opacity = 1;
        Visibility = Visibility.Visible;
        PositionDock();
    }

    private void HideDockInstant()
    {
        _autoHideVisible = false;
        SuspendWidgetTimers();
        Visibility = Visibility.Hidden;
        Opacity = 0;
    }

    private void ShowDockAnimated()
    {
        if (_autoHideVisible) return;
        _autoHideVisible = true;
        ResumeWidgetTimers();
        Visibility = Visibility.Visible;
        PositionDock();

        if (_vm.Settings.AnimateAutoHide)
        {
            var anim = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180))
            { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            BeginAnimation(OpacityProperty, anim);
        }
        else
        {
            // Same hazard as ShowDockInstant: a completed hide animation may still be
            // holding Opacity at 0, which outranks this local value. Clear it first.
            BeginAnimation(OpacityProperty, null);
            Opacity = 1;
        }
    }

    private void HideDockAnimated()
    {
        if (!_autoHideVisible) return;
        _autoHideVisible = false;
        SuspendWidgetTimers();

        if (_vm.Settings.AnimateAutoHide)
        {
            var anim = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(180))
            { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
            anim.Completed += (_, _) => { if (!_autoHideVisible) Visibility = Visibility.Hidden; };
            BeginAnimation(OpacityProperty, anim);
        }
        else
        {
            Visibility = Visibility.Hidden;
            Opacity = 0;
        }
    }

    private void ToggleShowHide()
    {
        if (_autoHideVisible) { _userHidden = true; HideDockAnimated(); }
        else { _userHidden = false; ShowDockAnimated(); }
    }

    // ------------------------------------------------------------------
    // Tooltips (delegated to DockTooltipService)
    // ------------------------------------------------------------------

    /// <summary>Animated center of an app icon in dock-window coordinates.</summary>
    private double CenterForVisual(IconVisual visual)
    {
        int idx = _slots.FindIndex(s => s.Icon == visual);
        return idx >= 0 && idx < _engine.Centers.Count ? _engine.Centers[idx] : 0;
    }

    /// <summary>Animated center of a widget in dock-window coordinates.</summary>
    private double CenterForWidget(WidgetVisual widget)
    {
        int idx = _slots.FindIndex(s => s.Widget == widget);
        return idx >= 0 && idx < _engine.Centers.Count ? _engine.Centers[idx] : 0;
    }

    /// <summary>Rendered center on the cross axis, including the current scale.</summary>
    private double CrossCenterForSlot(DockSlot slot)
    {
        int idx = _slots.IndexOf(slot);
        double scale = idx >= 0 && idx < _engine.Scales.Count ? _engine.Scales[idx] : 1.0;
        var origin = ScaleOriginForEdge();
        double o = _isHorizontal ? origin.Y : origin.X;
        double fullCross = _isHorizontal ? CrossExtent(slot.Element) : CrossWidth(slot.Element);
        if (fullCross <= 0) fullCross = slot.BaseSize;
        return CrossAxisOffset(slot) + fullCross * (o + scale * (0.5 - o));
    }

    private (Func<double> CenterX, Func<double> CenterY) TooltipCenters(
        DockSlot? slot, Func<double> axisCenter)
    {
        if (_isHorizontal)
            return (() => axisCenter(), () => slot != null ? CrossCenterForSlot(slot) : Height / 2.0);
        return (() => slot != null ? CrossCenterForSlot(slot) : Width / 2.0, () => axisCenter());
    }

    /// <summary>
    /// Animated outer cross edge of a slot in dock-window coordinates — the edge
    /// facing away from the dock interior, i.e. the side the tooltip is shown on.
    /// Reuses the same per-frame scale/offset math as <see cref="UpdateAdaptiveBar"/>
    /// so the tooltip tracks the icon while it magnifies and sits just beyond it.
    /// </summary>
    private double OuterEdgeForSlot(DockSlot slot)
    {
        int idx = _slots.IndexOf(slot);
        if (idx < 0) return 0;

        var origin = ScaleOriginForEdge();
        double crossOrigin = _isHorizontal ? origin.Y : origin.X;
        double scale = idx < _engine.Scales.Count ? _engine.Scales[idx] : 1.0;

        double crossOffset = CrossAxisOffset(slot);
        double fullCross = _isHorizontal ? CrossExtent(slot.Element) : CrossWidth(slot.Element);
        if (fullCross <= 0) fullCross = slot.BaseSize;
        double band = _isHorizontal ? slot.BaseSize : fullCross;
        var (cStart, cEnd) = BarGeometryCalculator.CrossBandSpan(crossOffset, band, fullCross, scale, crossOrigin);

        // Pick the edge facing the tooltip side (away from the dock interior).
        return _vm.Settings.Edge switch
        {
            DockEdge.Bottom => cStart,  // tooltip above: icon top edge
            DockEdge.Top => cEnd,       // tooltip below: icon bottom edge
            DockEdge.Left => cEnd,      // tooltip right: icon right edge
            _ => cStart                 // Right: tooltip left: icon left edge
        };
    }

    private void ScheduleTooltip(IconVisual visual)
    {
        if (visual.Item == null) return;
        int idx = _slots.FindIndex(s => s.Icon == visual);
        var slot = idx >= 0 ? _slots[idx] : null;
        var centers = TooltipCenters(slot, () => CenterForVisual(visual));
        _tooltipService?.Schedule(new DockTooltipService.TooltipTarget
        {
            Item = visual.Item,
            CenterXWin = centers.CenterX,
            CenterYWin = centers.CenterY,
            EdgeWin = slot != null ? () => OuterEdgeForSlot(slot) : null
        });
    }

    private void ScheduleWidgetTooltip(WidgetVisual widget)
    {
        int idx = _slots.FindIndex(s => s.Widget == widget);
        var slot = idx >= 0 ? _slots[idx] : null;
        var centers = TooltipCenters(slot, () => CenterForWidget(widget));
        _tooltipService?.Schedule(new DockTooltipService.TooltipTarget
        {
            Item = widget.Item,
            WidgetInfo = () => widget.GetTooltipInfo(),
            CenterXWin = centers.CenterX,
            CenterYWin = centers.CenterY,
            EdgeWin = slot != null ? () => OuterEdgeForSlot(slot) : null
        });
    }

    private void HideTooltip() => _tooltipService?.Hide();

    /// <summary>
    /// Debug/verification hook (launched with --debug-tooltip=N): shows the
    /// tooltip for the item at the given slot index immediately, without a
    /// hover. Lets the tooltip rendering be verified even when the physical
    /// cursor is being moved by something else.
    /// </summary>
    public void DebugShowTooltip(int index)
    {
        if (index < 0 || index >= _slots.Count) return;
        var slot = _slots[index];
        if (slot.Widget != null)
        {
            var widget = slot.Widget;
            var centers = TooltipCenters(slot, () => CenterForWidget(widget));
            _tooltipService?.ShowNow(new DockTooltipService.TooltipTarget
            {
                Item = widget.Item,
                WidgetInfo = () => widget.GetTooltipInfo(),
                CenterXWin = centers.CenterX,
                CenterYWin = centers.CenterY,
                EdgeWin = () => OuterEdgeForSlot(slot)
            });
        }
        else if (slot.Icon?.Item != null)
        {
            var visual = slot.Icon;
            var centers = TooltipCenters(slot, () => CenterForVisual(visual));
            _tooltipService?.ShowNow(new DockTooltipService.TooltipTarget
            {
                Item = visual.Item,
                CenterXWin = centers.CenterX,
                CenterYWin = centers.CenterY,
                EdgeWin = () => OuterEdgeForSlot(slot)
            });
        }
    }

    // ------------------------------------------------------------------
    // Change handlers
    // ------------------------------------------------------------------

    private void OnItemsChanged()
    {
        BuildVisuals();
        PositionDock();
        // Commit the new window size before drawing the bar, then run a few render
        // frames so the layered window repaints the bar after an add/remove/move
        // without needing a mouse hover (the render loop detaches when idle).
        UpdateLayout();
        ApplyBarTheme();
        EnsureRenderLoop();
    }

    private void OnThemeChanged()
    {
        var newTheme = _vm.ActiveTheme;

        // The reflection image and the label TextBlock are created in the
        // IconVisual constructor only when the theme uses them; ApplyTheme can
        // recolour and resize them but cannot add or remove those rows. So when
        // the new theme turns reflection or labels on/off relative to what each
        // icon was built with, fall back to a full rebuild instead of a live
        // ApplyTheme (otherwise the mirror strip / labels silently never appear).
        bool structural = _slots.Any(s => s.Icon != null && s.Icon.Theme != null &&
            (s.Icon.Theme.ReflectionEnabled != newTheme.ReflectionEnabled ||
             s.Icon.Theme.LabelsVisible != newTheme.LabelsVisible));
        if (structural)
        {
            OnItemsChanged();
            return;
        }

        // Live theme update without rebuild.
        foreach (var slot in _slots)
        {
            if (slot.Icon != null && slot.Item != null)
            {
                var icon = _vm.IconService.GetIcon(slot.Item, slot.BaseSize);
                slot.Icon.ApplyTheme(_vm.ActiveTheme, icon, slot.BaseSize);
            }
            if (slot.Widget != null)
                slot.Widget.ApplyTheme(_vm.ActiveTheme);
        }
        ApplyBarTheme();
        ComputeLayoutMetrics();
        ApplyRestLayout();
        PositionDock();
    }

    private void ApplyBarTheme()
    {
        // Colours are resolved by the shape builder from the active theme; the
        // surface only needs a geometry refresh.
        RefreshBar();
    }

    /// <summary>
    /// Single entry point for the background shape: decides whether the surface
    /// is visible for the selected shape, then dispatches to the adaptive
    /// (per-frame, follows the animated icons) or the static (rest-only)
    /// geometry build. Classic keeps the legacy behaviour: it is only drawn
    /// when the theme shows its bar, so existing configurations look exactly
    /// as before (spec §8).
    /// </summary>
    private void RefreshBar()
    {
        var settings = _vm.Settings;
        var theme = _vm.ActiveTheme;
        var shape = settings.ActiveShape;

        if (_slots.Count == 0
            || shape == DockShape.FloatingIcons
            || (shape == DockShape.Classic && !theme.BarVisible))
        {
            BarSurface.SetDrawing(null);
            BarSurface.Visibility = Visibility.Collapsed;
            _hasDrawnBar = false;   // nothing painted → the dock owns no plate area
            UpdateHitClip();        // fall back to the row itself
            return;
        }

        BarSurface.Visibility = Visibility.Visible;

        if (settings.AdaptiveBarEnabled)
            UpdateAdaptiveBar();
        else
            UpdateBarGeometry();

        // The painted rectangle is the owned area: refresh the hit clip with it.
        UpdateHitClip();
    }

    /// <summary>
    /// Cross-axis span of the icon content band at rest (without padding and
    /// mirror reserve): the surfaces that rest under the icons (Floating Plate,
    /// Individual Pods) are placed from this span.
    /// </summary>
    private (double Start, double End) BandCrossSpan()
    {
        double centre = BarCrossCentre();
        double half = _maxBand / 2.0;
        return (centre - half, centre + half);
    }

    /// <summary>
    /// Builds the vector geometry of the selected shape for the given bar
    /// rectangle and slot spans, and hands it to the surface. Runs at rest and
    /// on every animation frame, so the shape expands/contracts with the icons
    /// (spec §5) without ever translating the dock sideways.
    /// </summary>
    private void RenderShape(BarGeometryCalculator.BarRect rect, IReadOnlyList<(double Start, double End)> slotSpans)
    {
        // Remember exactly what was painted: this rectangle is the dock's visible area
        // and is the only region the dock owns for hit-testing and z-order.
        _drawnBarRect = new Rect(rect.Left, rect.Top, rect.Width, rect.Height);
        _hasDrawnBar = rect.Width > 0 && rect.Height > 0;

        var (bandStart, bandEnd) = BandCrossSpan();
        var drawing = ShapeGeometryBuilder.Build(new ShapeGeometryBuilder.BuildInput
        {
            Shape = _vm.Settings.ActiveShape,
            Params = _vm.Settings.ShapeParams,
            Rect = rect,
            SlotSpans = slotSpans,
            BandCrossStart = bandStart,
            BandCrossEnd = bandEnd,
            IsHorizontal = _isHorizontal,
            Theme = _vm.ActiveTheme,
            CornerRadiusOverride = _vm.Settings.BarCornerRadiusOverride,
        });
        BarSurface.SetDrawing(drawing);
    }

    /// <summary>
    /// Rest spans of every slot (no magnification): centre ± half the base size.
    /// Used by the static (non-adaptive) bar mode.
    /// </summary>
    private List<(double Start, double End)> RestSlotSpans()
    {
        var spans = new List<(double, double)>(_slots.Count);
        for (int i = 0; i < _slots.Count; i++)
        {
            double center = i < _restCentersWin.Length ? _restCentersWin[i] : 0;
            double half = AxisExtent(_slots[i]) / 2.0;
            spans.Add((center - half, center + half));
        }
        return spans;
    }

    /// <summary>
    /// Resolves the bar padding from the settings (spec §1): per-side overrides
    /// (PaddingLeft/Right/Top/Bottom) win when set, otherwise the uniform
    /// BarPadding value is used. For a vertical dock the axis runs top→bottom,
    /// so the screen-relative sides map onto the axis/cross padding accordingly.
    /// The cross-axis padding is made symmetric (top == bottom for a horizontal
    /// dock, left == right for a vertical one) so the bar stays vertically
    /// centred on the icons: the margin above the icons always equals the
    /// margin below them.
    /// </summary>
    private BarGeometryCalculator.Padding ResolveBarPadding()
    {
        var s = _vm.Settings;
        double pad = Math.Max(0, s.BarPadding);
        double padL = Math.Max(0, s.BarPaddingLeft ?? pad);
        double padR = Math.Max(0, s.BarPaddingRight ?? pad);
        double padT = Math.Max(0, s.BarPaddingTop ?? pad);
        double padB = Math.Max(0, s.BarPaddingBottom ?? pad);

        if (_isHorizontal)
        {
            // Cross axis is vertical: centre the bar on the icons, then trim the
            // requested 10px from the top and bottom edges of the background.
            double cross = Math.Max(0, Math.Max(padT, padB) - BarCrossTrim);
            return new BarGeometryCalculator.Padding(padL, padR, cross, cross);
        }

        // Cross axis is horizontal: centre the bar on the icons, then trim the
        // requested 10px from the outer and inner edges of the background.
        double crossV = Math.Max(0, Math.Max(padL, padR) - BarCrossTrim);
        return new BarGeometryCalculator.Padding(padT, padB, crossV, crossV);
    }

    /// <summary>
    /// Sizes the background shape from the rest geometry: the bar rectangle
    /// hugs the icons (padding + content band + mirror strip), clamped to the
    /// window bounds, and the shape geometry is built from it.
    /// </summary>
    private void UpdateBarGeometry()
    {
        if (_slots.Count == 0)
        {
            BarSurface.SetDrawing(null);
            BarSurface.Visibility = Visibility.Collapsed;
            _hasDrawnBar = false;
            return;
        }

        // Along-axis: the rest icon row plus padding — deliberately the same span the
        // hit-test band uses (GetRestAxisSpan), so what gets drawn and what the dock
        // claims as its own area can never diverge.
        var (axisStart, axisEnd) = GetRestAxisSpan();

        // Cross-axis: the widest slot's visible content band (icon pedestal or widget
        // drawing area) plus the mirror strip below it, so the bar hugs the icons and
        // still covers their reflection whatever their size.
        var (crossTop, crossBottom) = GetBarCrossSpan();

        var rect = _isHorizontal
            ? new BarGeometryCalculator.BarRect(axisStart, crossTop, axisEnd - axisStart, crossBottom - crossTop)
            : new BarGeometryCalculator.BarRect(crossTop, axisStart, crossBottom - crossTop, axisEnd - axisStart);

        RenderShape(rect, RestSlotSpans());
    }

    /// <summary>
    /// Adaptive background rendering: rebuilds the shape geometry from the actual
    /// rendered bounds of every slot on the current animation frame, so the shape
    /// follows the icons while they magnify instead of staying at the rest size.
    /// Uses the same engine scales/centers that drive <see cref="ApplyEngineLayout"/>,
    /// so the anchor (row centre or configured edge) is preserved by construction.
    /// The shape is rebuilt from vector geometry every frame — never a ScaleTransform.
    /// </summary>
    private void UpdateAdaptiveBar()
    {
        var settings = _vm.Settings;
        var padding = ResolveBarPadding();
        var scales = _engine.Scales;
        var centers = _engine.Centers;

        // Cross-axis scale origin component (0 = start edge of the layout box,
        // 1 = end edge), matching the origin the visuals scale around.
        var origin = ScaleOriginForEdge();
        double crossOrigin = _isHorizontal ? origin.Y : origin.X;

        int n = _slots.Count;
        var axisStarts = new List<double>(n);
        var axisEnds = new List<double>(n);
        var crossStarts = new List<double>(n);
        var crossEnds = new List<double>(n);
        var slotSpans = new List<(double Start, double End)>(n);
        double restCrossLo = double.MaxValue, restCrossHi = double.MinValue;

        for (int i = 0; i < n; i++)
        {
            var slot = _slots[i];
            double scale = i < scales.Count ? scales[i] : 1.0;
            double center = i < centers.Count ? centers[i] : (i < _restCentersWin.Length ? _restCentersWin[i] : 0);

            // Along-axis extent and rendered span. The engine centre is the
            // rendered centre for any scale origin (ApplyEngineLayout solves the
            // layout position for it), so the span is centre ± extent*scale/2.
            double axisExtent = AxisExtent(slot);
            var (aStart, aEnd) = BarGeometryCalculator.AxisSpan(center, axisExtent, scale);
            axisStarts.Add(aStart);
            axisEnds.Add(aEnd);
            slotSpans.Add((aStart, aEnd));

            // Cross-axis: the visible content band (icon pedestal / widget area)
            // scaled together with the element around its cross origin.
            double crossOffset = CrossAxisOffset(slot);
            double fullCross = _isHorizontal ? CrossExtent(slot.Element) : CrossWidth(slot.Element);
            if (fullCross <= 0) fullCross = slot.BaseSize;
            double band = slot.IsSeparator
                ? _vm.Settings.IconSize
                : (_isHorizontal ? slot.BaseSize : fullCross);
            // The bar also covers the mirror strip below the band, so the glass grows
            // with the band instead of cutting the reflection off.
            double bandWithMirror = band + ReflectionExtentForSlot(slot);
            var (cStart, cEnd) = BarGeometryCalculator.CrossBandSpan(crossOffset, bandWithMirror, fullCross, scale, crossOrigin);
            crossStarts.Add(cStart);
            crossEnds.Add(cEnd);

            // Rest cross span (scale = 1) for the fixed-height mode.
            var (rStart, rEnd) = BarGeometryCalculator.CrossBandSpan(crossOffset, bandWithMirror, fullCross, 1.0, crossOrigin);
            restCrossLo = Math.Min(restCrossLo, rStart);
            restCrossHi = Math.Max(restCrossHi, rEnd);
        }

        // The rest cross span is the union of the element bands. Because every
        // element is placed concentrically on the bar's cross centre (see
        // CrossAxisOffset), that union is symmetric around the centre, so the bar
        // keeps equal padding top/bottom and its outer edge stays flush at 0.

        // Themes with BarFixedHeight (Aero/Royal glass) only expand along the
        // dock axis: the cross span stays frozen to the rest union even when
        // the user selected dynamic height.
        bool dynamicHeight = settings.BarHeightMode == BarHeightMode.Dynamic
            && !_vm.ActiveTheme.BarFixedHeight;
        var rect = BarGeometryCalculator.Compute(
            axisStarts, axisEnds, crossStarts, crossEnds,
            _axisLength, _thickness, padding, dynamicHeight,
            restCrossLo, restCrossHi);

        // Compute returns (Left = along-axis, Top = cross-axis) for both
        // orientations; the shape builder works in window coordinates, so for a
        // vertical dock the two axes swap.
        var windowRect = _isHorizontal
            ? rect
            : new BarGeometryCalculator.BarRect(rect.Top, rect.Left, rect.Height, rect.Width);

        RenderShape(windowRect, slotSpans);
    }

    private static double CrossWidth(FrameworkElement element)
    {
        double w = element.Width;
        if (!double.IsNaN(w) && w > 0) return w;
        w = element.ActualWidth;
        return double.IsNaN(w) ? 0 : w;
    }

    private void OnSettingsChanged()
    {
        if (!_loaded) return;
        // Re-evaluate the fit-to-screen shrink from scratch on any settings change.
        _iconScale = 1.0;
        BuildVisuals();
        // Position first so the adaptive bar geometry is computed against the final
        // window size/orientation; otherwise the bar is stale (and looks missing)
        // while the dock is being repositioned in real time.
        PositionDock();
        // Commit the new window size before drawing the bar, then run a few render
        // frames so the layered window repaints the bar without needing a mouse hover.
        UpdateLayout();
        ApplyBarTheme();
        EnsureRenderLoop();
        ApplyDisplayMode();
        // The overlap/fullscreen watchdogs must match the current settings: at
        // runtime the mode or the fullscreen option can change, and the timer set
        // from startup would be missing (new mode) or wrongly running (old mode).
        _overlapTimer?.Stop();
        _overlapTimer = null;
        _fullscreenTimer?.Stop();
        _fullscreenTimer = null;
        StartTimers();
        SyncCursorHook();
        if (!_vm.Settings.DiagnosticMode) DiagBorder.Visibility = Visibility.Collapsed;
    }

    /// <summary>
    /// Live preview for the magnification engine settings: refreshes cached
    /// layout metrics and engine parameters without rebuilding the visuals.
    /// The window has to be re-placed as well: ComputeLayoutMetrics resizes it from
    /// the magnified total, so without PositionDock the bar keeps its old origin and
    /// ends up off-centre at a high max scale or clipped by the new bounds at a low
    /// one — until the user pressed Apply, which rebuilt and repositioned everything.
    /// </summary>
    private void OnMagnificationPreview()
    {
        if (!_loaded) return;
        RebuildAndReposition();
        ApplyEdgeAnchoringToVisuals();
        if (_pointerActive || _engine.Activation > 0) EnsureRenderLoop();
    }

    private void RebuildAndReposition()
    {
        ComputeLayoutMetrics();
        ApplyRestLayout();
        PositionDock();
    }

    private void UpdateIndicators()
    {
        if (!_vm.Settings.ShowRunningIndicator) 
        {
            foreach (var slot in _slots) slot.Icon?.SetRunning(false);
            return;
        }
        foreach (var slot in _slots)
        {
            if (slot.Icon != null && slot.Item != null)
                slot.Icon.SetRunning(slot.Item.IsRunning);
        }
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    private static bool Confirm(string message)
    {
        return MessageBox.Show(message, L.Current.Get("AppName"),
            MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
    }
}