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
        var merged = menu.Resources.MergedDictionaries;
        merged.Add(WindowTheme.CurrentPalette());
        merged.Add(s_styles ??= new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/DancingDock;component/Themes/UiMenu.xaml", UriKind.Absolute)
        });
    }

    /// <summary>Same flat look for popup-based controls that are not ContextMenus.</summary>
    public static void Apply(Popup popup)
    {
        var merged = popup.Resources.MergedDictionaries;
        merged.Add(WindowTheme.CurrentPalette());
    }
}
