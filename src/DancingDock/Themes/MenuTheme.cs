using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace DancingDock.Themes;

/// <summary>
/// Puts a context menu under the application palette.
/// <para>
/// The dock window is deliberately not themed (the dock themes paint it), so a menu
/// anchored to it resolves its resources there and would fall back to the system
/// colours: a grey gutter plus a white panel, which is what the notification-area
/// menu used to look like. Merging the palette and the flat menu styles into the
/// menu's own resource scope makes every menu in the app one flat surface that
/// follows the "Window theme" option, light or dark.
/// </para>
/// </summary>
public static class MenuTheme
{
    private static ResourceDictionary? s_styles;

    public static void Apply(ContextMenu menu)
    {
        ApplyPalette(menu.Resources);
        var merged = menu.Resources.MergedDictionaries;
        var styles = s_styles ??= new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/DancingDock;component/Themes/UiMenu.xaml", UriKind.Absolute)
        };
        bool hasStyles = false;
        foreach (var dictionary in merged)
            if (ReferenceEquals(dictionary, styles)) { hasStyles = true; break; }
        if (!hasStyles) merged.Add(styles);
    }

    /// <summary>Same flat look for popup-based controls that are not ContextMenus.</summary>
    public static void Apply(Popup popup) => ApplyPalette(popup.Resources);

    private static void ApplyPalette(ResourceDictionary resources)
    {
        var merged = resources.MergedDictionaries;
        // Remove the previous light/dark dictionary before adding the current
        // one, so repeated Apply calls never stack palettes.
        for (int i = merged.Count - 1; i >= 0; i--)
            if (WindowTheme.IsPalette(merged[i])) merged.RemoveAt(i);
        merged.Add(WindowTheme.CurrentPalette());
    }
}
