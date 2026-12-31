namespace Desktop;

/// <summary>
/// Shared semantic color palette tokens and vector icon geometry data.
/// Keeps Light/Dark surface hierarchy identical across desktop frontends.
/// </summary>
public static class ThemeTokens
{
    public const string ControlKey = "Control";
    public const string DangerKey = "Danger";

    public static readonly (string Key, string Light, string Dark)[] Colors =
    [
        ("Page", "#FFFFFF", "#18191B"),
        ("Side", "#F3F4F6", "#1D2025"),
        ("Ink", "#1F2329", "#F0F1F3"),
        ("Muted", "#5F6875", "#ABB1BA"),
        ("Field", "#FFFFFF", "#26292F"),
        ("Card", "#F7F8FA", "#26292F"),
        ("CardBorder", "#E2E6EC", "#35383E"),
        (ControlKey, "#FFFFFF", "#333740"),
        ("ControlBorder", "#D5DCE6", "#00000000"),
        ("Line", "#E2E5EA", "#35383E"),
        ("Selected", "#E2E6ED", "#333740"),
        ("Hover", "#EAECEF", "#414856"),
        ("Bubble", "#E8F2FF", "#1A4075"),
        ("BubbleBorder", "#CFE1FA", "#00000000"),
        ("Accent", "#1A62C8", "#2866BC"),
        ("Link", "#175AB9", "#8FBDFE"),
        ("Warning", "#B43419", "#FFAA92"),
        (DangerKey, "#C9372C", "#E24D4D"),
        ("Success", "#14783D", "#75D79A"),
        ("CodeBg", "#F5F7FA", "#20232A"),
        ("CodeHeader", "#E9EDF2", "#282C34"),
        ("InlineCodeBg", "#ECEFF4", "#2A2E37"),
        ("QuoteBg", "#F5F7FA", "#1E2127"),
        ("QuoteBar", "#B8C1CE", "#4B5260"),
        ("TableHeader", "#EEF1F5", "#242830"),
        ("TableStripe", "#F6F8FB", "#1C1F25"),
        // Syntax highlighting tokens (light / dark)
        ("SynKeyword", "#7C3AED", "#C678DD"),
        ("SynString", "#0E7A4B", "#98C379"),
        ("SynComment", "#6B7280", "#7F848E"),
        ("SynNumber", "#B45309", "#D19A66"),
        ("SynType", "#0369A1", "#61AFEF"),
    ];

    public const string DefaultAgentIconData =
        "M12 2a10 10 0 100 20 10 10 0 000-20zm0 3.5a2.5 2.5 0 110 5 2.5 2.5 0 010-5zm0 13a7.2 7.2 0 01-5.6-2.7c.03-1.86 3.73-2.88 5.6-2.88s5.57 1.02 5.6 2.88A7.2 7.2 0 0112 18.5z";
}
