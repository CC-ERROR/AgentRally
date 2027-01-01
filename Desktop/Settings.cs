using AgentRally.Core;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using System.IO;
using System.Runtime.InteropServices;

namespace Desktop;

public partial class MainWindow
{
    int section;
    readonly DispatcherTimer savedTimer = new() { Interval = TimeSpan.FromSeconds(2) };

    void ClearSavedFeedback()
    {
        savedTimer.Stop();
        SavedText.Text = "";
    }

    void OpenSettings(object? sender, RoutedEventArgs e) => ShowOptions(0);

    internal void ShowOptions(int index)
    {
        if (!Options.IsVisible) draft = current;
        timer.Stop();
        Options.IsVisible = true;
        Library.IsEnabled = false;
        Scroll.IsEnabled = false;
        section = index;
        ErrorText.Text = "";
        RenderSection();
        if (InGuide) SaveButton.Focus(); else CancelButton.Focus();
    }

    void CancelSettings(object? sender, RoutedEventArgs e) => CancelSettings();

    void CancelSettings()
    {
        if (InGuide && section > GuideStart) { ShowOptions(section - 1); return; }
        LeaveOptions();
    }

    void BackOrSkip(object? sender, RoutedEventArgs e)
    {
        if (InGuide) FinishGuide();
        else LeaveOptions();
    }

    void LeaveOptions()
    {
        CancelProbes();
        priorRoles.Clear();
        expandedTools.Clear();
        expandedToolsInitialized = false;
        draft = current;
        Options.IsVisible = false;
        Library.IsEnabled = true;
        Scroll.IsEnabled = true;
        ApplyAppearance();
        Configure();
        renderedSession = null;
        Reload(true);
        PreferencesButton.Focus();
    }

    async void ResetSettings(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (Preferences.CanRecover())
            {
                if (!await ConfirmDialogAsync(
                    L("恢复损坏的配置", "Recover settings"),
                    L("配置文件损坏。立即备份原文件并恢复默认设置？不会删除对话或技能。恢复后默认开启本机明文记录。",
                      "Back up the damaged settings and restore defaults now? Conversations and skills are kept. Local plaintext history will be enabled."),
                    danger: true)) return;
                var backup = Preferences.RecoverDefaults();
                var error = vm.Load();
                RenderSection();
                ErrorText.Text = error ?? L("已恢复，原配置备份于 ", "Restored. Backup saved to ") + backup;
                return;
            }
            Preferences.Load(out var problem);
            if (problem != null) { ErrorText.Text = problem; return; }
        }
        catch (Exception ex) { ErrorText.Text = ex.Message; return; }
        draft = new() { SetupCompleted = current.SetupCompleted, SetupVersion = current.SetupVersion };
        ErrorText.Text = L("保存后恢复默认值", "Save to restore defaults");
        RenderSection();
    }

    async void SaveSettings(object? sender, RoutedEventArgs e)
    {
        ClearSavedFeedback();
        try
        {
            if (InGuide && !SaveButton.IsEnabled) return;
            try { draft.ResolveLanguage(); }
            catch (InvalidDataException)
            {
                if (!InGuide && section != 4) ShowOptions(4);
                ErrorText.Text = L("请输入有效的语言代码，例如 fr 或 pt-BR。", "Enter a supported language code, such as fr or pt-BR.");
                return;
            }
            if (InGuide && section == GuideStart) { ShowOptions(section + 1); return; }
            if (InGuide && section == GuideStart + 2) { FinishGuide(); return; }
            SettingsLogic.ValidateProviders(draft, current, Chinese);
            if (SettingsLogic.NeedsFullAccessConfirmation(draft, current))
            {
                var names = string.Join(", ", SettingsLogic.FullAccessAssistantNames(draft));
                if (names.Length == 0) names = L("暂无", "None");
                var message = L($"完全访问将对所有项目持续生效。以下助手可直接运行命令、读写项目外的文件并访问网络，可能不再询问。\n\n{names}\n\n确认保存？",
                    $"Full access applies to all projects until changed. These assistants may run commands, modify files outside the project and use the network without asking.\n\n{names}\n\nSave these permissions?");
                if (!await ConfirmDialogAsync(L("启用完全访问权限？", "Enable full access?"), message, danger: true)) return;
            }
            SettingsLogic.ValidateStorageDirectory(draft, current, Chinese);
            vm.Save();
            priorRoles.Clear();
            if (InGuide) { ShowOptions(section + 1); return; }
            ErrorText.Text = "";
            RenderSection();
            SavedText.Text = L("✓ 已保存", "✓ Saved");
            savedTimer.Start();
        }
        catch (Exception ex) { ErrorText.Text = ex.Message; }
    }

    static string ControlName(string prefix, string id) =>
        prefix + new string(id.Select(c => char.IsAsciiLetterOrDigit(c) ? c : '_').ToArray());

    TextBlock Caption(string text, int size = 14, string brush = "Ink", bool bold = false) =>
        new()
        {
            Text = text,
            FontSize = size,
            Foreground = Paint(brush),
            TextWrapping = TextWrapping.Wrap,
            FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal,
            VerticalAlignment = VerticalAlignment.Center
        };

    Button ActionButton(string label, Action? action)
    {
        var button = new Button
        {
            Content = label,
            Foreground = Paint("Ink"),
            FontSize = 13
        };
        button.Classes.Add("subtle");
        if (action != null) button.Click += (_, _) => action();
        return button;
    }

    void RenderSection()
    {
        ClearSavedFeedback();
        CancelProbes();
        ApplyAppearance();
        BackButton.IsVisible = true;
        Back.Text = L("返回协作记录", "Back to history");
        SaveButton.IsEnabled = true;
        SaveButton.Content = L("保存", "Save");
        CancelButton.Content = L("取消", "Cancel");
        ResetButton.Content = L("恢复默认", "Restore defaults");
        Sections.Children.Clear();
        Form.Children.Clear();
        SettingsScroll.Offset = new Vector(0, 0);
        ResetButton.IsVisible = !InGuide;
        if (InGuide) { RenderGuide(); return; }

        string[] titles = [
            L("外观", "Appearance"),
            L("技能管理", "Skills"),
            L("AI 连接", "Connections"),
            L("常规", "General"),
            L("协作设置", "Collaboration"),
            L("存储与隐私", "Storage & privacy"),
            L("关于", "About")
        ];
        string[] descriptions = [
            L("选择颜色模式和字体。保存前可以在此预览。", "Preview the color scheme and fonts before saving."),
            L("重新扫描会读取已保存的配置和本机技能。安装、重装和卸载立即生效。", "Rescan reads saved settings and local skills. Changes to skills take effect immediately."),
            L("选择各助手的用途。只有接收任务时才需要配置 CLI。模型检测可能联网。", "Only the assistant you ask needs a CLI. Automatic model discovery may go online."),
            L("调整界面语言和历史刷新频率。", "Choose a language and refresh interval."),
            L("设置各助手的交流语言、修改权限和回审方式。", "Choose the language, edit permissions and review policy for all assistants."),
            L("记录范围仅限通过 AgentRally 发起的协作。", "History covers requests made through AgentRally only."),
            L("本地协作工具与会话查看器", "Local delegation and session viewer")
        ];
        string[] glyphs = [
            UiIcons.Palette, UiIcons.Apps, UiIcons.Plug,
            UiIcons.Settings, UiIcons.Chat, UiIcons.Shield, UiIcons.Info
        ];

        for (int i = 0; i < titles.Length; i++)
        {
            int n = i;
            var nav = ActionButton("", () => { section = n; RenderSection(); });
            var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 11, VerticalAlignment = VerticalAlignment.Center };
            line.Children.Add(UiIcons.Glyph(glyphs[n], 16, Paint("Ink")));
            line.Children.Add(Caption(titles[i]));
            nav.Content = line;
            nav.HorizontalAlignment = HorizontalAlignment.Stretch;
            nav.HorizontalContentAlignment = HorizontalAlignment.Left;
            nav.Background = n == section ? Paint("Selected") : Brushes.Transparent;
            nav.Padding = new Thickness(12, 9);
            Sections.Children.Add(nav);
        }

        Form.Children.Add(Caption(titles[section], 24, "Ink", true));
        var intro = Caption(descriptions[section], 14, "Muted");
        intro.Margin = new Thickness(0, 6, 0, 14);
        Form.Children.Add(intro);

        switch (section)
        {
            case 0: AppearancePanel(); break;
            case 1: SkillsPanel(); break;
            case 2: ToolsPanel(); break;
            case 3: GeneralPanel(); break;
            case 4: CollaborationPanel(); break;
            case 5: PrivacyPanel(); break;
            case 6: AboutPanel(); break;
        }
    }

    void Row(string title, string hint, Control control, bool indent = false)
    {
        var dock = new DockPanel { Margin = new Thickness(indent ? 20 : 0, 0, 0, 0) };
        DockPanel.SetDock(control, Dock.Right);
        control.VerticalAlignment = VerticalAlignment.Center;
        dock.Children.Add(control);
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        left.Children.Add(Caption(title, 14, "Ink", true));
        var note = Caption(hint, 13, "Muted");
        note.Margin = new Thickness(0, 5, 0, 0);
        left.Children.Add(note);
        dock.Children.Add(left);
        Form.Children.Add(new Border
        {
            BorderThickness = new Thickness(0, 0, 0, 1),
            BorderBrush = Paint("Line"),
            Padding = new Thickness(0, 16),
            Child = dock
        });
    }

    ComboBox Selector(string[] values, int index, Action<int> select)
    {
        int currentIndex = Math.Max(index, 0);
        var combo = new ComboBox
        {
            ItemsSource = values,
            SelectedIndex = currentIndex,
            MinWidth = 116,
            MaxWidth = 240,
            MaxDropDownHeight = 310,
            FontSize = 13
        };
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedIndex < 0 || combo.SelectedIndex == currentIndex) return;
            currentIndex = combo.SelectedIndex;
            select(currentIndex);
            RenderSection();
        };
        return combo;
    }

    async Task<string?> PickExecutableFileAsync(string title, string fileName)
    {
        var options = new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false
        };
        if (OperatingSystem.IsWindows())
            options.FileTypeFilter = [new FilePickerFileType(fileName) { Patterns = [fileName, "*.exe"] }];
        var picked = await StorageProvider.OpenFilePickerAsync(options);
        return picked.Count > 0 ? picked[0].TryGetLocalPath() : null;
    }

    async Task<string?> PickFolderAsync(string title)
    {
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            AllowMultiple = false
        });
        return picked.Count > 0 ? picked[0].TryGetLocalPath() : null;
    }

    TextBox Field(string title, string value, Action<string> update, string? file = null, Button? choose = null, Panel? container = null)
    {
        var host = container ?? Form;
        var name = Caption(title, 13, "Muted");
        name.Margin = new Thickness(0, 12, 0, 5);
        host.Children.Add(name);

        var panel = new DockPanel();
        var input = new TextBox
        {
            Text = value,
            Watermark = L("使用工具默认模型", "Use CLI default"),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = Paint("Ink"),
            Padding = new Thickness(8, 7),
            VerticalContentAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(input, title);
        string lastValue = value;
        input.TextChanged += (_, _) =>
        {
            var next = (input.Text ?? "").Trim();
            if (next == lastValue) return;
            lastValue = next;
            update(next);
        };

        if (choose != null)
        {
            DockPanel.SetDock(choose, Dock.Right);
            panel.Children.Add(choose);
        }
        if (file != null)
        {
            var browse = ActionButton(L("浏览…", "Browse…"), async () =>
            {
                if (await PickExecutableFileAsync(title, file) is { } selected)
                    input.Text = selected;
            });
            DockPanel.SetDock(browse, Dock.Right);
            panel.Children.Add(browse);
        }
        var clear = ActionButton("×", () => input.Text = "");
        ToolTip.SetTip(clear, L("清空并使用默认值", "Clear override"));
        DockPanel.SetDock(clear, Dock.Right);
        panel.Children.Add(clear);
        panel.Children.Add(input);

        var bg = container == null ? "Card" : "Field";
        var border = container == null ? "CardBorder" : "Line";
        host.Children.Add(new Border
        {
            BorderBrush = Paint(border),
            BorderThickness = new Thickness(1),
            Background = Paint(bg),
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(3),
            Child = panel
        });
        return input;
    }

    void PathField(string label, string value, string hint, Action<string> update)
    {
        var name = Caption(label, 13, "Muted");
        name.Margin = new Thickness(0, 14, 0, 6);
        Form.Children.Add(name);

        var row = new DockPanel();
        var text = new TextBox
        {
            Text = value,
            Watermark = hint,
            Background = Paint("Field"),
            Foreground = Paint("Ink"),
            BorderBrush = Paint("Line"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 7)
        };
        ToolTip.SetTip(text, hint);
        string lastValue = value;
        text.TextChanged += (_, _) =>
        {
            var next = (text.Text ?? "").Trim();
            if (next == lastValue) return;
            lastValue = next;
            update(next);
        };

        var browse = ActionButton(L("浏览…", "Browse…"), async () =>
        {
            if (await PickFolderAsync(label) is { } folder)
                text.Text = folder;
        });
        DockPanel.SetDock(browse, Dock.Right);
        row.Children.Add(browse);
        var clear = ActionButton(L("默认", "Default"), () => text.Text = "");
        DockPanel.SetDock(clear, Dock.Right);
        row.Children.Add(clear);
        row.Children.Add(text);
        Form.Children.Add(row);
    }

    void AppearancePanel()
    {
        var choices = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        foreach (var (mode, name) in new[] { ("system", L("跟随系统", "System")), ("light", L("浅色", "Light")), ("dark", L("深色", "Dark")) })
        {
            var stack = new StackPanel();
            var canvas = new Canvas { Width = 72, Height = 44, ClipToBounds = true };
            for (int i = 0; i < 2; i++)
            {
                bool dark = mode == "dark" || mode == "system" && i == 1;
                void Rect(double x, double y, double w, double h, string fill)
                {
                    var r = new Rectangle { Width = w, Height = h, Fill = ColorOf(fill), RadiusX = h < 6 ? 1 : 0, RadiusY = h < 6 ? 1 : 0 };
                    Canvas.SetLeft(r, x); Canvas.SetTop(r, y); canvas.Children.Add(r);
                }
                Rect(i * 36, 0, 36, 44, dark ? "#191B1F" : "#FEFEFE");
                if (i == 0) Rect(0, 0, 16, 44, dark ? "#34373B" : "#E4E6EC");
                for (int k = 0; k < 3; k++) Rect(i == 0 ? 22 : 36, 14 + k * 6, i == 0 ? 14 : k == 2 ? 9 : 21, 2, dark ? "#747B83" : "#B9BFCA");
            }
            foreach (int y in new[] { 6, 34 })
            {
                var mark = new Border { Width = 25, Height = 3, Background = ColorOf("#539AEC"), CornerRadius = new CornerRadius(2) };
                Canvas.SetLeft(mark, 40); Canvas.SetTop(mark, y); canvas.Children.Add(mark);
            }
            stack.Children.Add(new Border
            {
                Child = canvas,
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(3),
                BorderThickness = new Thickness(2),
                BorderBrush = Paint(draft.Theme == mode ? "Link" : "Line")
            });
            var label = Caption(name, 12, draft.Theme == mode ? "Link" : "Muted");
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.Margin = new Thickness(0, 5, 0, 0);
            stack.Children.Add(label);

            var choose = ActionButton("", () => { draft = draft with { Theme = mode }; RenderSection(); });
            choose.Padding = new Thickness(4);
            choose.Content = stack;
            choose.Tag = mode;
            AutomationProperties.SetName(choose, name);
            choices.Children.Add(choose);
        }

        Row(L("颜色模式", "Color mode"), L("可跟随系统自动切换", "Match your system theme or choose a fixed mode."), choices);
        var fonts = new[] { L("系统", "System") }.Concat(InstalledFonts.Value).ToArray();
        int fontIdx = draft.Font.Length == 0 ? 0 : Math.Max(0, Array.FindIndex(fonts, f => f.Equals(draft.Font, StringComparison.OrdinalIgnoreCase)));
        Row(L("字体", "Font"), L("应用于菜单、控件和对话", "Menus, controls and conversations"),
            Selector(fonts, fontIdx, i => draft = draft with { Font = i == 0 ? "" : fonts[i] }));
        Row(L("正文字号", "Message size"), L("仅调整对话正文", "Only affects message text"),
            Selector(Enumerable.Range(12, 11).Select(i => $"{i} px").ToArray(), draft.TextSize - 12, i => draft = draft with { TextSize = i + 12 }));

        var preview = Caption(L("预览", "Preview"), 12, "Muted");
        preview.Margin = new Thickness(0, 22, 0, 12);
        Form.Children.Add(preview);
        Form.Children.Add(new Border
        {
            Background = Paint("Bubble"),
            BorderBrush = Paint("BubbleBorder"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(15),
            Padding = new Thickness(16, 10),
            HorizontalAlignment = HorizontalAlignment.Right,
            Child = Caption(L("请帮我检查这个方案。", "Could you review this plan?"), draft.TextSize)
        });
        var answer = Caption(L("可以，我会逐项检查并说明原因。", "Yes. I’ll check each step and explain my findings."), draft.TextSize);
        answer.Margin = new Thickness(0, 16, 0, 0);
        Form.Children.Add(answer);
    }

    void GeneralPanel()
    {
        string[] langs = ["system", "zh", "en"];
        Row(L("界面语言", "Language"), L("AGENT_RALLY_LANG 可覆盖此项", "AGENT_RALLY_LANG overrides this preference"),
            Selector([L("跟随系统", "System"), "简体中文", "English"], Array.IndexOf(langs, draft.Language), i => draft = draft with { Language = langs[i] }));
        int[] seconds = [0, 3, 5, 10, 30];
        Row(L("自动刷新", "Refresh history"), L("仅刷新本地数据库", "Local database only"),
            Selector(seconds.Select(n => n == 0 ? L("手动", "Manual") : $"{n} s").ToArray(), Array.IndexOf(seconds, draft.RefreshSeconds),
                i => draft = draft with { RefreshSeconds = seconds[i] }));

        var minimize = new ToggleSwitch
        {
            Name = "MinimizeToTray",
            IsChecked = TraySupported && draft.MinimizeToTray,
            IsEnabled = TraySupported,
            OnContent = "",
            OffContent = ""
        };
        minimize.IsCheckedChanged += (_, _) =>
        {
            var next = minimize.IsChecked == true;
            if (next != draft.MinimizeToTray) draft = draft with { MinimizeToTray = next };
        };
        Row(L("最小化到系统托盘", "Minimize to system tray"),
            TraySupported
                ? L("开启后，最小化时隐藏窗口并驻留系统托盘。关闭则保留任务栏按钮。", "When on, minimizing hides the window to the system tray. Turn off to keep it on the taskbar.")
                : L("当前桌面环境未检测到系统托盘，已禁用此项以防窗口隐藏后无法恢复。", "No system tray detected in this desktop environment. Disabled to prevent losing the window."),
            minimize);

        var close = new ToggleSwitch
        {
            Name = "CloseToTray",
            IsChecked = TraySupported && draft.CloseToTray,
            IsEnabled = TraySupported,
            OnContent = "",
            OffContent = ""
        };
        close.IsCheckedChanged += (_, _) =>
        {
            var next = close.IsChecked == true;
            if (next != draft.CloseToTray) draft = draft with { CloseToTray = next };
        };
        Row(L("关闭窗口时最小化到托盘", "Close to system tray"),
            TraySupported
                ? L("开启后，点击关闭按钮隐藏到托盘。单击托盘图标恢复窗口，右键选择「退出」可彻底关闭。", "When on, closing hides the window in the tray. Click the tray icon to restore or choose Exit to quit.")
                : L("当前桌面环境未检测到系统托盘，关闭窗口将直接退出程序。", "No system tray detected in this desktop environment. Closing the window exits directly."),
            close);
    }

    void AboutPanel()
    {
        Form.Children.Add(Caption("AgentRally " + App.ReleaseVersion.ToString(3), 21, "Ink", true));
        const string repo = "https://github.com/CC-ERROR/AgentRally";
        Button Link(string label, string path) => ActionButton(label + " ↗", () =>
        {
            if (Uri.TryCreate(repo + path, UriKind.Absolute, out var uri))
                OpenMarkdownLink(uri);
        });
        var osName = OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsMacOS() ? "macOS" : "Linux";
        var platformTag = $"{osName} {RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant()}";
        Row(L("版本更新", "Updates"), L("在浏览器中查看最新发布版本。", "View the latest release in your browser."),
            Link(L("检查更新", "Check for updates"), "/releases/latest"));
        Row(L("项目主页", "Project"), "CC-ERROR / AgentRally", Link("GitHub", ""));
        Row(L("开源许可证", "License"), "GNU AGPL v3", Link(L("查看许可证", "View license"), "/blob/main/LICENSE"));
        Row(L("安装位置", "Application folder"), AppContext.BaseDirectory, Caption(platformTag, 13, "Muted"));
        Row(L("设置文件", "Settings"), Preferences.FilePath, Caption("JSON", 13, "Muted"));
        var note = Caption(L("独立项目，未捆绑任何 AI 服务。使用助手可能消耗服务额度。", "Independent project. No AI providers are bundled. Provider requests may consume quota."), 13, "Muted");
        note.Margin = new Thickness(0, 12, 0, 0);
        Form.Children.Add(note);
    }
}
