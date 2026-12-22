using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DancingDock.Views;

/// <summary>
/// Full color selector (spec §12.3): RGB + alpha channels, HEX/ARGB text input,
/// live preview over a checkerboard so a fully transparent black (#00000000) is
/// visually distinct from an opaque black (#FF000000), and quick presets. Used
/// by the widget properties window and the widget context menus to replace the
/// limited palette pickers.
/// </summary>
public class ColorPickerDialog : Window
{
    private readonly TextBox _txtHex;
    private readonly Slider _sldR, _sldG, _sldB, _sldA;
    private readonly TextBox _txtR, _txtG, _txtB, _txtA;
    private readonly Border _preview;
    private bool _syncing;

    /// <summary>The color chosen by the user (null when cancelled).</summary>
    public Color? SelectedColor { get; private set; }

    public ColorPickerDialog(Color initial, string title)
    {
        Title = title;
        Width = 380;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        Background = new SolidColorBrush(Color.FromRgb(0x2B, 0x31, 0x3A));

        var loc = L.Current;
        var grid = new Grid { Margin = new Thickness(16) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
        for (int i = 0; i < 8; i++)
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        int row = 0;

        // --- HEX input -----------------------------------------------------
        AddLabel(grid, row, loc.Get("Color_Hex"));
        _txtHex = new TextBox { Margin = new Thickness(0, 3, 0, 3), FontFamily = new FontFamily("Consolas") };
        Grid.SetRow(_txtHex, row); Grid.SetColumn(_txtHex, 1); Grid.SetColumnSpan(_txtHex, 2);
        grid.Children.Add(_txtHex);
        row++;

        // --- RGB + A sliders ----------------------------------------------
        (_sldR, _txtR) = AddChannelRow(grid, ref row, loc.Get("Color_Red"), initial.R);
        (_sldG, _txtG) = AddChannelRow(grid, ref row, loc.Get("Color_Green"), initial.G);
        (_sldB, _txtB) = AddChannelRow(grid, ref row, loc.Get("Color_Blue"), initial.B);
        (_sldA, _txtA) = AddChannelRow(grid, ref row, loc.Get("Color_Alpha"), initial.A);

        // --- Live preview over a checkerboard ------------------------------
        AddLabel(grid, row, loc.Get("Color_Preview"));
        var checker = new System.Windows.Shapes.Rectangle
        {
            RadiusX = 4,
            RadiusY = 4,
            Fill = MakeCheckerBrush()
        };
        _preview = new Border
        {
            Margin = new Thickness(0, 3, 0, 3),
            Height = 34,
            CornerRadius = new CornerRadius(4),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x60, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
            Child = checker
        };
        Grid.SetRow(_preview, row); Grid.SetColumn(_preview, 1); Grid.SetColumnSpan(_preview, 2);
        grid.Children.Add(_preview);
        row++;

        // --- Presets --------------------------------------------------------
        AddLabel(grid, row, loc.Get("Color_Presets"));
        var presets = new WrapPanel { Margin = new Thickness(0, 3, 0, 3) };
        (string Label, Color Color)[] presetList =
        {
            ("#000000", Colors.Black),          // opaque black
            ("#00000000", Colors.Transparent),  // fully transparent (alpha 0)
            ("#FFFFFF", Colors.White),
            ("#FF6B6B", (Color)ColorConverter.ConvertFromString("#FF6B6B")!),
            ("#FFA94D", (Color)ColorConverter.ConvertFromString("#FFA94D")!),
            ("#FFD43B", (Color)ColorConverter.ConvertFromString("#FFD43B")!),
            ("#51CF66", (Color)ColorConverter.ConvertFromString("#51CF66")!),
            ("#22B8CF", (Color)ColorConverter.ConvertFromString("#22B8CF")!),
            ("#339AF0", (Color)ColorConverter.ConvertFromString("#339AF0")!),
            ("#7950F2", (Color)ColorConverter.ConvertFromString("#7950F2")!),
            ("#F06595", (Color)ColorConverter.ConvertFromString("#F06595")!),
            ("#80808080", Color.FromArgb(0x80, 0x80, 0x80, 0x80)),
        };
        foreach (var (label, color) in presetList)
        {
            var swatch = new Border
            {
                Width = 24,
                Height = 24,
                Margin = new Thickness(0, 0, 6, 6),
                CornerRadius = new CornerRadius(4),
                Background = new SolidColorBrush(color),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF)),
                BorderThickness = new Thickness(1),
                ToolTip = label,
                Cursor = System.Windows.Input.Cursors.Hand
            };
            // Checkerboard behind the swatch so transparent presets are visible.
            var host = new Grid { Width = 24, Height = 24, Margin = new Thickness(0, 0, 6, 6) };
            host.Children.Add(new System.Windows.Shapes.Rectangle
            {
                RadiusX = 4, RadiusY = 4,
                Fill = MakeCheckerBrush()
            });
            swatch.Margin = new Thickness(0);
            host.Children.Add(swatch);
            host.MouseLeftButtonUp += (_, _) => SetColor(color, fromUi: false);
            presets.Children.Add(host);
        }
        Grid.SetRow(presets, row); Grid.SetColumn(presets, 1); Grid.SetColumnSpan(presets, 2);
        grid.Children.Add(presets);
        row++;

        // --- Buttons ---------------------------------------------------------
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0)
        };
        var ok = new Button
        {
            Content = loc.Get("OK"),
            IsDefault = true,
            Padding = new Thickness(16, 5, 16, 5),
            Margin = new Thickness(0, 0, 8, 0)
        };
        ok.Click += (_, _) =>
        {
            if (TryParseHex(_txtHex.Text, out var c))
            {
                SelectedColor = c;
                DialogResult = true;
            }
            else
            {
                MessageBox.Show(this, loc.Get("Color_InvalidHex"), loc.Get("AppName"),
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        };
        var cancel = new Button { Content = loc.Get("Cancel"), IsCancel = true, Padding = new Thickness(16, 5, 16, 5) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        Grid.SetRow(buttons, row); Grid.SetColumn(buttons, 0); Grid.SetColumnSpan(buttons, 3);
        grid.Children.Add(buttons);

        Content = grid;

        // --- Wiring ----------------------------------------------------------
        _txtHex.TextChanged += (_, _) =>
        {
            if (_syncing) return;
            if (TryParseHex(_txtHex.Text, out var c)) ApplyColor(c, updateHex: false);
        };
        WireChannel(_sldR, _txtR, 0);
        WireChannel(_sldG, _txtG, 1);
        WireChannel(_sldB, _txtB, 2);
        WireChannel(_sldA, _txtA, 3);

        SetColor(initial, fromUi: true);
    }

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

    private static (Slider Slider, TextBox Text) AddChannelRow(Grid grid, ref int row, string label, int value)
    {
        AddLabel(grid, row, label);

        var slider = new Slider
        {
            Minimum = 0,
            Maximum = 255,
            Value = value,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 3, 0, 3),
            IsSnapToTickEnabled = true,
            TickFrequency = 1
        };
        Grid.SetRow(slider, row); Grid.SetColumn(slider, 1);
        grid.Children.Add(slider);

        var txt = new TextBox
        {
            Text = value.ToString(CultureInfo.InvariantCulture),
            Margin = new Thickness(6, 3, 0, 3),
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetRow(txt, row); Grid.SetColumn(txt, 2);
        grid.Children.Add(txt);

        row++;
        return (slider, txt);
    }

    private void WireChannel(Slider slider, TextBox txt, int channel)
    {
        slider.ValueChanged += (_, _) =>
        {
            if (_syncing) return;
            _syncing = true;
            try
            {
                if (channel == 0) _txtR.Text = ((int)slider.Value).ToString(CultureInfo.InvariantCulture);
                else if (channel == 1) _txtG.Text = ((int)slider.Value).ToString(CultureInfo.InvariantCulture);
                else if (channel == 2) _txtB.Text = ((int)slider.Value).ToString(CultureInfo.InvariantCulture);
                else _txtA.Text = ((int)slider.Value).ToString(CultureInfo.InvariantCulture);
                ApplyColor(CurrentColor(), updateHex: true);
            }
            finally { _syncing = false; }
        };

        txt.LostFocus += (_, _) =>
        {
            if (_syncing) return;
            if (int.TryParse(txt.Text, out int v))
            {
                v = Math.Clamp(v, 0, 255);
                _syncing = true;
                try
                {
                    if (channel == 0) _sldR.Value = v;
                    else if (channel == 1) _sldG.Value = v;
                    else if (channel == 2) _sldB.Value = v;
                    else _sldA.Value = v;
                    ApplyColor(CurrentColor(), updateHex: true);
                }
                finally { _syncing = false; }
                txt.Text = v.ToString(CultureInfo.InvariantCulture);
            }
        };
    }

    private Color CurrentColor() => Color.FromArgb(
        (byte)Math.Round(_sldA.Value),
        (byte)Math.Round(_sldR.Value),
        (byte)Math.Round(_sldG.Value),
        (byte)Math.Round(_sldB.Value));

    /// <summary>Applies a color to the sliders/preview; optionally rewrites the hex box.</summary>
    private void ApplyColor(Color color, bool updateHex)
    {
        _syncing = true;
        try
        {
            _sldA.Value = color.A; _sldR.Value = color.R;
            _sldG.Value = color.G; _sldB.Value = color.B;
            _txtA.Text = color.A.ToString(CultureInfo.InvariantCulture);
            _txtR.Text = color.R.ToString(CultureInfo.InvariantCulture);
            _txtG.Text = color.G.ToString(CultureInfo.InvariantCulture);
            _txtB.Text = color.B.ToString(CultureInfo.InvariantCulture);
            if (updateHex) _txtHex.Text = ToHex(color);
            _preview.Background = new SolidColorBrush(color);
        }
        finally { _syncing = false; }
    }

    private void SetColor(Color color, bool fromUi) => ApplyColor(color, updateHex: true);

    /// <summary>Formats a color as #AARRGGBB (alpha included, spec §12.3).</summary>
    public static string ToHex(Color color)
        => $"#{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}";

    /// <summary>
    /// Parses #RGB, #ARGB, #RRGGBB or #AARRGGBB. Returns false for anything else.
    /// </summary>
    public static bool TryParseHex(string text, out Color color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        text = text.Trim();
        if (text.StartsWith("#")) text = text[1..];

        bool ok = text.Length switch
        {
            3 => TryExpand(text, 3, out color),   // RGB
            4 => TryExpand(text, 4, out color),   // ARGB
            6 => TryParse6(text, out color),      // RRGGBB (alpha = FF)
            8 => TryParse8(text, out color),      // AARRGGBB
            _ => false
        };
        return ok;
    }

    private static bool TryExpand(string hex, int digitCount, out Color color)
    {
        color = default;
        if (hex.Length != digitCount) return false;
        if (!uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint v)) return false;

        if (digitCount == 3)
        {
            // RGB: three nibbles, each doubled (F -> FF).
            byte rr = (byte)(((v >> 8) & 0xF) * 17);
            byte gg = (byte)(((v >> 4) & 0xF) * 17);
            byte bb = (byte)((v & 0xF) * 17);
            color = Color.FromRgb(rr, gg, bb);
            return true;
        }
        // ARGB: four nibbles (A R G B), each doubled.
        byte a = (byte)(((v >> 12) & 0xF) * 17);
        byte r = (byte)(((v >> 8) & 0xF) * 17);
        byte g = (byte)(((v >> 4) & 0xF) * 17);
        byte b = (byte)((v & 0xF) * 17);
        color = Color.FromArgb(a, r, g, b);
        return true;
    }

    private static bool TryParse6(string hex, out Color color)
    {
        color = default;
        if (!uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint v)) return false;
        color = Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
        return true;
    }

    private static bool TryParse8(string hex, out Color color)
    {
        color = default;
        if (!ulong.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong v)) return false;
        color = Color.FromArgb((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v);
        return true;
    }

    /// <summary>Small checkerboard brush so transparency is visible in previews.</summary>
    private static Brush MakeCheckerBrush()
    {
        var drawing = new DrawingGroup();
        double cell = 6;
        var light = new SolidColorBrush(Color.FromRgb(0xC8, 0xC8, 0xC8));
        var dark = new SolidColorBrush(Color.FromRgb(0x78, 0x78, 0x78));
        for (int y = 0; y < 8; y++)
            for (int x = 0; x < 8; x++)
                drawing.Children.Add(new GeometryDrawing(
                    (x + y) % 2 == 0 ? light : dark,
                    null,
                    new RectangleGeometry(new Rect(x * cell, y * cell, cell, cell))));
        var frozen = new DrawingImage(drawing);
        frozen.Freeze();
        return new ImageBrush(frozen)
        {
            TileMode = TileMode.Tile,
            Viewport = new Rect(0, 0, cell * 8, cell * 8),
            ViewportUnits = BrushMappingMode.Absolute
        };
    }
}