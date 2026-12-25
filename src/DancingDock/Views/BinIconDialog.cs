using System.Windows;
using System.Windows.Controls;
using DancingDock.Models;
using DancingDock.Themes;
using DancingDock.ViewModels;
using Microsoft.Win32;

namespace DancingDock.Views;

/// <summary>
/// Small editor for the Recycle Bin widget's two state icons: one shown when the
/// bin is empty and one when it contains items. Colours come from the shared
/// window palette, so it matches the Settings window in light and dark mode.
/// Leaving a field empty restores the drawn default bin for that state.
/// </summary>
public class BinIconDialog : Window
{
    private readonly DockItem _item;
    private readonly MainViewModel _vm;
    private readonly TextBox _txtEmpty;
    private readonly TextBox _txtFull;

    public BinIconDialog(DockItem item, MainViewModel vm)
    {
        _item = item;
        _vm = vm;
        var loc = L.Current;

        Title = loc.Get("Widget_BinIcon_Title");
        MinWidth = 460;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        WindowTheme.Register(this);

        // Label column Auto + window sized to content: the labels are localized,
        // a fixed 130 px column truncated the longer ones (same as in the item
        // properties dialog). The field column keeps a minimum width.
        var grid = new Grid { Margin = new Thickness(16) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 220, MaxWidth = 300 });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        int row = 0;

        _txtEmpty = AddRow(grid, ref row, loc.Get("Widget_BinIconEmpty"), _item.WidgetBinIconEmptyPath, Browse);
        _txtFull = AddRow(grid, ref row, loc.Get("Widget_BinIconFull"), _item.WidgetBinIconFullPath, Browse);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 14, 0, 0)
        };
        var reset = new Button
        {
            Content = loc.Get("Widget_BinIconReset"),
            Padding = new Thickness(12, 5, 12, 5),
            Margin = new Thickness(0, 0, 8, 0),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        reset.Click += (_, _) => { _txtEmpty.Text = string.Empty; _txtFull.Text = string.Empty; };
        var ok = new Button { Content = loc.Get("OK"), IsDefault = true, Padding = new Thickness(18, 5, 18, 5), Margin = new Thickness(0, 0, 8, 0) };
        ok.Click += (_, _) => Save();
        var cancel = new Button { Content = loc.Get("Cancel"), IsCancel = true, Padding = new Thickness(18, 5, 18, 5) };
        buttons.Children.Add(reset);
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(buttons, row); Grid.SetColumn(buttons, 0); Grid.SetColumnSpan(buttons, 3);
        grid.Children.Add(buttons);

        Content = grid;
    }

    private TextBox AddRow(Grid grid, ref int row, string label, string value, Action<TextBox> browse)
    {
        // A Grid needs an explicit RowDefinition per row, otherwise every child
        // collapses onto the same (zero-height) row and overlaps.
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var lbl = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        Grid.SetRow(lbl, row); Grid.SetColumn(lbl, 0);
        grid.Children.Add(lbl);

        var txt = new TextBox { Text = value, Margin = new Thickness(0, 3, 0, 3) };
        Grid.SetRow(txt, row); Grid.SetColumn(txt, 1);
        grid.Children.Add(txt);

        var btn = new Button { Content = L.Current.Get("Props_Browse"), Margin = new Thickness(6, 3, 0, 3), Padding = new Thickness(10, 3, 10, 3) };
        btn.Click += (_, _) => browse(txt);
        Grid.SetRow(btn, row); Grid.SetColumn(btn, 2);
        grid.Children.Add(btn);

        row++;
        return txt;
    }

    private void Browse(TextBox txt)
    {
        var dlg = new OpenFileDialog
        {
            Title = L.Current.Get("Dlg_SelectIcon"),
            Filter = "Icons & images (*.ico;*.png;*.jpg;*.jpeg;*.bmp)|*.ico;*.png;*.jpg;*.jpeg;*.bmp|All files (*.*)|*.*"
        };
        if (dlg.ShowDialog(this) == true)
            txt.Text = dlg.FileName;
    }

    private void Save()
    {
        _item.WidgetBinIconEmptyPath = _txtEmpty.Text.Trim();
        _item.WidgetBinIconFullPath = _txtFull.Text.Trim();
        _vm.Save();
        DialogResult = true;
    }
}