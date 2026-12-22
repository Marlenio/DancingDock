using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DancingDock.Models;
using DancingDock.ViewModels;
using Microsoft.Win32;

namespace DancingDock.Views;

/// <summary>
/// Edit dialog for a docked widget (spec §12.2): display name, description,
/// custom tooltip, the five widget colours (foreground, background, indicator,
/// text, hand) via the full colour picker, opacity, custom icon with a mode
/// selector, an optional per-widget update-interval override, and an optional
/// associated application that launches on click.
/// </summary>
public class WidgetPropertiesWindow : Window
{
    private readonly DockItem _item;
    private readonly MainViewModel _vm;

    private readonly TextBox _txtName;
    private readonly TextBox _txtDescription;
    private readonly TextBox _txtTooltip;
    private readonly TextBox _txtIcon;
    private readonly ComboBox _cmbIconMode;
    private readonly TextBox _txtInterval;
    private readonly TextBox _txtAppPath;
    private readonly TextBox _txtAppArgs;
    private readonly TextBox _txtAppWorkDir;
    private readonly Slider _sldOpacity;
    private readonly TextBlock _lblOpacityValue;

    public WidgetPropertiesWindow(DockItem item, MainViewModel vm)
    {
        _item = item;
        _vm = vm;
        var loc = L.Current;

        Title = loc.Get("WidgetProps_Title");
        Width = 480;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        Background = new SolidColorBrush(Color.FromRgb(0x2B, 0x31, 0x3A));

        var grid = new Grid { Margin = new Thickness(16) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        int row = 0;

        // --- Name -----------------------------------------------------------
        _txtName = AddTextRow(grid, ref row, loc.Get("Props_Name"), _item.Name);

        // --- Description ----------------------------------------------------
        _txtDescription = AddTextRow(grid, ref row, loc.Get("Props_Description"), _item.Description);

        // --- Custom tooltip ---------------------------------------------------
        _txtTooltip = AddTextRow(grid, ref row, loc.Get("Props_CustomTooltip"), _item.CustomTooltip);

        // --- Colours (full picker) -------------------------------------------
        AddColorRow(grid, ref row, loc.Get("Widget_Foreground"), _item.WidgetColor,
            c => _item.WidgetColor = ColorPickerDialog.ToHex(c));
        AddColorRow(grid, ref row, loc.Get("WidgetProps_Background"), _item.WidgetBackgroundColor,
            c => _item.WidgetBackgroundColor = ColorPickerDialog.ToHex(c));
        AddColorRow(grid, ref row, loc.Get("WidgetProps_Indicator"), _item.WidgetIndicatorColor,
            c => _item.WidgetIndicatorColor = ColorPickerDialog.ToHex(c));
        AddColorRow(grid, ref row, loc.Get("WidgetProps_Text"), _item.WidgetTextColor,
            c => _item.WidgetTextColor = ColorPickerDialog.ToHex(c));
        AddColorRow(grid, ref row, loc.Get("WidgetProps_Hand"), _item.WidgetHandColor,
            c => _item.WidgetHandColor = ColorPickerDialog.ToHex(c));

        // --- Opacity ----------------------------------------------------------
        AddLabel(grid, row, loc.Get("WidgetProps_Opacity"));
        var opacityPanel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 3) };
        _sldOpacity = new Slider
        {
            Minimum = 10,
            Maximum = 100,
            Value = Math.Clamp(_item.WidgetOpacity * 100, 10, 100),
            Width = 220,
            VerticalAlignment = VerticalAlignment.Center,
            IsSnapToTickEnabled = true,
            TickFrequency = 5
        };
        _lblOpacityValue = new TextBlock
        {
            Text = ((int)Math.Round(_item.WidgetOpacity * 100)) + "%",
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0),
            Foreground = new SolidColorBrush(Color.FromRgb(0xD8, 0xDE, 0xE6))
        };
        _sldOpacity.ValueChanged += (_, _) =>
            _lblOpacityValue.Text = ((int)Math.Round(_sldOpacity.Value)) + "%";
        opacityPanel.Children.Add(_sldOpacity);
        opacityPanel.Children.Add(_lblOpacityValue);
        Grid.SetRow(opacityPanel, row); Grid.SetColumn(opacityPanel, 1); Grid.SetColumnSpan(opacityPanel, 2);
        grid.Children.Add(opacityPanel);
        row++;

        // --- Custom icon + browse --------------------------------------------
        AddLabel(grid, row, loc.Get("Props_CustomIcon"));
        _txtIcon = new TextBox { Text = _item.CustomIconPath, Margin = new Thickness(0, 3, 0, 3) };
        Grid.SetRow(_txtIcon, row); Grid.SetColumn(_txtIcon, 1);
        grid.Children.Add(_txtIcon);
        var btnBrowseIcon = new Button { Content = loc.Get("Props_Browse"), Margin = new Thickness(6, 3, 0, 3), Padding = new Thickness(10, 3, 10, 3) };
        btnBrowseIcon.Click += (_, _) => BrowseIcon();
        Grid.SetRow(btnBrowseIcon, row); Grid.SetColumn(btnBrowseIcon, 2);
        grid.Children.Add(btnBrowseIcon);
        row++;

        // --- Icon mode + restore ---------------------------------------------
        AddLabel(grid, row, loc.Get("WidgetProps_IconMode"));
        var modePanel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 3) };
        _cmbIconMode = new ComboBox { Width = 220 };
        _cmbIconMode.Items.Add(new ComboBoxItem { Content = loc.Get("WidgetIconMode_Original"), Tag = WidgetIconMode.Original });
        _cmbIconMode.Items.Add(new ComboBoxItem { Content = loc.Get("WidgetIconMode_CustomIcon"), Tag = WidgetIconMode.CustomIcon });
        _cmbIconMode.Items.Add(new ComboBoxItem { Content = loc.Get("WidgetIconMode_CustomWithOverlay"), Tag = WidgetIconMode.CustomWithOverlay });
        SelectByTag(_cmbIconMode, _item.WidgetIconMode);
        var btnRestore = new Button { Content = loc.Get("WidgetProps_RestoreIcon"), Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(10, 3, 10, 3) };
        btnRestore.Click += (_, _) => RestoreIcon();
        modePanel.Children.Add(_cmbIconMode);
        modePanel.Children.Add(btnRestore);
        Grid.SetRow(modePanel, row); Grid.SetColumn(modePanel, 1); Grid.SetColumnSpan(modePanel, 2);
        grid.Children.Add(modePanel);
        row++;

        // --- Update interval override ----------------------------------------
        AddLabel(grid, row, loc.Get("WidgetProps_UpdateInterval"));
        _txtInterval = new TextBox
        {
            Text = _item.WidgetUpdateIntervalMs?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            Margin = new Thickness(0, 3, 0, 3),
            ToolTip = loc.Get("WidgetProps_UpdateIntervalHint")
        };
        Grid.SetRow(_txtInterval, row); Grid.SetColumn(_txtInterval, 1); Grid.SetColumnSpan(_txtInterval, 2);
        grid.Children.Add(_txtInterval);
        row++;

        // --- Associated application ------------------------------------------
        AddLabel(grid, row, loc.Get("WidgetProps_AppPath"));
        _txtAppPath = new TextBox { Text = _item.WidgetAppPath, Margin = new Thickness(0, 3, 0, 3) };
        Grid.SetRow(_txtAppPath, row); Grid.SetColumn(_txtAppPath, 1);
        grid.Children.Add(_txtAppPath);
        var btnBrowseApp = new Button { Content = loc.Get("Props_Browse"), Margin = new Thickness(6, 3, 0, 3), Padding = new Thickness(10, 3, 10, 3) };
        btnBrowseApp.Click += (_, _) => BrowseApp();
        Grid.SetRow(btnBrowseApp, row); Grid.SetColumn(btnBrowseApp, 2);
        grid.Children.Add(btnBrowseApp);
        row++;

        _txtAppArgs = AddTextRow(grid, ref row, loc.Get("WidgetProps_AppArguments"), _item.WidgetAppArguments);
        _txtAppWorkDir = AddTextRow(grid, ref row, loc.Get("WidgetProps_AppWorkingDir"), _item.WidgetAppWorkingDir);

        // --- Buttons -----------------------------------------------------------
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 14, 0, 0)
        };
        var ok = new Button { Content = loc.Get("OK"), IsDefault = true, Padding = new Thickness(18, 5, 18, 5), Margin = new Thickness(0, 0, 8, 0) };
        ok.Click += (_, _) => Save();
        var cancel = new Button { Content = loc.Get("Cancel"), IsCancel = true, Padding = new Thickness(18, 5, 18, 5) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        Grid.SetRow(buttons, row); Grid.SetColumn(buttons, 0); Grid.SetColumnSpan(buttons, 3);
        grid.Children.Add(buttons);

        Content = grid;
    }

    // ------------------------------------------------------------------
    // Row helpers
    // ------------------------------------------------------------------

    private static void AddLabel(Grid grid, int row, string text)
    {
        var lbl = new TextBlock
        {
            Text = text,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = new SolidColorBrush(Color.FromRgb(0xD8, 0xDE, 0xE6))
        };
        Grid.SetRow(lbl, row); Grid.SetColumn(lbl, 0);
        grid.Children.Add(lbl);
    }

    private TextBox AddTextRow(Grid grid, ref int row, string label, string value)
    {
        AddLabel(grid, row, label);
        var txt = new TextBox { Text = value, Margin = new Thickness(0, 3, 0, 3) };
        Grid.SetRow(txt, row); Grid.SetColumn(txt, 1); Grid.SetColumnSpan(txt, 2);
        grid.Children.Add(txt);
        row++;
        return txt;
    }

    /// <summary>
    /// Adds a colour row: a label plus a button showing a swatch and the current
    /// hex value. Clicking opens the full colour picker; the callback stores the
    /// chosen colour on the item.
    /// </summary>
    private void AddColorRow(Grid grid, ref int row, string label, string currentHex, Action<Color> onPick)
    {
        AddLabel(grid, row, label);

        Color current = ParseColor(currentHex, Color.FromRgb(0xFF, 0xFF, 0xFF));
        var swatch = new Border
        {
            Width = 18,
            Height = 18,
            CornerRadius = new CornerRadius(3),
            Background = new SolidColorBrush(current),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1)
        };
        var hexText = new TextBlock
        {
            Text = ColorPickerDialog.ToHex(current),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0),
            FontFamily = new FontFamily("Consolas"),
            Foreground = new SolidColorBrush(Color.FromRgb(0xD8, 0xDE, 0xE6))
        };
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(swatch);
        content.Children.Add(hexText);

        var btn = new Button
        {
            Content = content,
            Margin = new Thickness(0, 3, 0, 3),
            Padding = new Thickness(8, 3, 8, 3),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        btn.Click += (_, _) =>
        {
            var picker = new ColorPickerDialog(current, Title) { Owner = this };
            if (picker.ShowDialog() == true && picker.SelectedColor is Color picked)
            {
                current = picked;
                swatch.Background = new SolidColorBrush(picked);
                hexText.Text = ColorPickerDialog.ToHex(picked);
                onPick(picked);
            }
        };
        Grid.SetRow(btn, row); Grid.SetColumn(btn, 1); Grid.SetColumnSpan(btn, 2);
        grid.Children.Add(btn);
        row++;
    }

    private static void SelectByTag(ComboBox combo, object value)
    {
        foreach (ComboBoxItem item in combo.Items)
        {
            if (Equals(item.Tag, value))
            {
                combo.SelectedItem = item;
                return;
            }
        }
    }

    private static Color ParseColor(string text, Color fallback)
    {
        try { return (Color)ColorConverter.ConvertFromString(text); }
        catch { return fallback; }
    }

    // ------------------------------------------------------------------
    // Actions
    // ------------------------------------------------------------------

    private void BrowseIcon()
    {
        var dlg = new OpenFileDialog
        {
            Title = L.Current.Get("Dlg_SelectIcon"),
            Filter = "Icons & images (*.ico;*.png;*.jpg;*.jpeg;*.bmp)|*.ico;*.png;*.jpg;*.jpeg;*.bmp|All files (*.*)|*.*"
        };
        if (dlg.ShowDialog(this) == true)
            _txtIcon.Text = dlg.FileName;
    }

    private void BrowseApp()
    {
        var dlg = new OpenFileDialog
        {
            Title = L.Current.Get("Dlg_SelectFile"),
            Filter = "Executables (*.exe)|*.exe|All files (*.*)|*.*"
        };
        if (dlg.ShowDialog(this) == true)
            _txtAppPath.Text = dlg.FileName;
    }

    private void RestoreIcon()
    {
        _txtIcon.Text = string.Empty;
        SelectByTag(_cmbIconMode, WidgetIconMode.Original);
    }

    private void Save()
    {
        _item.Name = _txtName.Text.Trim();
        _item.Description = _txtDescription.Text.Trim();
        _item.CustomTooltip = _txtTooltip.Text.Trim();
        _item.CustomIconPath = _txtIcon.Text.Trim();
        _item.WidgetOpacity = Math.Clamp(_sldOpacity.Value / 100.0, 0.1, 1.0);

        if (_cmbIconMode.SelectedItem is ComboBoxItem cb && cb.Tag is WidgetIconMode mode)
            _item.WidgetIconMode = mode;

        // Update interval: empty = fall back to the global setting (null).
        if (int.TryParse(_txtInterval.Text.Trim(), out int interval) && interval >= 250)
            _item.WidgetUpdateIntervalMs = interval;
        else
            _item.WidgetUpdateIntervalMs = null;

        _item.WidgetAppPath = _txtAppPath.Text.Trim();
        _item.WidgetAppArguments = _txtAppArgs.Text.Trim();
        _item.WidgetAppWorkingDir = _txtAppWorkDir.Text.Trim();

        if (!string.IsNullOrEmpty(_item.CustomIconPath))
            _vm.IconService.InvalidateItem(_item);

        _vm.Save();
        DialogResult = true;
    }
}