using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;

namespace Desktop;

public partial class MainWindow
{
    static readonly Lazy<string[]> InstalledFonts = new(() =>
        FontManager.Current.SystemFonts
            .Select(f => f.Name)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToArray());

    static FontFamily DefaultPlatformFont() => new(
        OperatingSystem.IsWindows() ? "Segoe UI, Microsoft YaHei UI, Inter, sans-serif"
        : OperatingSystem.IsMacOS() ? "PingFang SC, SF Pro Text, Helvetica Neue, Inter, sans-serif"
        : "Noto Sans CJK SC, WenQuanYi Micro Hei, Inter, DejaVu Sans, sans-serif");

    internal static KeyModifiers PrimaryModifier =>
        OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;

    internal static string ShortcutLabel(string key) =>
        OperatingSystem.IsMacOS() ? "⌘" + key : "Ctrl+" + key;

    IBrush Paint(string key)
    {
        if (Resources.TryGetResource(key, ActualThemeVariant, out var local) && local is IBrush b) return b;
        if (Application.Current != null && Application.Current.Resources.TryGetResource(key, ActualThemeVariant, out var app) && app is IBrush ab) return ab;
        return Brushes.Gray;
    }

    static IBrush ColorOf(string hex) => Brush.Parse(hex);

    bool IsEffectiveDark()
    {
        if (draft.Theme == "dark") return true;
        if (draft.Theme == "light") return false;
        var platformTheme = Application.Current?.PlatformSettings?.GetColorValues().ThemeVariant;
        if (platformTheme == Avalonia.Platform.PlatformThemeVariant.Dark) return true;
        if (platformTheme == Avalonia.Platform.PlatformThemeVariant.Light) return false;
        return ActualThemeVariant == ThemeVariant.Dark;
    }

    void OnSystemThemeChanged(object? sender, EventArgs e)
    {
        if (draft.Theme != "system") return;
        Dispatcher.UIThread.Post(() =>
        {
            ApplyAppearance();
            if (Options.IsVisible) RenderSection();
            else Draw(activeSession);
        });
    }

    void ApplyAppearance()
    {
        var dark = IsEffectiveDark();
        var variant = draft.Theme switch
        {
            "dark" => ThemeVariant.Dark,
            "light" => ThemeVariant.Light,
            _ => ThemeVariant.Default
        };
        if (Application.Current != null && Application.Current.RequestedThemeVariant != variant)
            Application.Current.RequestedThemeVariant = variant;
        RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;

        foreach (var (key, light, night) in ThemeTokens.Colors)
        {
            var brush = ColorOf(dark ? night : light);
            Resources[key] = brush;
            if (Application.Current != null) Application.Current.Resources[key] = brush;
        }

        Background = Paint("Page");
        Foreground = Paint("Ink");
        FontFamily = draft.Font.Length > 0 && InstalledFonts.Value.Contains(draft.Font, StringComparer.OrdinalIgnoreCase)
            ? new FontFamily(draft.Font)
            : DefaultPlatformFont();
    }

    MarkdownTheme CurrentMarkdownTheme() => new(
        Page: Paint("Page"),
        Ink: Paint("Ink"),
        Muted: Paint("Muted"),
        Line: Paint("Line"),
        Link: Paint("Link"),
        Success: Paint("Success"),
        CodeBackground: Paint("CodeBg"),
        CodeHeader: Paint("CodeHeader"),
        InlineCodeBackground: Paint("InlineCodeBg"),
        QuoteBackground: Paint("QuoteBg"),
        QuoteBar: Paint("QuoteBar"),
        TableHeader: Paint("TableHeader"),
        TableStripe: Paint("TableStripe"),
        SyntaxKeyword: Paint("SynKeyword"),
        SyntaxString: Paint("SynString"),
        SyntaxComment: Paint("SynComment"),
        SyntaxNumber: Paint("SynNumber"),
        SyntaxType: Paint("SynType"));

    void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        var mod = PrimaryModifier;
        if (InGuide && e.Key == Key.OemComma && e.KeyModifiers == mod) e.Handled = true;
        else if (e.Key == Key.Escape && Options.IsVisible)
            CancelSettings();
        else if (e.KeyModifiers == mod && e.Key == Key.OemComma)
            ShowOptions(0);
        else if (e.KeyModifiers == mod && e.Key == Key.F && !Options.IsVisible)
        {
            Search.Focus();
            Search.SelectAll();
        }
        else return;
        e.Handled = true;
    }
}
