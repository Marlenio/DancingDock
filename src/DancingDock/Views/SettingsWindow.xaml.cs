using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DancingDock.Configuration;
using DancingDock.Models;
using DancingDock.Rendering;
using DancingDock.Services;
using DancingDock.Themes;
using DancingDock.ViewModels;
using Microsoft.Win32;

namespace DancingDock.Views;

/// <summary>
/// Application settings window. Edits apply live to the view-model; OK saves
/// and notifies the dock, Cancel restores the latest committed snapshot.
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly MainViewModel _vm;
    private string _settingsSnapshot = "{}";
    // Deep copies keep Cancel from sharing mutable items/themes with the live state.
    private List<DockItem> _itemsSnapshot = new();
    private List<DockTheme> _customThemesSnapshot = new();
    private string _activeThemeSnapshot = "";
    private bool _loading = true;
    // Track whether the user actually touched the edge/alignment combos in this
    // window session, so Apply() never clobbers a value changed elsewhere (e.g. the
    // dock's right-click edge menu) while the settings window was open.
    private bool _edgeTouched;
    private bool _alignTouched;

    public SettingsWindow(MainViewModel vm)
    {
        InitializeComponent();
        // Light/dark palette shared with the other dialogs (Themes/Ui*.xaml).
        WindowTheme.Register(this);
        _vm = vm;

        Localize();
        LoadValues();
        WireEvents();
        _loading = false;
    }

    // ------------------------------------------------------------------
    // Localization
    // ------------------------------------------------------------------

    private void Localize()
    {
        var loc = L.Current;
        Title = loc.Get("Settings");

        TabGeneral.Header = loc.Get("Set_General");
        TabAppearance.Header = loc.Get("Set_Appearance");
        TabMagnification.Header = loc.Get("Set_Animations");
        TabPosition.Header = loc.Get("Set_Position");
        TabBehavior.Header = loc.Get("Set_Behavior");
        TabWidgets.Header = loc.Get("Set_Widgets");

        LblLanguage.Text = loc.Get("Set_Language");
        LblUiTheme.Text = loc.Get("Set_UiTheme");
        ChkAutoStart.Content = loc.Get("Set_AutoStart");
        TxtAutoStartNote.Text = loc.Get("Set_AutoStartNote");

        LblTheme.Text = loc.Get("Set_Themes");
        LblShape.Text = loc.Get("Set_Shape");
        LblIconSize.Text = loc.Get("Set_IconSize");
        LblSpacing.Text = loc.Get("Set_IconSpacing");

        LblAdaptiveBarSection.Text = loc.Get("Set_AdaptiveBarSection");
        ChkAdaptiveBar.Content = loc.Get("Set_AdaptiveBar");
        LblBarPadding.Text = loc.Get("Set_BarPadding");
        LblBarHeightMode.Text = loc.Get("Set_BarHeightMode");
        ChkBarCornerOverride.Content = loc.Get("Set_BarCornerOverride");
        LblBarCorner.Text = loc.Get("Set_BarCorner");

        LblReflectionSection.Text = loc.Get("Set_ReflectionSection");
        ChkReflectionEnabled.Content = loc.Get("Set_ReflectionEnabled");
        LblReflectionGap.Text = loc.Get("Set_ReflectionGap");
        LblReflectionWidth.Text = loc.Get("Set_ReflectionWidth");

        ChkMagnification.Content = loc.Get("Set_Magnification");
        LblMaxSize.Text = loc.Get("Set_MaxIconSize");
        LblRadius.Text = loc.Get("Set_MagRadiusItems");
        LblLift.Text = loc.Get("Set_LiftAmount");

        LblMagEngine.Text = loc.Get("Set_MagEngine");
        LblCurve.Text = loc.Get("Set_MagCurve");
        LblMaxScale.Text = loc.Get("Set_MagMaxScale");
        LblDisplacement.Text = loc.Get("Set_MagDisplacement");
        LblTrackTau.Text = loc.Get("Set_MagTrackTau");
        LblActivateTau.Text = loc.Get("Set_MagActivateTau");
        LblDeactivateTau.Text = loc.Get("Set_MagDeactivateTau");
        ChkScaleBases.Content = loc.Get("Set_MagScaleBases");
        ChkScaleReflections.Content = loc.Get("Set_MagScaleReflections");
        ChkDynamicRelayout.Content = loc.Get("Set_MagDynamicRelayout");
        ChkEdgeAnchor.Content = loc.Get("Set_MagEdgeAnchor");
        ChkLaunchGlow.Content = loc.Get("Set_MagLaunchGlow");
        LblLaunchGlowMs.Text = loc.Get("Set_MagLaunchGlowMs");
        LblEffectsSection.Text = loc.Get("Set_EffectsSection");
        TxtEffectsHint.Text = loc.Get("Set_EffectsHint");
        LblHoverEffect.Text = loc.Get("Set_HoverEffect");
        LblLaunchEffect.Text = loc.Get("Set_LaunchEffect");
        LblLaunchStrength.Text = loc.Get("Set_LaunchStrength");
        TxtLaunchStrengthHint.Text = loc.Get("Set_LaunchStrengthHint");
        ChkDiagnosticMode.Content = loc.Get("Set_MagDiagnostic");
        BtnResetMag.Content = loc.Get("Set_MagResetDefaults");

        LblEdge.Text = loc.Get("Set_Edge");
        LblAlignment.Text = loc.Get("Set_Alignment");
        LblMonitor.Text = loc.Get("Set_Monitor");
        LblDistance.Text = loc.Get("Set_Distance");
        LblOffset.Text = loc.Get("Set_Offset");

        LblDisplayMode.Text = loc.Get("Set_DisplayMode");
        ChkLiftAboveTopmost.Content = loc.Get("Set_LiftAboveTopmost");
        ChkLiftAboveTopmost.ToolTip = loc.Get("Set_LiftAboveTopmostHint");
        LblBarActivation.Text = loc.Get("Set_BarActivation");
        TxtBarActivationHint.Text = loc.Get("Set_BarActivationHint");
        LblDefaultClick.Text = loc.Get("Set_ClickBehavior");
        ChkRunningIndicator.Content = loc.Get("Set_ShowIndicator");
        ChkHideFullscreen.Content = loc.Get("Set_HideFullscreen");
        ChkAnimateAutoHide.Content = loc.Get("Set_AnimateAutoHide");
        ChkTooltips.Content = loc.Get("Set_Tooltips");
        LblTooltipDelay.Text = loc.Get("Set_TooltipDelay");
        LblTooltipOpacity.Text = loc.Get("Set_TooltipOpacity");
        LblTooltipFontSize.Text = loc.Get("Set_TooltipFontSize");
        LblTooltipFontColor.Text = loc.Get("Set_TooltipFontColor");
        LblTooltipBgColor.Text = loc.Get("Set_TooltipBgColor");
        ChkShortcutArrows.Content = loc.Get("Set_ShowShortcutArrows");
        LblShowDelay.Text = loc.Get("Set_AutoHideShowDelay");
        LblHideDelay.Text = loc.Get("Set_AutoHideHideDelay");
        LblActivationZone.Text = loc.Get("Set_AutoHideZone");

        LblWidgetInterval.Text = loc.Get("Set_WidgetInterval");
        LblData.Text = loc.Get("Set_Data");
        BtnExport.Content = loc.Get("Set_Export");
        BtnImport.Content = loc.Get("Set_Import");
        BtnReset.Content = loc.Get("Set_Reset");
        BtnClearIconCache.Content = loc.Get("Set_ClearIconCache");
        BtnApply.Content = loc.Get("Apply");
        BtnOk.Content = loc.Get("OK");
        BtnCancel.Content = loc.Get("Cancel");
    }

    // ------------------------------------------------------------------
    // Load current values
    // ------------------------------------------------------------------

    private void LoadValues()
    {
        var s = _vm.Settings;
        var loc = L.Current;

        TakeSnapshots();

        // Language
        CmbLanguage.Items.Add(new ComboBoxItem { Content = loc.Get("Set_Lang_System"), Tag = "" });
        CmbLanguage.Items.Add(new ComboBoxItem { Content = "English", Tag = "en" });
        CmbLanguage.Items.Add(new ComboBoxItem { Content = "Italiano", Tag = "it" });
        SelectByTag(CmbLanguage, s.Language);

        // UI theme
        CmbUiTheme.Items.Add(new ComboBoxItem { Content = loc.Get("Set_ThemeAuto"), Tag = "auto" });
        CmbUiTheme.Items.Add(new ComboBoxItem { Content = loc.Get("Set_ThemeLight"), Tag = "light" });
        CmbUiTheme.Items.Add(new ComboBoxItem { Content = loc.Get("Set_ThemeDark"), Tag = "dark" });
        SelectByTag(CmbUiTheme, s.UiTheme);

        ChkAutoStart.IsChecked = s.AutoStart;

        // Themes
        foreach (var theme in _vm.GetAllThemes())
        {
            var radio = new RadioButton
            {
                Content = theme.DisplayName,
                GroupName = "Themes",
                IsChecked = theme.Name == s.ActiveTheme,
                Margin = new Thickness(0, 3, 0, 3),
                Tag = theme.Name
            };
            radio.Checked += (_, _) =>
            {
                if (!_loading && radio.Tag is string name)
                    _vm.SetTheme(name);
            };
            ThemePanel.Children.Add(radio);
        }

        // Geometric shape gallery (independent from the colour theme).
        BuildShapeGallery();
        BuildShapeParamPanel();

        SldIconSize.Value = Clamp(s.IconSize, SldIconSize);
        SldSpacing.Value = Clamp(s.IconSpacing, SldSpacing);
        TxtIconSize.Text = ((int)s.IconSize).ToString();
        TxtSpacing.Text = ((int)s.IconSpacing).ToString();
        ChkShortcutArrows.IsChecked = s.ShowShortcutArrows;

        // Adaptive background
        ChkAdaptiveBar.IsChecked = s.AdaptiveBarEnabled;
        SldBarPadding.Value = Clamp(s.BarPadding, SldBarPadding);
        foreach (BarHeightMode mode in Enum.GetValues<BarHeightMode>())
        {
            string key = mode == BarHeightMode.Fixed ? "BarHeight_Fixed" : "BarHeight_Dynamic";
            CmbBarHeightMode.Items.Add(new ComboBoxItem { Content = loc.Get(key), Tag = mode });
        }
        SelectByTag(CmbBarHeightMode, s.BarHeightMode);
        bool cornerOverride = s.BarCornerRadiusOverride.HasValue;
        ChkBarCornerOverride.IsChecked = cornerOverride;
        SldBarCorner.IsEnabled = cornerOverride;
        SldBarCorner.Value = s.BarCornerRadiusOverride.HasValue
            ? Clamp(s.BarCornerRadiusOverride.Value, SldBarCorner)
            : 0;

        // Reflection: shared by every theme (AppSettings), not a theme property.
        bool reflectionOn = s.ReflectionEnabled ?? true;
        ChkReflectionEnabled.IsChecked = reflectionOn;
        SldReflectionGap.IsEnabled = reflectionOn;
        SldReflectionWidth.IsEnabled = reflectionOn;
        SldReflectionGap.Value = Clamp(s.ReflectionGap ?? 0, SldReflectionGap);
        SldReflectionWidth.Value = Clamp((s.ReflectionWidthScale ?? 1.0) * 100, SldReflectionWidth);
        TxtReflectionGap.Text = ((int)SldReflectionGap.Value).ToString();
        TxtReflectionWidth.Text = ((int)SldReflectionWidth.Value) + "%";

        ChkMagnification.IsChecked = s.MagnificationEnabled;
        SldMaxSize.Value = Clamp(s.MaxIconSize, SldMaxSize);
        SldRadius.Value = Clamp(s.MagnificationRadiusItems, SldRadius);
        SldLift.Value = Clamp(s.LiftAmount, SldLift);

        // Magnification engine
        foreach (MagnificationCurve curve in Enum.GetValues<MagnificationCurve>())
        {
            string key = curve switch
            {
                MagnificationCurve.Gaussian => "Curve_Gaussian",
                MagnificationCurve.Smoothstep => "Curve_Smoothstep",
                _ => "Curve_RaisedCosine",
            };
            CmbCurve.Items.Add(new ComboBoxItem { Content = loc.Get(key), Tag = curve });
        }
        SelectByTag(CmbCurve, s.MagnificationCurve);
        SldMaxScale.Value = Clamp(s.MagnificationMaxScale * 100, SldMaxScale);
        foreach (DisplacementLimit dl in Enum.GetValues<DisplacementLimit>())
        {
            string key = dl switch
            {
                DisplacementLimit.Minimal => "Disp_Minimal",
                DisplacementLimit.Full => "Disp_Full",
                _ => "Disp_Balanced",
            };
            CmbDisplacement.Items.Add(new ComboBoxItem { Content = loc.Get(key), Tag = dl });
        }
        SelectByTag(CmbDisplacement, s.HorizontalDisplacementLimit);
        SldTrackTau.Value = Clamp(s.TrackTauMs, SldTrackTau);
        SldActivateTau.Value = Clamp(s.ActivateTauMs, SldActivateTau);
        SldDeactivateTau.Value = Clamp(s.DeactivateTauMs, SldDeactivateTau);
        ChkScaleBases.IsChecked = s.ScaleBases;
        ChkScaleReflections.IsChecked = s.ScaleReflections;
        ChkDynamicRelayout.IsChecked = s.DynamicRelayout;
        ChkEdgeAnchor.IsChecked = s.EdgeAnchoredGrowth;
        ChkLaunchGlow.IsChecked = s.LaunchGlowEnabled;
        SldLaunchGlowMs.Value = Clamp(s.LaunchGlowMs, SldLaunchGlowMs);
        ChkDiagnosticMode.IsChecked = s.DiagnosticMode;

        // Hover / launch effects: one dock-wide pair, applied to icons and widgets.
        foreach (var combo in new[] { CmbHoverEffect, CmbLaunchEffect })
        {
            foreach (HoverEffect effect in Enum.GetValues<HoverEffect>())
                combo.Items.Add(new ComboBoxItem { Content = loc.Get("Effect_" + effect), Tag = effect });
        }
        SelectByTag(CmbHoverEffect, s.DefaultHoverEffect);
        SelectByTag(CmbLaunchEffect, s.DefaultLaunchEffect);

        // Amplitude of the launch effect: a 1..10 slider, where 5 is the size the
        // effects were always drawn with.
        SldLaunchStrength.Value = Math.Clamp(s.LaunchEffectStrength,
            AppSettings.LaunchEffectStrengthMin, AppSettings.LaunchEffectStrengthMax);

        UpdateSliderLabels();

        // Position
        foreach (DockEdge edge in Enum.GetValues<DockEdge>())
            CmbEdge.Items.Add(new ComboBoxItem { Content = loc.Get("Edge_" + edge), Tag = edge });
        SelectByTag(CmbEdge, s.Edge);

        foreach (DockAlignment align in Enum.GetValues<DockAlignment>())
            CmbAlignment.Items.Add(new ComboBoxItem { Content = loc.Get("Align_" + align), Tag = align });
        SelectByTag(CmbAlignment, s.Alignment);

        CmbMonitor.Items.Add(new ComboBoxItem { Content = loc.Get("Set_MonitorPrimary"), Tag = "" });
        foreach (var monitor in _vm.MonitorService.GetMonitors())
        {
            var label = $"{monitor.DeviceName}  ({monitor.Bounds.Width}×{monitor.Bounds.Height} @ {monitor.Dpi / 96.0:0.##}x)";
            CmbMonitor.Items.Add(new ComboBoxItem { Content = label, Tag = monitor.DeviceName });
        }
        SelectByTag(CmbMonitor, s.MonitorName);

        SldDistance.Value = Clamp(s.EdgeDistance, SldDistance);
        TxtDistance.Text = s.EdgeDistance.ToString();
        TxtOffset.Text = s.Offset.ToString();

        // Behavior
        foreach (DisplayMode mode in Enum.GetValues<DisplayMode>())
            CmbDisplayMode.Items.Add(new ComboBoxItem { Content = loc.Get("Mode_" + mode), Tag = mode });
        SelectByTag(CmbDisplayMode, s.DisplayMode);
        ChkLiftAboveTopmost.IsChecked = s.LiftAboveTopmost;
        SyncLiftAboveTopmostEnabled();

        foreach (BarActivationMode mode in Enum.GetValues<BarActivationMode>())
            CmbBarActivation.Items.Add(new ComboBoxItem { Content = loc.Get("Activation_" + mode), Tag = mode });
        SelectByTag(CmbBarActivation, s.BarActivationMode);

        foreach (ClickBehavior behavior in Enum.GetValues<ClickBehavior>())
        {
            string key = behavior switch
            {
                ClickBehavior.AlwaysNewInstance => "Click_AlwaysNew",
                ClickBehavior.ActivateExisting => "Click_Activate",
                _ => "Click_IfNotRunning"
            };
            CmbDefaultClick.Items.Add(new ComboBoxItem { Content = loc.Get(key), Tag = behavior });
        }
        SelectByTag(CmbDefaultClick, s.DefaultClickBehavior);

        ChkRunningIndicator.IsChecked = s.ShowRunningIndicator;
        ChkHideFullscreen.IsChecked = s.HideOnFullscreen;
        ChkAnimateAutoHide.IsChecked = s.AnimateAutoHide;
        ChkTooltips.IsChecked = s.TooltipsEnabled;
        TxtTooltipDelay.Text = s.TooltipDelayMs.ToString();
        SldTooltipOpacity.Value = Clamp(s.TooltipOpacity * 100, SldTooltipOpacity);
        TxtTooltipOpacity.Text = ((int)SldTooltipOpacity.Value) + "%";
        // InvariantCulture: the box is parsed with InvariantCulture too, so a
        // comma-decimal locale (it-IT) must not round-trip into an unparseable value.
        TxtTooltipFontSize.Text = s.TooltipFontSize.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
        TxtTooltipFontColor.Text = s.TooltipFontColor;
        BtnTooltipFontColor.Background = new SolidColorBrush(ParseColorOr(s.TooltipFontColor, Color.FromRgb(0xF2, 0xF5, 0xF9)));
        TxtTooltipBgColor.Text = s.TooltipBackgroundColor;
        BtnTooltipBgColor.Background = new SolidColorBrush(ParseColorOr(s.TooltipBackgroundColor, Color.FromRgb(0x1E, 0x24, 0x2C)));
        TxtShowDelay.Text = s.AutoHideShowDelayMs.ToString();
        TxtHideDelay.Text = s.AutoHideHideDelayMs.ToString();
        TxtActivationZone.Text = s.AutoHideActivationZone.ToString();

        SldWidgetInterval.Value = Clamp(s.WidgetUpdateIntervalMs, SldWidgetInterval);
        TxtWidgetInterval.Text = s.WidgetUpdateIntervalMs + " ms";

        TxtConfigPath.Text = _vm.ConfigService.ConfigFilePath;
    }

    /// <summary>Rebuilds the dynamic controls after an import or snapshot restore.</summary>
    private void ReloadValues()
    {
        bool wasLoading = _loading;
        _loading = true;
        try
        {
            foreach (var combo in new[]
            {
                CmbLanguage, CmbUiTheme, CmbBarHeightMode, CmbCurve, CmbDisplacement,
                CmbHoverEffect, CmbLaunchEffect, CmbEdge, CmbAlignment, CmbMonitor,
                CmbDisplayMode, CmbBarActivation, CmbDefaultClick
            })
                combo.Items.Clear();
            ThemePanel.Children.Clear();
            _edgeTouched = false;
            _alignTouched = false;

            Localize();
            LoadValues();
            WindowTheme.ApplySetting(_vm.Settings.UiTheme);
            TakeSnapshots();
        }
        finally
        {
            _loading = wasLoading;
        }
    }

    private static double Clamp(double value, Slider slider)
        => Math.Clamp(value, slider.Minimum, slider.Maximum);

    private static Color ParseColorOr(string text, Color fallback)
    {
        try { return (Color)ColorConverter.ConvertFromString(text); }
        catch { return fallback; }
    }

    private static void SelectByTag(ComboBox combo, object value)
    {
        foreach (ComboBoxItem item in combo.Items)
        {
            if (Equals(item.Tag?.ToString() ?? string.Empty, value?.ToString() ?? string.Empty)
                || Equals(item.Tag, value))
            {
                combo.SelectedItem = item;
                return;
            }
        }
    }

    /// <summary>
    /// Tag of the selected item of the "Window theme" combo ("auto" / "light" /
    /// "dark"), falling back to "auto" when nothing is selected yet.
    /// </summary>
    private static string ThemeTag(ComboBox combo)
        => combo.SelectedItem is ComboBoxItem item
            ? item.Tag?.ToString() ?? WindowTheme.SettingAuto
            : WindowTheme.SettingAuto;

    private void UpdateSliderLabels()
    {
        TxtIconSize.Text = ((int)SldIconSize.Value).ToString();
        TxtSpacing.Text = ((int)SldSpacing.Value).ToString();
        TxtDistance.Text = ((int)SldDistance.Value).ToString();
        TxtBarPadding.Text = ((int)SldBarPadding.Value).ToString();
        TxtBarCorner.Text = ((int)SldBarCorner.Value).ToString();
        TxtReflectionGap.Text = ((int)SldReflectionGap.Value).ToString();
        TxtReflectionWidth.Text = ((int)SldReflectionWidth.Value) + "%";
        TxtMaxSize.Text = ((int)SldMaxSize.Value).ToString();
        TxtRadius.Text = SldRadius.Value.ToString("0.0") + "×";
        TxtLift.Text = ((int)SldLift.Value).ToString();
        TxtWidgetInterval.Text = ((int)SldWidgetInterval.Value) + " ms";
        TxtTooltipOpacity.Text = ((int)SldTooltipOpacity.Value) + "%";
        TxtMaxScale.Text = ((int)SldMaxScale.Value) + "%";
        TxtTrackTau.Text = ((int)SldTrackTau.Value) + " ms";
        TxtActivateTau.Text = ((int)SldActivateTau.Value) + " ms";
        TxtDeactivateTau.Text = ((int)SldDeactivateTau.Value) + " ms";
        TxtLaunchGlowMs.Text = ((int)SldLaunchGlowMs.Value) + " ms";
        TxtLaunchStrength.Text = ((int)SldLaunchStrength.Value).ToString();
    }

    // ------------------------------------------------------------------
    // Events
    // ------------------------------------------------------------------

    /// <summary>
    /// "Lift the bar above always-on-top windows" only means anything in the "Always
    /// visible" mode: the other modes already own the topmost band (or hide the dock),
    /// so the option is disabled there — with a tooltip saying why — instead of sitting
    /// there silently doing nothing. The stored value is kept, so switching back to
    /// "Always visible" restores the user's choice.
    /// </summary>
    private void SyncLiftAboveTopmostEnabled()
    {
        bool alwaysVisible = CmbDisplayMode.SelectedItem is ComboBoxItem item
                             && item.Tag is DisplayMode mode
                             && mode == DisplayMode.AlwaysVisible;
        ChkLiftAboveTopmost.IsEnabled = alwaysVisible;
        ChkLiftAboveTopmost.ToolTip = L.Current.Get(
            alwaysVisible ? "Set_LiftAboveTopmostHint" : "Set_LiftAboveTopmostDisabledHint");

        // Bringing the bar back to the front is the same story: the other display
        // modes already keep it on top or hide it, so the choice would do nothing.
        CmbBarActivation.IsEnabled = alwaysVisible;
        TxtBarActivationHint.Text = L.Current.Get(
            alwaysVisible ? "Set_BarActivationHint" : "Set_BarActivationDisabledHint");
    }

    private void WireEvents()
    {
        foreach (var slider in new[] { SldIconSize, SldSpacing, SldMaxSize, SldRadius, SldLift, SldWidgetInterval, SldTooltipOpacity })
            slider.ValueChanged += (_, _) => { if (!_loading) UpdateSliderLabels(); };

        // Edge distance: gap in pixels between the dock and the work-area edge.
        // The dock is always kept inside the work area, so the value cannot go
        // below zero. Applied on Save/Apply.
        SldDistance.ValueChanged += (_, _) => { if (!_loading) { UpdateSliderLabels(); ApplyLive(); } };

        // Remember whether the user touched the position combos so Apply() only writes
        // them when they were actually changed in this session.
        CmbEdge.SelectionChanged += (_, _) => { if (!_loading) { _edgeTouched = true; ApplyLive(); } };
        CmbAlignment.SelectionChanged += (_, _) => { if (!_loading) { _alignTouched = true; ApplyLive(); } };

        // The "lift above always-on-top" option only applies to "Always visible".
        CmbDisplayMode.SelectionChanged += (_, _) => { if (!_loading) SyncLiftAboveTopmostEnabled(); };

        // Window theme: applied the moment it is picked, so the change is visible
        // on this window (and on any other open dialog) without pressing Apply.
        // Cancel reverts it through the settings snapshot.
        CmbUiTheme.SelectionChanged += (_, _) =>
        {
            if (_loading) return;
            _vm.Settings.UiTheme = ThemeTag(CmbUiTheme);
            WindowTheme.ApplySetting(_vm.Settings.UiTheme);
        };

        // Appearance sliders apply in real time so the running dock updates live.
        foreach (var slider in new[] { SldIconSize, SldSpacing, SldMaxSize, SldLift })
            slider.ValueChanged += (_, _) => { if (!_loading) ApplyLive(); };

        // Magnification engine controls: live preview on the running dock.
        foreach (var slider in new[] { SldTrackTau, SldActivateTau, SldDeactivateTau, SldLaunchGlowMs, SldMaxScale })
        {
            slider.ValueChanged += (_, _) =>
            {
                if (_loading) return;
                UpdateSliderLabels();
                ApplyEngineSettings();
                _vm.RaiseMagnificationPreview();
            };
        }
        CmbCurve.SelectionChanged += (_, _) => { if (!_loading) { ApplyEngineSettings(); _vm.RaiseMagnificationPreview(); } };
        CmbDisplacement.SelectionChanged += (_, _) => { if (!_loading) { ApplyEngineSettings(); _vm.RaiseMagnificationPreview(); } };
        CmbHoverEffect.SelectionChanged += (_, _) => { if (!_loading) ApplyEffectSettings(); };
        CmbLaunchEffect.SelectionChanged += (_, _) => { if (!_loading) ApplyEffectSettings(); };
        // The launch-effect amplitude is read by the render loop on every click, so
        // the slider takes effect immediately — the next click shows the new size.
        SldLaunchStrength.ValueChanged += (_, _) => { if (!_loading) { UpdateSliderLabels(); ApplyEffectSettings(); } };
        CmbBarActivation.SelectionChanged += (_, _) =>
        {
            if (_loading) return;
            if (CmbBarActivation.SelectedItem is ComboBoxItem ba && ba.Tag is BarActivationMode mode)
            {
                _vm.Settings.BarActivationMode = mode;
                _vm.SaveDebounced();
            }
        };
        foreach (var chk in new[] { ChkScaleBases, ChkScaleReflections, ChkDynamicRelayout, ChkEdgeAnchor, ChkLaunchGlow, ChkDiagnosticMode })
            chk.Checked += (_, _) => { if (!_loading) { ApplyEngineSettings(); _vm.RaiseMagnificationPreview(); } };
        foreach (var chk in new[] { ChkScaleBases, ChkScaleReflections, ChkDynamicRelayout, ChkEdgeAnchor, ChkLaunchGlow, ChkDiagnosticMode })
            chk.Unchecked += (_, _) => { if (!_loading) { ApplyEngineSettings(); _vm.RaiseMagnificationPreview(); } };

        // Adaptive background controls: live preview on the running dock.
        ChkAdaptiveBar.Checked += (_, _) => { if (!_loading) { ApplyBarSettings(); _vm.RaiseMagnificationPreview(); } };
        ChkAdaptiveBar.Unchecked += (_, _) => { if (!_loading) { ApplyBarSettings(); _vm.RaiseMagnificationPreview(); } };
        SldBarPadding.ValueChanged += (_, _) => { if (!_loading) { UpdateSliderLabels(); ApplyBarSettings(); _vm.RaiseMagnificationPreview(); } };
        CmbBarHeightMode.SelectionChanged += (_, _) => { if (!_loading) { ApplyBarSettings(); _vm.RaiseMagnificationPreview(); } };
        ChkBarCornerOverride.Checked += (_, _) => { if (!_loading) { SldBarCorner.IsEnabled = true; ApplyBarSettings(); _vm.RaiseMagnificationPreview(); } };
        ChkBarCornerOverride.Unchecked += (_, _) => { if (!_loading) { SldBarCorner.IsEnabled = false; ApplyBarSettings(); _vm.RaiseMagnificationPreview(); } };
        SldBarCorner.ValueChanged += (_, _) => { if (!_loading) { UpdateSliderLabels(); ApplyBarSettings(); _vm.RaiseMagnificationPreview(); } };

        // Reflection sliders: live preview on the running dock (icons + widgets).
        SldReflectionGap.ValueChanged += (_, _) => { if (!_loading) { UpdateSliderLabels(); ApplyReflectionSettings(); } };
        SldReflectionWidth.ValueChanged += (_, _) => { if (!_loading) { UpdateSliderLabels(); ApplyReflectionSettings(); } };
        ChkReflectionEnabled.Checked += (_, _) => { if (!_loading) { SldReflectionGap.IsEnabled = true; SldReflectionWidth.IsEnabled = true; ApplyReflectionSettings(); } };
        ChkReflectionEnabled.Unchecked += (_, _) => { if (!_loading) { SldReflectionGap.IsEnabled = false; SldReflectionWidth.IsEnabled = false; ApplyReflectionSettings(); } };

        BtnResetMag.Click += (_, _) => ResetMagnificationDefaults();

        BtnApply.Click += (_, _) => { Apply(); };
        BtnOk.Click += (_, _) => { if (Apply()) Close(); };
        BtnCancel.Click += (_, _) => RestoreSnapshot();

        BtnExport.Click += (_, _) => Export();
        BtnImport.Click += (_, _) => Import();
        BtnReset.Click += (_, _) => ResetSettings();
        BtnClearIconCache.Click += BtnClearIconCache_Click;
    }

    /// <summary>
    /// Opens a small dialog to edit the tooltip font color (hex, e.g. #F2F5F9).
    /// Interim solution until the full ARGB color picker replaces it.
    /// </summary>
    private void BtnTooltipFontColor_Click(object sender, RoutedEventArgs e)
        => EditColorDialog("Set_TooltipFontColor", TxtTooltipFontColor, BtnTooltipFontColor);

    private void BtnTooltipBgColor_Click(object sender, RoutedEventArgs e)
        => EditColorDialog("Set_TooltipBgColor", TxtTooltipBgColor, BtnTooltipBgColor);

    /// <summary>
    /// Opens a small dialog to edit a hex/ARGB color. Accepts #RGB, #RRGGBB and
    /// #AARRGGBB; pure black (#000000 / #FF000000) is a valid opaque color and
    /// is never treated as "no color".
    /// </summary>
    private void EditColorDialog(string labelKey, TextBox target, Button swatch)
    {
        var dialog = new InputDialog(L.Current.Get(labelKey), target.Text)
        {
            Owner = this
        };
        if (dialog.ShowDialog() == true)
        {
            string text = dialog.ResultText.Trim();
            try
            {
                var color = (Color)ColorConverter.ConvertFromString(text);
                target.Text = text;
                swatch.Background = new SolidColorBrush(color);
            }
            catch
            {
                // Invalid color: keep the previous value.
            }
        }
    }

    /// <summary>
    /// Regenerates the icon cache (spec §9): deletes every cached bitmap so all
    /// dock icons are re-extracted at the highest available resolution on the
    /// next rebuild, without removing or re-adding the items.
    /// </summary>
    private void BtnClearIconCache_Click(object sender, RoutedEventArgs e)
    {
        _vm.IconService.ClearCache();
        // Rebuild the dock so the icons are re-extracted immediately.
        _vm.RaiseSettingsChanged();
        Logger.Info("Icon cache cleared; icons will be re-extracted.");
    }

    /// <summary>Copies the engine controls into the live settings object.</summary>
    private void ApplyEngineSettings()
    {
        var s = _vm.Settings;
        s.MagnificationRadiusItems = SldRadius.Value;
        if (CmbCurve.SelectedItem is ComboBoxItem ci && ci.Tag is MagnificationCurve curve)
            s.MagnificationCurve = curve;
        s.MagnificationMaxScale = SldMaxScale.Value / 100.0;
        if (CmbDisplacement.SelectedItem is ComboBoxItem di && di.Tag is DisplacementLimit dl)
            s.HorizontalDisplacementLimit = dl;
        s.TrackTauMs = SldTrackTau.Value;
        s.ActivateTauMs = SldActivateTau.Value;
        s.DeactivateTauMs = SldDeactivateTau.Value;
        s.ScaleBases = ChkScaleBases.IsChecked == true;
        s.ScaleReflections = ChkScaleReflections.IsChecked == true;
        s.DynamicRelayout = ChkDynamicRelayout.IsChecked == true;
        s.EdgeAnchoredGrowth = ChkEdgeAnchor.IsChecked == true;
        s.LaunchGlowEnabled = ChkLaunchGlow.IsChecked == true;
        s.LaunchGlowMs = (int)SldLaunchGlowMs.Value;
        s.DiagnosticMode = ChkDiagnosticMode.IsChecked == true;
    }

    /// <summary>
    /// Copies the hover/launch effect pickers into the live settings object. The
    /// render loop reads them for every icon and widget, so the next hover or click
    /// already uses the new choice — no Apply needed.
    /// </summary>
    private void ApplyEffectSettings()
    {
        var s = _vm.Settings;
        if (CmbHoverEffect.SelectedItem is ComboBoxItem hb && hb.Tag is HoverEffect hover)
            s.DefaultHoverEffect = hover;
        if (CmbLaunchEffect.SelectedItem is ComboBoxItem lb && lb.Tag is HoverEffect launch)
            s.DefaultLaunchEffect = launch;
        s.LaunchEffectStrength = (int)Math.Clamp(SldLaunchStrength.Value,
            AppSettings.LaunchEffectStrengthMin, AppSettings.LaunchEffectStrengthMax);
        _vm.SaveDebounced();
    }

    /// <summary>Copies the adaptive-background controls into the live settings object.</summary>
    private void ApplyBarSettings()
    {
        var s = _vm.Settings;
        s.AdaptiveBarEnabled = ChkAdaptiveBar.IsChecked == true;
        s.BarPadding = SldBarPadding.Value;
        if (CmbBarHeightMode.SelectedItem is ComboBoxItem hi && hi.Tag is BarHeightMode mode)
            s.BarHeightMode = mode;
        s.BarCornerRadiusOverride = ChkBarCornerOverride.IsChecked == true ? SldBarCorner.Value : (double?)null;
    }

    // ------------------------------------------------------------------
    // Geometric shape gallery (independent from the colour theme)
    // ------------------------------------------------------------------

    private readonly List<(DockShape Shape, Border Frame)> _shapeFrames = new();

    /// <summary>
    /// Builds the gallery of shape previews. Each card shows a live mini
    /// rendering produced by the same geometry builder the dock uses, so the
    /// gallery always matches the real look.
    /// </summary>
    private void BuildShapeGallery()
    {
        ShapeGallery.Children.Clear();
        _shapeFrames.Clear();
        var loc = L.Current;
        var theme = _vm.ActiveTheme;

        foreach (DockShape shape in Enum.GetValues<DockShape>())
        {
            var preview = CreateShapePreview(shape, theme);
            var label = new TextBlock
            {
                Text = loc.Get(DockShapeSettings.LocalizationKey(shape)),
                FontSize = 11,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 3, 0, 0),
            };

            var frame = new Border
            {
                BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(6),
                Margin = new Thickness(0, 0, 8, 8),
                Child = new StackPanel { Children = { preview, label } },
            };
            // Palette keys, not SystemColors: the cards repaint when the window
            // theme switches between light and dark.
            frame.SetResourceReference(Border.BackgroundProperty, WindowTheme.CardBackgroundKey);

            var captured = shape;
            frame.MouseLeftButtonUp += (_, _) => SelectShape(captured);

            _shapeFrames.Add((shape, frame));
            ShapeGallery.Children.Add(frame);
        }

        HighlightSelectedShape();
    }

    private void HighlightSelectedShape()
    {
        foreach (var (shape, frame) in _shapeFrames)
        {
            bool selected = shape == _vm.Settings.ActiveShape;
            frame.SetResourceReference(Border.BorderBrushProperty, selected
                ? WindowTheme.CardBorderSelectedKey
                : WindowTheme.CardBorderKey);
        }
    }

    /// <summary>
    /// A small live preview of the shape, drawn with the dock's own geometry
    /// builder (spec §7: gallery of previews of the available shapes).
    /// </summary>
    private ShapeSurface CreateShapePreview(DockShape shape, DockTheme theme)
    {
        var surface = new ShapeSurface { Width = 72, Height = 34 };
        var spans = new List<(double, double)>
        {
            (10, 26), (30, 46), (50, 66),
        };
        var drawing = ShapeGeometryBuilder.Build(new ShapeGeometryBuilder.BuildInput
        {
            Shape = shape,
            Params = _vm.Settings.ShapeParams,
            Rect = new BarGeometryCalculator.BarRect(6, 4, 60, 14),
            SlotSpans = spans,
            BandCrossStart = 4,
            BandCrossEnd = 18,
            IsHorizontal = true,
            Theme = theme,
        });
        surface.SetDrawing(drawing);
        return surface;
    }

    private void SelectShape(DockShape shape)
    {
        if (_loading) return;
        _vm.Settings.ActiveShape = shape;
        HighlightSelectedShape();
        BuildShapeParamPanel();
        // Live preview on the running dock, no restart (spec §7).
        _vm.RaiseSettingsChanged();
    }

    /// <summary>
    /// Rebuilds the parameter sliders, showing only the parameters relevant to
    /// the selected shape (spec §6). Changes apply live to the running dock.
    /// </summary>
    private void BuildShapeParamPanel()
    {
        ShapeParamsPanel.Children.Clear();
        var loc = L.Current;
        var shape = _vm.Settings.ActiveShape;

        foreach (var def in DockShapeSettings.RelevantParameters(shape))
        {
            double value = _vm.Settings.ShapeParams.Get(def.Id);
            double sliderValue = def.Percent ? value * 100.0 : value;
            // Honour the declared Min/Max for percent parameters too (scaled by
            // 100): dropping them let "Opacity" reach 0 and make the bar invisible.
            double min = def.Percent ? def.Min * 100.0 : def.Min;
            double max = def.Percent ? def.Max * 100.0 : def.Max;

            var valueText = new TextBlock
            {
                Width = 48,
                TextAlignment = TextAlignment.Right,
                Text = def.Percent ? ((int)sliderValue) + "%" : ((int)sliderValue).ToString(),
            };
            DockPanel.SetDock(valueText, Dock.Right);
            var label = new TextBlock
            {
                Text = loc.Get(def.LabelKey),
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0),
            };
            var slider = new Slider
            {
                Minimum = min,
                Maximum = max,
                TickFrequency = def.Percent ? 5 : def.Step,
                Value = Math.Clamp(sliderValue, min, max),
                VerticalAlignment = VerticalAlignment.Center,
            };

            string id = def.Id;
            bool percent = def.Percent;
            slider.ValueChanged += (_, _) =>
            {
                if (_loading) return;
                valueText.Text = percent ? ((int)slider.Value) + "%" : ((int)slider.Value).ToString();
                _vm.Settings.ShapeParams.Set(id, percent ? slider.Value / 100.0 : slider.Value);
                // Shape changes rebuild the whole dock visuals; dragging a slider
                // fires on every step, so coalesce the rebuilds instead of
                // rebuilding on each tick.
                QueueShapeParamsRebuild();
            };

            var panel = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            panel.Children.Add(valueText);
            panel.Children.Add(label);
            panel.Children.Add(slider);
            ShapeParamsPanel.Children.Add(panel);
        }
    }

    // Coalesces shape-parameter rebuilds: dragging a slider would otherwise
    // rebuild the whole dock visual tree on every value step.
    private System.Windows.Threading.DispatcherTimer? _shapeParamsDebounce;

    private void QueueShapeParamsRebuild()
    {
        _shapeParamsDebounce ??= new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(150)
        };
        _shapeParamsDebounce.Stop();
        _shapeParamsDebounce.Tick -= OnShapeParamsDebounceTick;
        _shapeParamsDebounce.Tick += OnShapeParamsDebounceTick;
        _shapeParamsDebounce.Start();
    }

    private void OnShapeParamsDebounceTick(object? sender, EventArgs e)
    {
        _shapeParamsDebounce?.Stop();
        _vm.RaiseSettingsChanged();
    }

    protected override void OnClosed(EventArgs e)
    {
        _shapeParamsDebounce?.Stop();
        base.OnClosed(e);
    }

    /// <summary>
    /// Writes the reflection enable toggle and gap/width sliders into the shared
    /// reflection settings, which every theme reads, so the running dock picks the
    /// values up live for both icons and widgets and no theme switch changes them.
    /// </summary>
    private void ApplyReflectionSettings()
    {
        // Dragging a slider fires this on every value change, so the disk write is
        // coalesced by SaveDebounced.
        _vm.SetSharedReflection(
            ChkReflectionEnabled.IsChecked == true,
            SldReflectionGap.Value,
            SldReflectionWidth.Value / 100.0);
        _vm.SaveDebounced();
    }

    private void ResetMagnificationDefaults()
    {
        var s = _vm.Settings;
        s.MagnificationRadiusItems = 1.7;
        s.MagnificationMaxScale = 1.55;
        s.HorizontalDisplacementLimit = DisplacementLimit.Balanced;
        s.MagnificationCurve = MagnificationCurve.RaisedCosine;
        s.TrackTauMs = 30;
        s.ActivateTauMs = 50;
        s.DeactivateTauMs = 75;
        s.ScaleBases = true;
        s.ScaleReflections = true;
        s.DynamicRelayout = true;
        s.EdgeAnchoredGrowth = true;
        s.LaunchGlowEnabled = true;
        s.LaunchGlowMs = 700;

        SldRadius.Value = 1.7;
        SelectByTag(CmbCurve, s.MagnificationCurve);
        SldMaxScale.Value = 155;
        SelectByTag(CmbDisplacement, s.HorizontalDisplacementLimit);
        SldTrackTau.Value = 30;
        SldActivateTau.Value = 50;
        SldDeactivateTau.Value = 75;
        ChkScaleBases.IsChecked = true;
        ChkScaleReflections.IsChecked = true;
        ChkDynamicRelayout.IsChecked = true;
        ChkEdgeAnchor.IsChecked = true;
        ChkLaunchGlow.IsChecked = true;
        SldLaunchGlowMs.Value = 700;

        UpdateSliderLabels();
        _vm.RaiseMagnificationPreview();
    }

    private bool Apply()
    {
        var s = _vm.Settings;

        s.Language = CmbLanguage.SelectedItem is ComboBoxItem li ? li.Tag?.ToString() ?? "" : "";
        s.UiTheme = ThemeTag(CmbUiTheme);
        WindowTheme.ApplySetting(s.UiTheme);
        s.AutoStart = ChkAutoStart.IsChecked == true;

        s.IconSize = SldIconSize.Value;
        s.IconSpacing = SldSpacing.Value;
        ApplyBarSettings();
        ApplyReflectionSettings();

        s.MagnificationEnabled = ChkMagnification.IsChecked == true;
        s.MaxIconSize = SldMaxSize.Value;
        s.LiftAmount = SldLift.Value;
        ApplyEngineSettings();
        ApplyEffectSettings();

        // Only write edge/alignment when the user actually changed them here, so a
        // value set elsewhere (dock right-click menu) is not reverted by a stale combo.
        if (_edgeTouched && CmbEdge.SelectedItem is ComboBoxItem ei && ei.Tag is DockEdge edge) s.Edge = edge;
        if (_alignTouched && CmbAlignment.SelectedItem is ComboBoxItem ai && ai.Tag is DockAlignment align) s.Alignment = align;
        if (CmbMonitor.SelectedItem is ComboBoxItem mi) s.MonitorName = mi.Tag?.ToString() ?? "";
        // The distance range the Position tab offers: -10 (a sliver tucked past the
        // edge) up to 300 px away from it.
        if (int.TryParse(TxtDistance.Text, out int distance))
            s.EdgeDistance = Math.Clamp(distance, AppSettings.EdgeDistanceMin, AppSettings.EdgeDistanceMax);
        // Clamp like EdgeDistance: an unbounded typed Offset can move the dock
        // entirely off-screen with no way back except editing config.json.
        if (int.TryParse(TxtOffset.Text, out int offset)) s.Offset = Math.Clamp(offset, -4000, 4000);

        if (CmbDisplayMode.SelectedItem is ComboBoxItem di && di.Tag is DisplayMode mode) s.DisplayMode = mode;
        s.LiftAboveTopmost = ChkLiftAboveTopmost.IsChecked == true;
        if (CmbBarActivation.SelectedItem is ComboBoxItem ba && ba.Tag is BarActivationMode activation)
            s.BarActivationMode = activation;
        if (CmbDefaultClick.SelectedItem is ComboBoxItem ci && ci.Tag is ClickBehavior click) s.DefaultClickBehavior = click;
        s.ShowRunningIndicator = ChkRunningIndicator.IsChecked == true;
        s.HideOnFullscreen = ChkHideFullscreen.IsChecked == true;
        s.AnimateAutoHide = ChkAnimateAutoHide.IsChecked == true;
        s.TooltipsEnabled = ChkTooltips.IsChecked == true;
        if (int.TryParse(TxtTooltipDelay.Text, out int tipDelay)) s.TooltipDelayMs = Math.Max(0, tipDelay);
        s.TooltipOpacity = Math.Clamp(SldTooltipOpacity.Value / 100.0, 0.2, 1.0);
        if (double.TryParse(TxtTooltipFontSize.Text, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out double tipFontSize))
            s.TooltipFontSize = Math.Clamp(tipFontSize, 8, 24);
        if (!string.IsNullOrWhiteSpace(TxtTooltipFontColor.Text))
        {
            try { s.TooltipFontColor = ((Color)ColorConverter.ConvertFromString(TxtTooltipFontColor.Text.Trim())).ToString(); }
            catch { /* keep previous color */ }
        }
        if (!string.IsNullOrWhiteSpace(TxtTooltipBgColor.Text))
        {
            try { s.TooltipBackgroundColor = ((Color)ColorConverter.ConvertFromString(TxtTooltipBgColor.Text.Trim())).ToString(); }
            catch { /* keep previous color */ }
        }
        s.ShowShortcutArrows = ChkShortcutArrows.IsChecked == true;
        if (int.TryParse(TxtShowDelay.Text, out int showDelay)) s.AutoHideShowDelayMs = Math.Max(0, showDelay);
        if (int.TryParse(TxtHideDelay.Text, out int hideDelay)) s.AutoHideHideDelayMs = Math.Max(0, hideDelay);
        if (int.TryParse(TxtActivationZone.Text, out int zone)) s.AutoHideActivationZone = Math.Max(0, zone);

        s.WidgetUpdateIntervalMs = (int)SldWidgetInterval.Value;

        // Language switch takes effect immediately.
        _vm.Loc.SetLanguage(s.Language);

        // Autostart registry entry.
        ApplyAutoStart(s.AutoStart);

        try
        {
            _vm.Save();
        }
        catch
        {
            // MainViewModel.Save reports the error and rethrows. Do not notify or
            // take a committed snapshot as though the apply had succeeded.
            return false;
        }

        _vm.RaiseSettingsChanged();
        TakeSnapshots(); // committed: Cancel now reverts only later changes
        return true;
    }

    /// <summary>
    /// Applies the current UI values to the live settings and refreshes the running
    /// dock immediately (no save), so changes appear in real time while adjusting.
    /// Edge/alignment are only written when the user touched them, to avoid clobbering
    /// a value changed elsewhere while this window is open.
    /// </summary>
    private void ApplyLive()
    {
        var s = _vm.Settings;
        s.IconSize = SldIconSize.Value;
        s.IconSpacing = SldSpacing.Value;
        s.MaxIconSize = SldMaxSize.Value;
        s.LiftAmount = SldLift.Value;
        if (_edgeTouched && CmbEdge.SelectedItem is ComboBoxItem ei && ei.Tag is DockEdge edge) s.Edge = edge;
        if (_alignTouched && CmbAlignment.SelectedItem is ComboBoxItem ai && ai.Tag is DockAlignment align) s.Alignment = align;
        if (int.TryParse(TxtDistance.Text, out int d))
            s.EdgeDistance = Math.Clamp(d, AppSettings.EdgeDistanceMin, AppSettings.EdgeDistanceMax);
        if (int.TryParse(TxtOffset.Text, out int o)) s.Offset = Math.Clamp(o, -4000, 4000);
        _vm.RaiseSettingsChanged();
    }

    /// <summary>
    /// Captures a deep, revertable state: settings, items, custom themes and the
    /// active theme name. Taken at open time, after Apply, import and snapshot
    /// restore, so Cancel only reverts what has changed since the last commit.
    /// </summary>
    private void TakeSnapshots()
    {
        _settingsSnapshot = JsonSerializer.Serialize(_vm.Settings);
        _itemsSnapshot = _vm.Items.Select(item => item.Clone()).ToList();
        _customThemesSnapshot = _vm.Config.CustomThemes.Select(theme => theme.Clone()).ToList();
        _activeThemeSnapshot = _vm.Settings.ActiveTheme;
    }

    private void RestoreItems(IReadOnlyList<DockItem> snapshot)
    {
        var current = _vm.Items.ToList();
        var used = new HashSet<DockItem>();
        var restored = new List<DockItem>(snapshot.Count);

        foreach (var saved in snapshot)
        {
            var existing = current.FirstOrDefault(item => !used.Contains(item) && item.Id == saved.Id);
            if (existing == null)
            {
                restored.Add(saved.Clone());
                continue;
            }

            existing.CopyFrom(saved);
            used.Add(existing);
            restored.Add(existing);
        }

        // Prepare the complete list before changing the observable collection.
        _vm.Items.Clear();
        foreach (var item in restored) _vm.Items.Add(item);
        _vm.Config.Items = _vm.Items.ToList();
        _vm.RunningAppService.SetItems(_vm.Items);
    }

    private void RestoreThemes(IReadOnlyList<DockTheme> snapshot)
    {
        var current = _vm.Config.CustomThemes.ToList();
        var used = new HashSet<DockTheme>();
        var restored = new List<DockTheme>(snapshot.Count);

        foreach (var saved in snapshot)
        {
            var existing = current.FirstOrDefault(theme => !used.Contains(theme)
                && string.Equals(theme.Name, saved.Name, StringComparison.Ordinal));
            if (existing == null)
            {
                restored.Add(saved.Clone());
                continue;
            }

            existing.CopyFrom(saved);
            used.Add(existing);
            restored.Add(existing);
        }

        _vm.Config.CustomThemes.Clear();
        _vm.Config.CustomThemes.AddRange(restored);
    }

    private void RestoreSnapshot()
    {
        try
        {
            var restoredSettings = JsonSerializer.Deserialize<AppSettings>(_settingsSnapshot)
                ?? throw new InvalidDataException("Settings snapshot is empty.");
            var candidate = new AppConfig
            {
                SchemaVersion = _vm.Config.SchemaVersion,
                Settings = restoredSettings,
                Extra = _vm.Config.Extra is null ? null : new Dictionary<string, object>(_vm.Config.Extra),
                Items = _itemsSnapshot.Select(item => item.Clone()).ToList(),
                CustomThemes = _customThemesSnapshot.Select(theme => theme.Clone()).ToList()
            };

            // Persist a deep candidate first. A failed write leaves all live objects
            // untouched; identities are reconciled only after the save succeeds.
            _vm.ConfigService.Save(candidate);

            _vm.Config.Settings = candidate.Settings;
            _vm.Config.SchemaVersion = candidate.SchemaVersion;
            RestoreItems(candidate.Items);
            RestoreThemes(candidate.CustomThemes);
            _vm.Loc.SetLanguage(candidate.Settings.Language);
            _vm.SetTheme(candidate.Settings.ActiveTheme, persist: false);
            ReloadValues();
            _vm.RaiseSettingsChanged();
            Close();
        }
        catch (Exception ex)
        {
            Logger.Error("Settings restore failed", ex);
            MessageBox.Show(this, ex.Message, L.Current.Get("AppName"),
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static void ApplyAutoStart(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Run", writable: true);
            if (key == null) return;

            if (enabled)
            {
                string exePath = Environment.ProcessPath ?? string.Empty;
                if (!string.IsNullOrEmpty(exePath))
                    key.SetValue("DancingDock", $"\"{exePath}\"");
            }
            else
            {
                key.DeleteValue("DancingDock", throwOnMissingValue: false);
            }
        }
        catch (Exception ex)
        {
            Logger.Error("Autostart change failed", ex);
        }
    }

    private void Export()
    {
        var dlg = new SaveFileDialog
        {
            Title = L.Current.Get("Set_Export"),
            Filter = "DancingDock configuration (*.json)|*.json",
            FileName = "DancingDock-config.json"
        };
        if (dlg.ShowDialog(this) == true)
        {
            try
            {
                _vm.ExportConfiguration(dlg.FileName);
                MessageBox.Show(this, L.Current.Get("Msg_ConfigExported"), L.Current.Get("AppName"));
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, L.Current.Get("AppName"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private void Import()
    {
        var dlg = new OpenFileDialog
        {
            Title = L.Current.Get("Set_Import"),
            Filter = "DancingDock configuration (*.json)|*.json|All files (*.*)|*.*"
        };
        if (dlg.ShowDialog(this) == true)
        {
            try
            {
                _vm.ImportConfiguration(dlg.FileName);
                // ImportConfiguration already raises ItemsChanged and SettingsChanged.
                // Refresh the controls and make the imported state the new cancel baseline.
                ReloadValues();
                MessageBox.Show(this, L.Current.Get("Msg_ConfigImported"), L.Current.Get("AppName"));
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, L.Current.Get("AppName"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private void ResetSettings()
    {
        if (MessageBox.Show(this, L.Current.Get("Confirm_ResetSettings"), L.Current.Get("AppName"),
                MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;

        _vm.Config.Settings = new AppSettings();
        // A true "restore all" must also drop the custom-theme overrides — older
        // builds stored the reflection values there — and re-resolve the built-in
        // default theme, and sync the autostart Run key with the reset default,
        // otherwise a previously enabled autostart silently survives the reset.
        _vm.Config.CustomThemes.Clear();
        _vm.SetTheme(_vm.Settings.ActiveTheme);
        ApplyAutoStart(_vm.Settings.AutoStart);
        WindowTheme.ApplySetting(_vm.Settings.UiTheme);
        _vm.Save();
        _vm.RaiseSettingsChanged();
        Close();
    }
}