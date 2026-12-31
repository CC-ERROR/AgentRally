using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Desktop;

internal static class Dialogs
{
    public static async Task<bool> ConfirmAsync(Window owner, string title, string message, bool chinese,
        Func<string, IBrush> paint, FontFamily font, bool danger = false)
    {
        bool confirmed = false;
        var dialog = new Window
        {
            Title = title,
            Width = 440,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = paint("Page"),
            Foreground = paint("Ink"),
            FontFamily = font
        };

        var body = new StackPanel { Margin = new Thickness(20, 18, 20, 18), Spacing = 16 };
        body.Children.Add(new TextBlock
        {
            Text = message,
            Foreground = paint("Ink"),
            FontSize = 13.5,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 20
        });

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8
        };
        var cancel = new Button
        {
            Content = chinese ? "取消" : "Cancel",
            MinWidth = 78,
            HorizontalContentAlignment = HorizontalAlignment.Center
        };
        cancel.Classes.Add("control");
        cancel.Click += (_, _) => dialog.Close();

        var ok = new Button
        {
            Content = chinese ? "确定" : "Confirm",
            MinWidth = 78,
            HorizontalContentAlignment = HorizontalAlignment.Center
        };
        ok.Classes.Add(danger ? "danger" : "primary");
        ok.Click += (_, _) => { confirmed = true; dialog.Close(); };

        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        body.Children.Add(buttons);
        dialog.Content = body;
        dialog.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { dialog.Close(); e.Handled = true; }
        };

        await dialog.ShowDialog(owner);
        return confirmed;
    }

    public static async Task AlertAsync(Window owner, string title, string message, bool chinese,
        Func<string, IBrush> paint, FontFamily font)
    {
        var dialog = new Window
        {
            Title = title,
            Width = 440,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = paint("Page"),
            Foreground = paint("Ink"),
            FontFamily = font
        };

        var body = new StackPanel { Margin = new Thickness(20, 18, 20, 18), Spacing = 16 };
        body.Children.Add(new TextBlock
        {
            Text = message,
            Foreground = paint("Ink"),
            FontSize = 13.5,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 20
        });

        var ok = new Button
        {
            Content = chinese ? "确定" : "OK",
            MinWidth = 82,
            HorizontalAlignment = HorizontalAlignment.Right,
            HorizontalContentAlignment = HorizontalAlignment.Center
        };
        ok.Classes.Add("primary");
        ok.Click += (_, _) => dialog.Close();
        body.Children.Add(ok);
        dialog.Content = body;
        dialog.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Escape or Key.Enter) { dialog.Close(); e.Handled = true; }
        };

        await dialog.ShowDialog(owner);
    }

    public static async Task<string?> InputAsync(Window owner, string title, string initialValue, bool chinese,
        Func<string, IBrush> paint, FontFamily font)
    {
        string? result = null;
        var dialog = new Window
        {
            Title = title,
            Width = 410,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = paint("Page"),
            Foreground = paint("Ink"),
            FontFamily = font
        };

        var input = new TextBox
        {
            Text = initialValue,
            MaxLength = 120,
            Background = paint("Field"),
            Foreground = paint("Ink"),
            BorderBrush = paint("Line"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 8)
        };

        var ok = new Button
        {
            Content = chinese ? "保存" : "Save",
            MinWidth = 78,
            HorizontalContentAlignment = HorizontalAlignment.Center
        };
        ok.Classes.Add("primary");

        void Validate() => ok.IsEnabled = !string.IsNullOrWhiteSpace(input.Text);
        Validate();
        input.TextChanged += (_, _) => Validate();

        void Accept()
        {
            if (string.IsNullOrWhiteSpace(input.Text)) return;
            result = input.Text.Trim();
            dialog.Close();
        }
        ok.Click += (_, _) => Accept();

        var cancel = new Button
        {
            Content = chinese ? "取消" : "Cancel",
            MinWidth = 78,
            HorizontalContentAlignment = HorizontalAlignment.Center
        };
        cancel.Classes.Add("control");
        cancel.Click += (_, _) => dialog.Close();

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8
        };
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);

        var body = new StackPanel { Margin = new Thickness(18, 16, 18, 16), Spacing = 14 };
        body.Children.Add(input);
        body.Children.Add(buttons);
        dialog.Content = body;

        dialog.Opened += (_, _) => { input.Focus(); input.SelectAll(); };
        dialog.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { dialog.Close(); e.Handled = true; }
            else if (e.Key == Key.Enter) { Accept(); e.Handled = true; }
        };

        await dialog.ShowDialog(owner);
        return result;
    }
}
