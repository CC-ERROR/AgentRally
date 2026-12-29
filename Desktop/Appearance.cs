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
        Set("Side", "#F3F4F6", "#1D2025");
        Set("Ink", "#1F2329", "#F0F1F3");
        Set("Muted", "#5F6875", "#ABB1BA");
        Set("Field", "#FFFFFF", "#26292F");
        Set("Card", "#F7F8FA", "#26292F");
        Set("CardBorder", "#E2E6EC", "#35383E");
        Set("Control", "#FFFFFF", "#333740");
        Set("ControlBorder", "#D5DCE6", "#00000000");
        Set("Line", "#E2E5EA", "#35383E");
        Set("Selected", "#E2E6ED", "#333740");
        Set("Hover", "#EAECEF", "#414856");
        Set("Bubble", "#E8F2FF", "#1A4075");
        Set("BubbleBorder", "#CFE1FA", "#00000000");
        Set("Accent", "#1A62C8", "#2866BC");
        Set("Link", "#175AB9", "#8FBDFE");
        Set("Warning", "#B43419", "#FFAA92");
        Set("Danger", "#C9372C", "#E24D4D");
        Set("Success", "#14783D", "#75D79A");
        Set("CodeBg", "#F5F7FA", "#20232A");
        Set("CodeHeader", "#E9EDF2", "#282C34");
        Set("InlineCodeBg", "#ECEFF4", "#2A2E37");
        Set("QuoteBg", "#F5F7FA", "#1E2127");
        Set("QuoteBar", "#B8C1CE", "#4B5260");
        Set("TableHeader", "#EEF1F5", "#242830");
        Set("TableStripe", "#F6F8FB", "#1C1F25");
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
