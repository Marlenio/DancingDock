using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using DancingDock.Interop;
using Microsoft.Win32;

namespace DancingDock.Themes;

/// <summary>
/// Colour theme of the application windows (Settings, item properties, small
/// dialogs). It is driven by <see cref="Models.AppSettings.UiTheme"/>:
/// "auto" follows the Windows app light/dark setting, "light" and "dark" force
/// one of them.
/// <para>
/// Every themed window gets one of the two palette dictionaries
/// (Themes/UiLight.xaml, Themes/UiDark.xaml) merged into its own resources, so
/// the same DynamicResource keys resolve to light or dark brushes. The title
/// bar follows the same choice through DWMWA_USE_IMMERSIVE_DARK_MODE and, on
/// Windows 11, through DWMWA_CAPTION_COLOR: without it the system paints its own
/// caption colour (warm beige in light mode) above the palette-coloured window.
/// </para>
/// <para>
/// The dock window itself is deliberately not themed: it is a layered,
/// transparent window painted by the dock themes (see ThemeLibrary).
/// </para>
/// </summary>
public static class WindowTheme
{
    public enum Mode { Light, Dark }

    // Values stored in AppSettings.UiTheme (the settings combo uses the same tags).
    public const string SettingAuto = "auto";
    public const string SettingLight = "light";
    public const string SettingDark = "dark";

    // Brush keys shared by both palettes. Windows and code-behind reference
    // these by name (DynamicResource / SetResourceReference), so swapping the
    // merged dictionary repaints everything that is already on screen.
    public const string WindowBackgroundKey = "Brush.Window.Background";
    public const string TextKey = "Brush.Text";
    public const string CardBackgroundKey = "Brush.Card.Background";
    public const string CardBorderKey = "Brush.Card.Border";
    public const string CardBorderSelectedKey = "Brush.Card.Border.Selected";

    private const int DwmwaUseImmersiveDarkMode = 20;      // Windows 10 1903+
    private const int DwmwaUseImmersiveDarkModeLegacy = 19; // Windows 10 1809/1803
    private const int DwmwaBorderColor = 34;                 // Windows 11 22000+
    private const int DwmwaCaptionColor = 35;                // Windows 11 22000+
    private const int DwmwaTextColor = 36;                   // Windows 11 22000+

    private static readonly List<Window> s_windows = new();
    private static ResourceDictionary? s_light;
    private static ResourceDictionary? s_dark;
    private static string? s_setting;
    private static bool s_systemEventsSubscribed;

    public static Mode Current { get; private set; } = Mode.Light;

    /// <summary>
    /// Pure resolution: setting string + the system light/dark flag → effective
    /// mode. Unknown or empty values behave like "auto" (never a silent dark).
    /// </summary>
    public static Mode Resolve(string? setting, bool systemUsesDark)
    {
        switch (setting?.Trim().ToLowerInvariant())
        {
            case SettingLight: return Mode.Light;
            case SettingDark: return Mode.Dark;
            default: return systemUsesDark ? Mode.Dark : Mode.Light;
        }
    }

    /// <summary>
    /// Reads the per-user Windows app colour preference
    /// (HKCU\...\Themes\Personalize\AppsUseLightTheme: 0 = dark). A missing key
    /// or value means "light", which is the safe default.
    /// </summary>
    public static bool SystemUsesDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Resolves the stored setting and repaints every themed window that is
    /// currently open. Called at startup and whenever the user changes the
    /// "Window theme" option, so the switch is visible without reopening.
    /// </summary>
    public static void ApplySetting(string? setting)
    {
        s_setting = setting;
        EnsureSystemEventsSubscription();
        Current = Resolve(setting, SystemUsesDark());
        foreach (var window in s_windows.ToArray())
            ApplyPalette(window);
    }

    private static void EnsureSystemEventsSubscription()
    {
        if (s_systemEventsSubscribed) return;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        s_systemEventsSubscribed = true;
    }

    private static void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (!IsAutoSetting(s_setting)) return;

        // SystemEvents can arrive on a non-UI thread; WPF resources must be
        // swapped on the dispatcher that owns the registered windows.
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher != null && !dispatcher.CheckAccess())
            dispatcher.BeginInvoke(new Action(() =>
            {
                if (IsAutoSetting(s_setting)) ApplySetting(s_setting);
            }));
        else
            ApplySetting(s_setting);
    }

    private static bool IsAutoSetting(string? setting)
    {
        switch (setting?.Trim().ToLowerInvariant())
        {
            case SettingLight:
            case SettingDark:
                return false;
            default:
                return true;
        }
    }

    /// <summary>
    /// Puts a window under theme management. Safe to call from the constructor:
    /// the palette is applied immediately and the caption is themed as soon as
    /// the HWND exists.
    /// </summary>
    public static void Register(Window window)
    {
        if (!s_windows.Contains(window))
            s_windows.Add(window);

        window.Closed += (_, _) => s_windows.Remove(window);
        window.SourceInitialized += (_, _) => ApplyCaption(window);
        ApplyPalette(window);
    }

    private static void ApplyPalette(Window window)
    {
        var palette = Current == Mode.Dark ? DarkPalette() : LightPalette();

        // Replace our dictionary (there is at most one) instead of stacking a
        // second one on every theme switch.
        var merged = window.Resources.MergedDictionaries;
        for (int i = merged.Count - 1; i >= 0; i--)
        {
            if (ReferenceEquals(merged[i], s_light) || ReferenceEquals(merged[i], s_dark))
                merged.RemoveAt(i);
        }
        merged.Add(palette);

        // Resource references (not plain values) so an already open window
        // repaints the moment the dictionary is swapped.
        window.SetResourceReference(Window.BackgroundProperty, WindowBackgroundKey);
        window.SetResourceReference(Control.ForegroundProperty, TextKey);

        ApplyCaption(window);
    }

    private static void ApplyCaption(Window window)
    {
        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return; // not shown yet: SourceInitialized retries

        int useDark = Current == Mode.Dark ? 1 : 0;
        if (NativeMethods.DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref useDark, sizeof(int)) != 0)
            NativeMethods.DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkModeLegacy, ref useDark, sizeof(int));

        // One colour from the caption down to the client area. Left alone, Windows
        // paints its own title bar (a warm beige in light mode, near-black in dark)
        // above a palette-coloured window, which reads as a two-tone window. On
        // Windows 11 the caption, its text and the frame are pinned to the palette;
        // older builds reject the attributes and keep the immersive-dark colour.
        Color surface = PaletteColor(
            WindowBackgroundKey,
            useDark == 1 ? Color.FromRgb(0x2B, 0x31, 0x3A) : Color.FromRgb(0xF0, 0xF0, 0xF0));
        int caption = ToColorRef(surface);
        NativeMethods.DwmSetWindowAttribute(hwnd, DwmwaCaptionColor, ref caption, sizeof(int));
        NativeMethods.DwmSetWindowAttribute(hwnd, DwmwaBorderColor, ref caption, sizeof(int));

        int text = ToColorRef(PaletteColor(TextKey, useDark == 1 ? Colors.White : Colors.Black));
        NativeMethods.DwmSetWindowAttribute(hwnd, DwmwaTextColor, ref text, sizeof(int));
    }

    /// <summary>A brush colour from the palette that is currently in effect.</summary>
    private static Color PaletteColor(string key, Color fallback)
        => CurrentPalette()[key] is SolidColorBrush brush ? brush.Color : fallback;

    /// <summary>WPF colour to a Win32 COLORREF (0x00BBGGRR).</summary>
    private static int ToColorRef(Color c) => c.R | (c.G << 8) | (c.B << 16);

    private static ResourceDictionary LightPalette()
        => s_light ??= LoadPalette("pack://application:,,,/DancingDock;component/Themes/UiLight.xaml");

    private static ResourceDictionary DarkPalette()
        => s_dark ??= LoadPalette("pack://application:,,,/DancingDock;component/Themes/UiDark.xaml");

    /// <summary>
    /// The palette dictionary matching the current mode. Windows get it merged by
    /// <see cref="ApplyPalette"/>; popups that hang off the (unthemed) dock window —
    /// the context menus — merge it themselves through <see cref="MenuTheme"/>.
    /// </summary>
    public static ResourceDictionary CurrentPalette() => Current == Mode.Dark ? DarkPalette() : LightPalette();

    internal static bool IsPalette(ResourceDictionary dictionary)
        => ReferenceEquals(dictionary, s_light) || ReferenceEquals(dictionary, s_dark);

    private static ResourceDictionary LoadPalette(string uri)
        => new() { Source = new Uri(uri, UriKind.Absolute) };
}
