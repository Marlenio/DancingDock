using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace DancingDock.Models;

public enum DockItemType
{
    Application,
    Folder,
    Document,
    Url,
    Script,
    Separator,
    Widget,
    SettingsLink
}

public enum ClickBehavior
{
    /// <summary>Always launch a new instance.</summary>
    AlwaysNewInstance,
    /// <summary>Activate an existing window if present.</summary>
    ActivateExisting,
    /// <summary>Launch only if not already running.</summary>
    LaunchIfNotRunning
}

public enum DockEdge
{
    Bottom,
    Top,
    Left,
    Right
}

public enum DockAlignment
{
    Start,
    Center,
    End
}

public enum DisplayMode
{
    /// <summary>Always visible.</summary>
    AlwaysVisible,
    /// <summary>Always on top of other windows.</summary>
    AlwaysOnTop,
    /// <summary>Auto-hide, revealed at the screen edge.</summary>
    AutoHide,
    /// <summary>Hide automatically when a window covers the dock area.</summary>
    HideOnOverlap
}

public enum HoverEffect
{
    None,
    Zoom,
    Lift,
    Bounce,
    Glow,
    Swing,
    Fade,
    /// <summary>Colored halo burst played when the item is launched.</summary>
    LaunchGlow
}

/// <summary>
/// How the bar takes the front again when another window sits on top of it in
/// "Always visible" mode: only when a click actually lands on a visible part of
/// the bar, or already when the pointer moves onto it.
/// </summary>
public enum BarActivationMode
{
    /// <summary>Raise the bar on click (default).</summary>
    OnClick,
    /// <summary>Raise the bar as soon as the pointer enters a visible part of it.</summary>
    OnHover
}

/// <summary>
/// How much lateral expansion the magnified row is allowed to use. The anchor
/// point stays fixed in every mode; the limit only controls how far the row may
/// grow away from it (by compressing gaps and, if necessary, reducing the
/// magnification). Overlaps are never allowed.
/// </summary>
public enum DisplacementLimit
{
    /// <summary>Prefer the original positions: compress gaps, reduce magnification if needed.</summary>
    Minimal,
    /// <summary>Default: a moderate expansion budget.</summary>
    Balanced,
    /// <summary>Full geometric expansion up to the maximum magnification.</summary>
    Full
}

public enum WidgetKind
{
    Cpu,
    Ram,
    ClockDigital,
    ClockAnalog,
    RecycleBin,
    Network,
    Disk,
    Gpu
}

/// <summary>
/// How the background bar's cross-axis size (its height for a horizontal dock)
/// behaves while the icons magnify. The along-axis length always adapts; this
/// only controls the perpendicular dimension.
/// </summary>
public enum BarHeightMode
{
    /// <summary>The bar keeps its rest cross size; only its length adapts.</summary>
    Fixed,
    /// <summary>The bar's cross size follows the magnified icons every frame.</summary>
    Dynamic
}

/// <summary>
/// How a widget renders its icon area when a custom icon is configured
/// (spec §12.4): keep the widget's own indicator, replace it with the custom
/// icon, or draw the custom icon with the indicator overlaid on it.
/// </summary>
public enum WidgetIconMode
{
    /// <summary>Show the widget's own indicator (default behaviour).</summary>
    Original,
    /// <summary>Show only the custom icon.</summary>
    CustomIcon,
    /// <summary>Show the custom icon with the widget indicator overlaid.</summary>
    CustomWithOverlay
}

/// <summary>
/// A single dockbar element: application, folder, document, URL, script,
/// separator or widget.
/// </summary>
public class DockItem : INotifyPropertyChanged
{
    private string _name = string.Empty;
    private string _target = string.Empty;
    private string _arguments = string.Empty;
    private string _workingDirectory = string.Empty;
    private string _customIconPath = string.Empty;
    private string _description = string.Empty;
    private string _appUserModelId = string.Empty;
    private bool _isRunning;
    private int _windowCount;
    private double? _customSize;

    private Guid _id = Guid.NewGuid();

    public Guid Id
    {
        get => _id;
        set { _id = value; OnPropertyChanged(); }
    }

    public string Name
    {
        get => _name;
        set { _name = value; OnPropertyChanged(); }
    }

    /// <summary>Executable path, document path, folder, URL or script path.</summary>
    public string Target
    {
        get => _target;
        set { _target = value; OnPropertyChanged(); }
    }

    public string Arguments
    {
        get => _arguments;
        set { _arguments = value; OnPropertyChanged(); }
    }

    public string WorkingDirectory
    {
        get => _workingDirectory;
        set { _workingDirectory = value; OnPropertyChanged(); }
    }

    /// <summary>User-supplied icon override (ICO/PNG/JPEG/BMP). Empty = shell icon.</summary>
    public string CustomIconPath
    {
        get => _customIconPath;
        set { _customIconPath = value; OnPropertyChanged(); }
    }

    public string Description
    {
        get => _description;
        set { _description = value; OnPropertyChanged(); }
    }

    /// <summary>
    /// Custom tooltip text shown on hover (spec §12.1/§12.2). Empty = fall back
    /// to the default tooltip (name + description + live widget info).
    /// </summary>
    public string CustomTooltip
    {
        get => _customTooltip;
        set { _customTooltip = value; OnPropertyChanged(); }
    }
    private string _customTooltip = string.Empty;

    private DockItemType _kind = DockItemType.Application;

    public DockItemType Kind
    {
        get => _kind;
        set { _kind = value; OnPropertyChanged(); }
    }

    private ClickBehavior _clickBehavior = ClickBehavior.ActivateExisting;

    public ClickBehavior ClickBehavior
    {
        get => _clickBehavior;
        set { _clickBehavior = value; OnPropertyChanged(); }
    }

    private bool _runAsAdmin;

    public bool RunAsAdmin
    {
        get => _runAsAdmin;
        set { _runAsAdmin = value; OnPropertyChanged(); }
    }

    // Legacy per-item effects. The properties dialog no longer offers them — the
    // dock-wide pair in AppSettings drives icons and widgets — but the properties
    // stay so an older config.json still round-trips instead of erroring out.
    private HoverEffect _hoverEffect = HoverEffect.Zoom;

    public HoverEffect HoverEffect
    {
        get => _hoverEffect;
        set { _hoverEffect = value; OnPropertyChanged(); }
    }

    private HoverEffect _launchEffect = HoverEffect.Bounce;

    public HoverEffect LaunchEffect
    {
        get => _launchEffect;
        set { _launchEffect = value; OnPropertyChanged(); }
    }

    public double? CustomSize
    {
        get => _customSize;
        set { _customSize = value; OnPropertyChanged(); }
    }

    /// <summary>Only for Kind == Widget.</summary>
    private WidgetKind _widgetKind;

    public WidgetKind WidgetKind
    {
        get => _widgetKind;
        set { _widgetKind = value; OnPropertyChanged(); }
    }

    /// <summary>
    /// Only for Kind == Widget. User-selected accent color (a named color such as
    /// "DeepSkyBlue" or a hex value such as "#FF6B6B"). Empty = the widget's default
    /// palette. Set from the widget's right-click Properties → Colors menu.
    /// </summary>
    public string WidgetColor
    {
        get => _widgetColor;
        set { _widgetColor = value; OnPropertyChanged(); }
    }
    private string _widgetColor = string.Empty;

    /// <summary>
    /// Only for Kind == Widget. User-selected background color drawn as a rounded
    /// card behind the widget content (hex value such as "#FF6B6B"). Empty = no
    /// background. Set from the widget's right-click Properties → Background menu.
    /// </summary>
    public string WidgetBackgroundColor
    {
        get => _widgetBackgroundColor;
        set { _widgetBackgroundColor = value; OnPropertyChanged(); }
    }
    private string _widgetBackgroundColor = string.Empty;

    /// <summary>
    /// Only for the Disk widget. Drive letter the widget monitors (e.g. "D").
    /// Empty = the system drive. Set from the widget's right-click Disk menu.
    /// </summary>
    public string WidgetDisk
    {
        get => _widgetDisk;
        set { _widgetDisk = value; OnPropertyChanged(); }
    }
    private string _widgetDisk = string.Empty;

    /// <summary>
    /// Only for the GPU widget. The graphics adapter the widget monitors (its
    /// WMI adapter name). Empty = the first GPU. Set from the widget's
    /// right-click GPU menu when several adapters are present.
    /// </summary>
    public string WidgetGpu
    {
        get => _widgetGpu;
        set { _widgetGpu = value; OnPropertyChanged(); }
    }
    private string _widgetGpu = string.Empty;

    /// <summary>
    /// Only for Kind == Widget. External application launched when the widget is
    /// clicked (spec §12.5). Empty = keep the widget's default click behaviour.
    /// </summary>
    public string WidgetAppPath
    {
        get => _widgetAppPath;
        set { _widgetAppPath = value; OnPropertyChanged(); }
    }
    private string _widgetAppPath = string.Empty;

    /// <summary>Arguments passed to the widget's associated application (§12.5).</summary>
    public string WidgetAppArguments
    {
        get => _widgetAppArguments;
        set { _widgetAppArguments = value; OnPropertyChanged(); }
    }
    private string _widgetAppArguments = string.Empty;

    /// <summary>Working directory for the widget's associated application (§12.5).</summary>
    public string WidgetAppWorkingDir
    {
        get => _widgetAppWorkingDir;
        set { _widgetAppWorkingDir = value; OnPropertyChanged(); }
    }
    private string _widgetAppWorkingDir = string.Empty;

    /// <summary>
    /// Only for Kind == Widget. Per-widget update interval override in
    /// milliseconds. null = use the global WidgetUpdateIntervalMs setting.
    /// </summary>
    public int? WidgetUpdateIntervalMs
    {
        get => _widgetUpdateIntervalMs;
        set { _widgetUpdateIntervalMs = value; OnPropertyChanged(); }
    }
    private int? _widgetUpdateIntervalMs;

    /// <summary>
    /// Only for Kind == Widget. How the widget renders its icon area when a
    /// custom icon is configured (§12.4).
    /// </summary>
    private WidgetIconMode _widgetIconMode = WidgetIconMode.Original;

    public WidgetIconMode WidgetIconMode
    {
        get => _widgetIconMode;
        set { _widgetIconMode = value; OnPropertyChanged(); }
    }

    /// <summary>
    /// Only for Kind == Widget. User-selected indicator colour (hex, e.g.
    /// "#FF6B6B" or "#80FF6B6B" with alpha). Empty = widget default.
    /// </summary>
    public string WidgetIndicatorColor
    {
        get => _widgetIndicatorColor;
        set { _widgetIndicatorColor = value; OnPropertyChanged(); }
    }
    private string _widgetIndicatorColor = string.Empty;

    /// <summary>
    /// Only for Kind == Widget. User-selected text colour (hex). Empty = widget
    /// default.
    /// </summary>
    public string WidgetTextColor
    {
        get => _widgetTextColor;
        set { _widgetTextColor = value; OnPropertyChanged(); }
    }
    private string _widgetTextColor = string.Empty;

    /// <summary>
    /// Only for Kind == Widget. User-selected hover/"hand" highlight colour
    /// (hex). Empty = widget default.
    /// </summary>
    public string WidgetHandColor
    {
        get => _widgetHandColor;
        set { _widgetHandColor = value; OnPropertyChanged(); }
    }
    private string _widgetHandColor = string.Empty;

    /// <summary>
    /// Only for Kind == Widget. Overall widget opacity, 0.2–1.0 (§12.2
    /// "trasparenza"). 1.0 = fully opaque.
    /// </summary>
    public double WidgetOpacity
    {
        get => _widgetOpacity;
        set { _widgetOpacity = value; OnPropertyChanged(); }
    }
    private double _widgetOpacity = 1.0;

    /// <summary>
    /// Recycle Bin widget only. Path to the icon drawn when the bin is empty.
    /// Empty = the widget draws its default bin graphic.
    /// </summary>
    public string WidgetBinIconEmptyPath
    {
        get => _widgetBinIconEmptyPath;
        set { _widgetBinIconEmptyPath = value; OnPropertyChanged(); }
    }
    private string _widgetBinIconEmptyPath = string.Empty;

    /// <summary>
    /// Recycle Bin widget only. Path to the icon drawn when the bin contains
    /// items. Empty = the widget draws its default bin graphic.
    /// </summary>
    public string WidgetBinIconFullPath
    {
        get => _widgetBinIconFullPath;
        set { _widgetBinIconFullPath = value; OnPropertyChanged(); }
    }
    private string _widgetBinIconFullPath = string.Empty;

    /// <summary>AppUserModelID captured at runtime for reliable window matching.</summary>
    public string AppUserModelId
    {
        get => _appUserModelId;
        set { _appUserModelId = value; OnPropertyChanged(); }
    }

    [JsonIgnore]
    public bool IsRunning
    {
        get => _isRunning;
        set { _isRunning = value; OnPropertyChanged(); }
    }

    [JsonIgnore]
    public int WindowCount
    {
        get => _windowCount;
        set { _windowCount = value; OnPropertyChanged(); }
    }

    /// <summary>Copies the item values without copying event subscribers.</summary>
    public DockItem Clone()
    {
        var clone = new DockItem();
        clone.CopyFrom(this);
        return clone;
    }

    /// <summary>Copies values into an existing instance without replacing its handlers.</summary>
    internal void CopyFrom(DockItem source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (ReferenceEquals(this, source)) return;

        _id = source._id;
        _name = source._name;
        _target = source._target;
        _arguments = source._arguments;
        _workingDirectory = source._workingDirectory;
        _customIconPath = source._customIconPath;
        _description = source._description;
        _customTooltip = source._customTooltip;
        _kind = source._kind;
        _clickBehavior = source._clickBehavior;
        _runAsAdmin = source._runAsAdmin;
        _hoverEffect = source._hoverEffect;
        _launchEffect = source._launchEffect;
        _customSize = source._customSize;
        _widgetKind = source._widgetKind;
        _widgetColor = source._widgetColor;
        _widgetBackgroundColor = source._widgetBackgroundColor;
        _widgetDisk = source._widgetDisk;
        _widgetGpu = source._widgetGpu;
        _widgetAppPath = source._widgetAppPath;
        _widgetAppArguments = source._widgetAppArguments;
        _widgetAppWorkingDir = source._widgetAppWorkingDir;
        _widgetUpdateIntervalMs = source._widgetUpdateIntervalMs;
        _widgetIconMode = source._widgetIconMode;
        _widgetIndicatorColor = source._widgetIndicatorColor;
        _widgetTextColor = source._widgetTextColor;
        _widgetHandColor = source._widgetHandColor;
        _widgetOpacity = source._widgetOpacity;
        _widgetBinIconEmptyPath = source._widgetBinIconEmptyPath;
        _widgetBinIconFullPath = source._widgetBinIconFullPath;
        _appUserModelId = source._appUserModelId;
        _isRunning = source._isRunning;
        _windowCount = source._windowCount;
        OnPropertyChanged(string.Empty);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    protected void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}