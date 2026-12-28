using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AgentRally.Core;

namespace Desktop;

public partial class MainWindow
{
    Brush Paint(string key) => (Brush)Resources[key];
    static readonly Lazy<string[]> Installed = new(() => Fonts.SystemFontFamilies.Select(f => f.Source)
        .Distinct().OrderBy(f => f).ToArray());

    void SystemChanged(object sender, UserPreferenceChangedEventArgs args)
    {
        if (draft.Theme != "system" && draft.Font != "") return;
        Dispatcher.InvokeAsync(() =>
        {
            ApplyAppearance();
            if (Options.Visibility == Visibility.Visible) RenderSection();
            else Draw(activeSession);
        });
    }

    static bool SystemDark()
    {
        try
        {
            return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 1) is 0;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.IO.IOException or System.Security.SecurityException) { return false; }
    }

    void ApplyAppearance()
    {
        var dark = draft.Theme == "dark" || draft.Theme == "system" && SystemDark();
        var theme = dark ? Wpf.Ui.Appearance.ApplicationTheme.Dark : Wpf.Ui.Appearance.ApplicationTheme.Light;
        if (Wpf.Ui.Appearance.ApplicationThemeManager.GetAppTheme() != theme)
            Wpf.Ui.Appearance.ApplicationThemeManager.Apply(theme, Wpf.Ui.Controls.WindowBackdropType.None, false);
        void Set(string key, string light, string night) => Resources[key] = ColorOf(dark ? night : light);
        Set("Page", "#FFFFFF", "#18191B");
        Set("Side", "#F6F7F9", "#1D2025");
        Set("Ink", "#202329", "#F0F1F3");
        Set("Muted", "#626B78", "#ABB1BA");
        Set("Field", "#FFFFFF", "#26292F");
        Set("Line", "#E1E4E9", "#35383E");
        Set("Selected", "#E5E9EF", "#333740");
        Set("Hover", "#DCE5F4", "#414856");
        Set("Bubble", "#E3EFFF", "#1A4075");
        Set("Accent", "#1A62C8", "#2866BC");
        Set("Link", "#175AB9", "#8FBDFE");
        Set("Warning", "#A33419", "#FFAA92");
        Set("Success", "#14783D", "#75D79A");
        Set("CodeBg", "#F4F6F8", "#20232A");
        Set("CodeHeader", "#EBEEF2", "#282C34");
        Set("InlineCodeBg", "#EEF1F5", "#2A2E37");
        Set("QuoteBg", "#F7F8FA", "#1E2127");
        Set("QuoteBar", "#C5CCD6", "#4B5260");
        Set("TableHeader", "#F2F4F7", "#242830");
        Set("TableStripe", "#FAFBFD", "#1C1F25");
        Chrome.ApplicationTheme = theme;
        Chrome.ButtonsForeground = Paint("Ink");
        FontFamily = draft.Font.Length > 0 && Installed.Value.Contains(draft.Font)
            ? new FontFamily(draft.Font) : SystemFonts.MessageFontFamily;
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
        TableStripe: Paint("TableStripe"));

    void Keys(object sender, KeyEventArgs e)
    {
        if (InGuide && e.Key == Key.OemComma && Keyboard.Modifiers == ModifierKeys.Control) e.Handled = true;
        else if (e.Key == Key.Escape && Options.Visibility == Visibility.Visible)
            CancelSettings(this, e);
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.OemComma)
            ShowOptions(0);
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.F && Options.Visibility != Visibility.Visible)
        { Search.Focus(); Search.SelectAll(); }
        else return;
        e.Handled = true;
    }
}
