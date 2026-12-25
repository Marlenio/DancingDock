using System.Windows;
using System.Windows.Controls;
using DancingDock.Models;
using DancingDock.Themes;
using DancingDock.ViewModels;
using Microsoft.Win32;

namespace DancingDock.Views;

/// <summary>
/// Edit dialog for a single dock item: name, target, arguments, working
/// directory, custom icon, description, click behavior, effects and size.
/// </summary>
public partial class ItemPropertiesWindow : Window
{
    private readonly DockItem _item;
    private readonly MainViewModel _vm;

    public ItemPropertiesWindow(DockItem item, MainViewModel vm)
    {
        InitializeComponent();
        // Same window palette as the Settings window (light/dark/auto).
        WindowTheme.Register(this);
        _item = item;
        _vm = vm;

        var loc = L.Current;
        Title = loc.Get("Props_Title");

        LblName.Text = loc.Get("Props_Name");
        LblTarget.Text = loc.Get("Props_Target");
        LblArguments.Text = loc.Get("Props_Arguments");
        LblWorkingDir.Text = loc.Get("Props_WorkingDir");
        LblCustomIcon.Text = loc.Get("Props_CustomIcon");
        LblDescription.Text = loc.Get("Props_Description");
        LblCustomTooltip.Text = loc.Get("Props_CustomTooltip");
        LblClickBehavior.Text = loc.Get("Props_ClickBehavior");
        LblHoverEffect.Text = loc.Get("Props_HoverEffect");
        LblLaunchEffect.Text = loc.Get("Props_LaunchEffect");
        LblCustomSize.Text = loc.Get("Props_CustomSize");
        BtnBrowseTarget.Content = loc.Get("Props_Browse");
        BtnBrowseIcon.Content = loc.Get("Props_Browse");
        ChkRunAsAdmin.Content = loc.Get("Props_RunAsAdmin");
        BtnOk.Content = loc.Get("OK");
        BtnCancel.Content = loc.Get("Cancel");

        // Click behavior options
        CmbClickBehavior.Items.Add(new ComboBoxItem { Content = loc.Get("Click_AlwaysNew"), Tag = ClickBehavior.AlwaysNewInstance });
        CmbClickBehavior.Items.Add(new ComboBoxItem { Content = loc.Get("Click_Activate"), Tag = ClickBehavior.ActivateExisting });
        CmbClickBehavior.Items.Add(new ComboBoxItem { Content = loc.Get("Click_IfNotRunning"), Tag = ClickBehavior.LaunchIfNotRunning });
        SelectByTag(CmbClickBehavior, _item.ClickBehavior);

        // Effect options
        foreach (var combo in new[] { CmbHoverEffect, CmbLaunchEffect })
        {
            foreach (HoverEffect effect in Enum.GetValues<HoverEffect>())
            {
                combo.Items.Add(new ComboBoxItem { Content = loc.Get("Effect_" + effect), Tag = effect });
            }
        }
        SelectByTag(CmbHoverEffect, _item.HoverEffect);
        SelectByTag(CmbLaunchEffect, _item.LaunchEffect);

        // Values
        TxtName.Text = _item.Name;
        TxtTarget.Text = _item.Target;
        TxtArguments.Text = _item.Arguments;
        TxtWorkingDir.Text = _item.WorkingDirectory;
        TxtCustomIcon.Text = _item.CustomIconPath;
        TxtDescription.Text = _item.Description;
        TxtCustomTooltip.Text = _item.CustomTooltip;
        ChkRunAsAdmin.IsChecked = _item.RunAsAdmin;
        TxtCustomSize.Text = _item.CustomSize?.ToString("0", System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;

        BtnBrowseTarget.Click += (_, _) => BrowseTarget();
        BtnBrowseIcon.Click += (_, _) => BrowseIcon();
        BtnOk.Click += (_, _) => Save();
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

    private void BrowseTarget()
    {
        var dlg = new OpenFileDialog
        {
            Title = L.Current.Get("Dlg_SelectFile"),
            Filter = "All files (*.*)|*.*|Executables (*.exe)|*.exe"
        };
        if (dlg.ShowDialog(this) == true)
            TxtTarget.Text = dlg.FileName;
    }

    private void BrowseIcon()
    {
        var dlg = new OpenFileDialog
        {
            Title = L.Current.Get("Dlg_SelectIcon"),
            Filter = "Icons & images (*.ico;*.png;*.jpg;*.jpeg;*.bmp)|*.ico;*.png;*.jpg;*.jpeg;*.bmp|All files (*.*)|*.*"
        };
        if (dlg.ShowDialog(this) == true)
            TxtCustomIcon.Text = dlg.FileName;
    }

    private void Save()
    {
        _item.Name = TxtName.Text.Trim();
        _item.Target = TxtTarget.Text.Trim();
        _item.Arguments = TxtArguments.Text.Trim();
        _item.WorkingDirectory = TxtWorkingDir.Text.Trim();
        _item.CustomIconPath = TxtCustomIcon.Text.Trim();
        _item.Description = TxtDescription.Text.Trim();
        _item.CustomTooltip = TxtCustomTooltip.Text.Trim();
        _item.RunAsAdmin = ChkRunAsAdmin.IsChecked == true;

        if (CmbClickBehavior.SelectedItem is ComboBoxItem cb && cb.Tag is ClickBehavior click)
            _item.ClickBehavior = click;
        if (CmbHoverEffect.SelectedItem is ComboBoxItem hb && hb.Tag is HoverEffect hover)
            _item.HoverEffect = hover;
        if (CmbLaunchEffect.SelectedItem is ComboBoxItem lb && lb.Tag is HoverEffect launch)
            _item.LaunchEffect = launch;

        // InvariantCulture (the box is filled with it too, so a comma-decimal
        // locale would otherwise silently drop a valid size) and a sane range:
        // an unbounded value makes the layout metrics explode off-screen.
        if (double.TryParse(TxtCustomSize.Text.Trim(), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out double size) && size > 0)
            _item.CustomSize = Math.Clamp(size, 16, 256);
        else
            _item.CustomSize = null;

        if (!string.IsNullOrEmpty(_item.CustomIconPath))
            _vm.IconService.InvalidateItem(_item);

        _vm.Save();
        DialogResult = true;
    }
}