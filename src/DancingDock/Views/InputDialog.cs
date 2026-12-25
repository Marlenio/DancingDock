using System.Windows;
using System.Windows.Controls;
using DancingDock.Themes;

namespace DancingDock.Views;

/// <summary>
/// Minimal single-line input dialog (used for URLs and folder paths).
/// </summary>
public class InputDialog : Window
{
    private readonly TextBox _textBox;

    public string ResultText { get; private set; } = string.Empty;

    public InputDialog(string title, string initialText)
    {
        Title = title;
        Width = 420;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        // Surface, text and field colours come from the shared window palette.
        WindowTheme.Register(this);

        var panel = new StackPanel { Margin = new Thickness(16) };

        _textBox = new TextBox
        {
            Text = initialText,
            FontSize = 13,
            Padding = new Thickness(6, 4, 6, 4)
        };
        _textBox.SelectAll();
        panel.Children.Add(_textBox);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0)
        };

        var ok = new Button
        {
            Content = L.Current.Get("OK"),
            IsDefault = true,
            Padding = new Thickness(16, 5, 16, 5),
            Margin = new Thickness(0, 0, 8, 0)
        };
        ok.Click += (_, _) =>
        {
            ResultText = _textBox.Text;
            DialogResult = true;
        };

        var cancel = new Button
        {
            Content = L.Current.Get("Cancel"),
            IsCancel = true,
            Padding = new Thickness(16, 5, 16, 5)
        };

        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);

        Content = panel;
    }
}