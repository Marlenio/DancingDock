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
/// bar follows the same choice through DWMWA_USE_IMMERSIVE_DARK_MODE, otherwise
/// a dark client area would sit under a white caption.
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

    private static readonly List<Window> s_windows = new();
    private static ResourceDictionary? s_light;
    private static ResourceDictionary? s_dark;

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
        Current = Resolve(setting, SystemUsesDark());
        foreach (var window in s_windows.ToArray())
            ApplyPalette(window);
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
    }

    private static ResourceDictionary LightPalette()
        => s_light ??= LoadPalette("pack://application:,,,/DancingDock;component/Themes/UiLight.xaml");

    private static ResourceDictionary DarkPalette()
        => s_dark ??= LoadPalette("pack://application:,,,/DancingDock;component/Themes/UiDark.xaml");

    private static ResourceDictionary LoadPalette(string uri)
        => new() { Source = new Uri(uri, UriKind.Absolute) };
}
