using AgentRally.Core;
using Ui = Wpf.Ui.Controls;
using Microsoft.Win32;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Desktop;

public partial class MainWindow
{
    int section;
    readonly System.Windows.Threading.DispatcherTimer savedTimer = new() { Interval = TimeSpan.FromSeconds(2) };

    void ClearSavedFeedback()
    {
        savedTimer.Stop();
        SavedText.Text = "";
    }

    void OpenSettings(object sender, RoutedEventArgs e) => ShowOptions(0);
    void ShowOptions(int index)
    {
        if (Options.Visibility != Visibility.Visible) draft = current;
        timer.Stop();
        Options.Visibility = Visibility.Visible;
        Library.IsEnabled = false;
        Scroll.IsEnabled = false;
        section = index;
        ErrorText.Text = "";
        RenderSection();
        if (InGuide) SaveButton.Focus(); else CancelButton.Focus();
    }

    void CancelSettings(object sender, RoutedEventArgs e)
    {
        if (InGuide && section > GuideStart) { ShowOptions(section - 1); return; }
        LeaveOptions();
    }

    void BackOrSkip(object sender, RoutedEventArgs e)
    {
        if (InGuide) FinishGuide();
        else LeaveOptions();
    }

    void LeaveOptions()
    {
        CancelProbes();
        priorRoles.Clear();
        draft = current;
        Options.Visibility = Visibility.Collapsed;
        Library.IsEnabled = true;
        Scroll.IsEnabled = true;
        ApplyAppearance();
        Configure();
        Reload(true);
        PreferencesButton.Focus();
    }

    void ResetSettings(object sender, RoutedEventArgs e)
    {
        try
        {
            if (Preferences.CanRecover())
            {
                if (MessageBox.Show(this, L("配置文件损坏。立即备份原文件并恢复默认设置？不会删除对话或技能。恢复后默认开启本机明文记录。",
                    "Back up the damaged settings and restore defaults now? Conversations and skills are kept. Local plaintext history will be enabled."),
                    L("恢复损坏的配置", "Recover settings"), MessageBoxButton.YesNo,
                    MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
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

    void SaveSettings(object sender, RoutedEventArgs e)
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
            if (InGuide && section == GuideStart + 3) { FinishGuide(); return; }
            foreach (var a in Assistants.All)
            {
                var model = draft.Model(a.Id);
                if (model.StartsWith('-') || model.Any(char.IsControl))
                    throw new InvalidDataException(a.Name + L(" 的模型 ID 不能以 - 开头或包含控制字符。", " model ID cannot start with - or contain control characters."));
                var path = draft.For(a.Id).Exe;
                if (path != current.For(a.Id).Exe && ToolError(path, a.Command + ".exe") is string error)
                    throw new IOException(error);
            }
            if (InGuide && section == GuideStart + 1) { ShowOptions(section + 1); return; }
            if (draft.DelegationPermission == "full-access" &&
                (current.DelegationPermission != "full-access" || Assistants.All.Any(a => draft.FullAccess(a) && !current.FullAccess(a))))
            {
                var names = string.Join(", ", Assistants.All.Where(draft.FullAccess).Select(a => a.Name));
                if (names.Length == 0) names = L("暂无", "None");
                var message = L($"完全访问将对所有项目持续生效。以下助手可直接运行命令、读写项目外的文件并访问网络，可能不再询问。\n\n{names}\n\n确认保存？",
                    $"Full access applies to all projects until changed. These assistants may run commands, modify files outside the project and use the network without asking.\n\n{names}\n\nSave these permissions?");
                if (MessageBox.Show(this, message, L("启用完全访问权限？", "Enable full access?"),
                    MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            }
            if (draft.Storage != current.Storage)
            {
                var directory = draft.DataDirectory();
                if (!System.IO.Path.IsPathFullyQualified(directory) || File.Exists(directory))
                    throw new InvalidDataException(L("请选择有效的历史数据库目录。", "Choose a valid history folder."));
                if (draft.AutoSave)
                {
                    using var check = new History(directory);
                    check.Read();
                }
                else History.ReadExisting(directory);
            }
            var languageChanged = current.InterfaceLanguage() != draft.InterfaceLanguage();
            vm.Save();
            priorRoles.Clear();
            if (InGuide) { ShowOptions(section + 1); return; }
            if (languageChanged)
            {
                var offset = SettingsScroll.VerticalOffset;
                RenderSection();
                SettingsScroll.ScrollToVerticalOffset(offset);
            }
            else ApplyAppearance();
            ErrorText.Text = "";
            SavedText.Text = L("✓ 已保存", "✓ Saved");
            savedTimer.Start();
        }
        catch (Exception ex) { ErrorText.Text = ex.Message; }
    }

    TextBlock Caption(string text, int size = 14, string brush = "Ink", bool bold = false) =>
        new()
        {
            Text = text,
            FontSize = size,
            Foreground = Paint(brush),
            TextWrapping = TextWrapping.Wrap,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            VerticalAlignment = VerticalAlignment.Center
        };

    Button ActionButton(string label, Action? action)
    {
        var button = new Ui.Button { Content = label, Appearance = Ui.ControlAppearance.Transparent, BorderThickness = new(0), Foreground = Paint("Ink"), FontSize = 13 };
        if (action != null) button.Click += (_, _) => action();
        return button;
    }

    void RenderSection()
    {
        ClearSavedFeedback();
        CancelProbes();
        ApplyAppearance();
        Back.Text = L("返回对话", "Back to sessions");
        SaveButton.IsEnabled = true;
        SaveButton.Content = L("保存", "Save");
        CancelButton.Content = L("取消", "Cancel");
        ResetButton.Content = L("恢复默认", "Restore defaults");
        Sections.Children.Clear();
        Form.Children.Clear();
        SettingsScroll.ScrollToTop();
        ResetButton.Visibility = InGuide ? Visibility.Collapsed : Visibility.Visible;
        if (InGuide) { RenderGuide(); return; }
        string[] titles = [L("外观", "Appearance"),
            L("技能管理", "Skills"),
            L("AI 连接", "Connections"),
            L("常规", "General"),
            L("协作设置", "Collaboration"),
            L("存储与隐私", "Storage & privacy"),
            L("关于", "About")];
        string[] descriptions = [
            L("选择颜色模式和字体。保存前可以在此预览。", "Preview the color scheme and fonts before saving."),
            L("重新扫描会读取已保存的配置和本机技能。安装、重装和卸载立即生效。", "Rescan reads saved settings and local skills. Changes to skills take effect immediately."),
            L("选择各助手的用途。只有接收任务时才需要配置 CLI。模型检测可能联网。", "Only the assistant you ask needs a CLI. Automatic model discovery may go online."),
            L("调整界面语言和历史刷新频率。", "Choose a language and refresh interval."),
            L("设置各助手的交流语言、修改权限和回审方式。", "Choose the language, edit permissions and review policy for all assistants."),
            L("记录范围仅限通过 AgentRally 发起的协作。", "History covers requests made through AgentRally only."),
            L("本地协作工具与会话查看器", "Local delegation and session viewer")];
        Ui.SymbolRegular[] glyphs = [Ui.SymbolRegular.Color24,
            Ui.SymbolRegular.Apps24,
            Ui.SymbolRegular.PlugConnected24,
            Ui.SymbolRegular.Settings24,
            Ui.SymbolRegular.ChatMultiple24,
            Ui.SymbolRegular.Shield24,
            Ui.SymbolRegular.Info24];
        for (int i = 0; i < titles.Length; i++)
        {
            int n = i;
            var nav = ActionButton(titles[i], () => { section = n; RenderSection(); });
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            line.Children.Add(new Ui.SymbolIcon { Symbol = glyphs[n], FontSize = 17, Foreground = Paint("Ink"), VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 12, 0) });
            line.Children.Add(Caption(titles[i]));
            nav.Content = line;
            nav.HorizontalAlignment = HorizontalAlignment.Stretch;
            nav.HorizontalContentAlignment = HorizontalAlignment.Left;
            nav.Background = n == section ? Paint("Selected") : Brushes.Transparent;
            nav.Margin = new(0, 2, 0, 2); nav.Padding = new(12, 10, 12, 10);
            Sections.Children.Add(nav);
        }
        Form.Children.Add(Caption(titles[section], 24, "Ink", true));
        var intro = Caption(descriptions[section], 14, "Muted");
        intro.Margin = new(0, 6, 0, 14); Form.Children.Add(intro);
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

    void Row(string title, string hint, FrameworkElement control, bool indent = false)
    {
        var dock = new DockPanel { Margin = new(indent ? 20 : 0, 0, 0, 0) };
        DockPanel.SetDock(control, Dock.Right);
        control.VerticalAlignment = VerticalAlignment.Center;
        dock.Children.Add(control);
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 12, 0) };
        left.Children.Add(Caption(title, 14, "Ink", true));
        var note = Caption(hint, 13, "Muted"); note.Margin = new(0, 5, 0, 0); left.Children.Add(note);
        dock.Children.Add(left);
        Form.Children.Add(new Border { BorderThickness = new(0, 0, 0, 1), BorderBrush = Paint("Line"), Padding = new(0, 17, 0, 17), Child = dock });
    }

    ComboBox Selector(string[] values, int index, Action<int> select)
    {
        var combo = new ComboBox
        {
            ItemsSource = values,
            SelectedIndex = Math.Max(index, 0),
            MinWidth = 116,
            MaxWidth = 224,
            MaxDropDownHeight = 310,
            FontSize = 13,
            IsTextSearchEnabled = true
        };
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedIndex < 0) return;
            select(combo.SelectedIndex);
            RenderSection();
        };
        return combo;
    }

    void AppearancePanel()
    {
        var choices = new StackPanel { Orientation = Orientation.Horizontal };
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
                var mark = new Border { Width = 25, Height = 3, Background = ColorOf("#539AEC"), CornerRadius = new(2) };
                Canvas.SetLeft(mark, 40); Canvas.SetTop(mark, y); canvas.Children.Add(mark);
            }
            stack.Children.Add(new Border
            {
                Child = canvas,
                CornerRadius = new(8),
                Padding = new(3),
                BorderThickness = new(2),
                BorderBrush = Paint(draft.Theme == mode ? "Link" : "Line")
            });
            var label = Caption(name, 12, draft.Theme == mode ? "Link" : "Muted"); label.HorizontalAlignment = HorizontalAlignment.Center;
            label.Margin = new(0, 5, 0, 0); stack.Children.Add(label);
            var choose = ActionButton(name, () => { draft = draft with { Theme = mode }; RenderSection(); });
            choose.Background = Brushes.Transparent; choose.Padding = new(4); choose.Content = stack; choose.Tag = mode;
            System.Windows.Automation.AutomationProperties.SetName(choose, name);
            choices.Children.Add(choose);
        }
        Row(L("颜色模式", "Color mode"), L("可跟随 Windows 自动切换", "Match Windows or choose a fixed mode."), choices);
        var fonts = new[] { L("系统", "System") }.Concat(Installed.Value).ToArray();
        Row(L("字体", "Font"), L("应用于菜单、控件和对话", "Menus, controls and conversations"),
            Selector(fonts, Math.Max(0, Array.IndexOf(fonts, draft.Font)), i => draft = draft with { Font = i == 0 ? "" : fonts[i] }));
        Row(L("正文字号", "Message size"), L("仅调整对话正文", "Only affects message text"),
            Selector(Enumerable.Range(12, 11).Select(i => $"{i} px").ToArray(), draft.TextSize - 12, i => draft = draft with { TextSize = i + 12 }));
        var preview = Caption(L("预览", "Preview"), 12, "Muted"); preview.Margin = new(0, 22, 0, 12); Form.Children.Add(preview);
        Form.Children.Add(new Border
        {
            Background = Paint("Bubble"),
            CornerRadius = new(15),
            Padding = new(16, 10, 16, 10),
            HorizontalAlignment = HorizontalAlignment.Right,
            Child = Caption(L("请帮我检查这个方案。", "Could you review this plan?"), draft.TextSize)
        });
        var answer = Caption(L("可以，我会逐项检查并说明原因。", "Yes. I’ll check each step and explain my findings."), draft.TextSize);
        answer.Margin = new(0, 16, 0, 0); Form.Children.Add(answer);
    }

    Ui.TextBox Field(string title, string value, Action<string> update, string? file = null, Button? choose = null)
    {
        var name = Caption(title, 13, "Muted"); name.Margin = new(0, 12, 0, 5); Form.Children.Add(name);
        var panel = new DockPanel();
        var input = new Ui.TextBox { Text = value, PlaceholderText = L("使用工具默认模型", "Use CLI default"), Padding = new(8, 7, 8, 7), VerticalContentAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(input, title);
        input.TextChanged += (_, _) => update(input.Text.Trim());
        if (choose != null)
        {
            DockPanel.SetDock(choose, Dock.Right); panel.Children.Add(choose);
        }
        if (file != null)
        {
            var browse = ActionButton(L("浏览…", "Browse…"), () =>
            {
                var picker = new OpenFileDialog { Title = title, Filter = $"{file}|{file}|*.exe|*.exe" };
                if (picker.ShowDialog(this) == true) input.Text = picker.FileName;
            });
            DockPanel.SetDock(browse, Dock.Right); panel.Children.Add(browse);
        }
        var clear = ActionButton("×", input.Clear);
        clear.ToolTip = L("清空并使用默认值", "Clear override"); DockPanel.SetDock(clear, Dock.Right); panel.Children.Add(clear);
        panel.Children.Add(input);
        Form.Children.Add(new Border { BorderBrush = Paint("Line"), BorderThickness = new(1), Background = Paint("Field"), CornerRadius = new(7), Padding = new(3), Child = panel });
        return input;
    }

    string? ToolError(string path, string file)
    {
        if (path.Length == 0) return null;
        if (!System.IO.Path.IsPathFullyQualified(path) || !File.Exists(path))
            return L($"文件不存在，请选择 {file} 的完整路径。", $"File not found. Select the full path to {file}.");
        if (!file.Equals(System.IO.Path.GetFileName(path), StringComparison.OrdinalIgnoreCase) || !Runner.IsConsoleProgram(path))
            return L($"请选择命令行工具 {file}，请勿选择桌面应用。", $"Select the {file} command-line tool, not the desktop app.");
        return null;
    }

    readonly Dictionary<string, (string Path, DateTime Until, ToolReport Report)> modelCache = new();
    readonly List<System.Threading.CancellationTokenSource> probes = new();

    void CancelProbes()
    {
        foreach (var probe in probes.ToArray()) probe.Cancel();
    }

    async Task<ToolReport> QueryModels(string target, string path, bool force, System.Threading.CancellationToken token)
    {
        if (!force && modelCache.TryGetValue(target, out var cached) && cached.Path == path && cached.Until > DateTime.UtcNow)
            return cached.Report;
        modelCache.Remove(target);
        var report = await vm.Detect(path, target, token);
        token.ThrowIfCancellationRequested();
        if (report.Models.Length > 0 && report.SignedIn)
            modelCache[target] = (path, DateTime.UtcNow.AddMinutes(5), report);
        return report;
    }

    static ContextMenu AttachModelMenu(Button choose)
    {
        var menu = new ContextMenu { PlacementTarget = choose, Placement = PlacementMode.Bottom, MaxHeight = 380 };
        choose.ContextMenu = menu;
        // Let the outside press dismiss the menu without also starting a new button click.
        menu.Opened += (_, _) => choose.IsHitTestVisible = false;
        menu.Closed += (_, _) => choose.IsHitTestVisible = true;
        choose.Click += (_, _) => menu.IsOpen = !menu.IsOpen;
        return menu;
    }

    string ModelMenu(ContextMenu menu, ModelOption[] models, string selected, Action<string> select, Action edit)
    {
        menu.Items.Clear();
        var preferred = models.FirstOrDefault(m => m.IsDefault);
        var label = L("跟随工具默认值", "CLI default") + (preferred == null ? "" : $" ({preferred.Name})");
        void Add(string text, string id)
        {
            bool active = id == selected;
            var item = new MenuItem { Header = text, ToolTip = id.Length == 0 ? text : id, IsChecked = active, Icon = CheckMarkIcon(active) };
            item.Click += (_, _) => select(id);
            menu.Items.Add(item);
        }
        Add(label, "");
        foreach (var option in models)
            Add(option.Name + (option.IsDefault ? L("  ·  默认", "  ·  Default") : ""), option.Id);
        menu.Items.Add(new Separator());
        var custom = new MenuItem { Header = L("自定义模型 ID…", "Custom model ID…"), Icon = CheckMarkIcon(false) };
        custom.Click += (_, _) => edit();
        menu.Items.Add(custom);
        return label;
    }

    void ToolField(Assistant assistant)
    {
        var target = assistant.Id;
        string file = assistant.Command + ".exe";
        string key = assistant.EnvKey;
        var input = Field(L("命令行工具 ", "Command-line tool ") + file, draft.For(target).Exe,
            value => draft = draft.Update(target, draft.For(target) with { Exe = value }), file);
        var status = Caption("", 13);
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        var row = new DockPanel();
        DockPanel.SetDock(actions, Dock.Right);
        row.Children.Add(actions);
        row.Children.Add(status);
        Form.Children.Add(row);
        var guide = ActionButton(L("安装指南 ↗", "Install guide ↗"), () =>
        {
            var url = assistant.InstallUrl;
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (Exception) { status.Text = url; }
        });
        var refresh = ActionButton(L("重新检测", "Detect again"), null);
        actions.Children.Add(guide);
        actions.Children.Add(refresh);
        var choose = ActionButton(L("选择模型  ▾", "Choose model  ▾"), null);
        var model = Field(L("默认模型（可选）", "Default model (optional)"), draft.Model(target),
            value => draft = draft.Update(target, draft.For(target) with { Model = value }), choose: choose);
        var menu = AttachModelMenu(choose);
        model.ToolTip = L("可直接输入模型 ID", "You can type a model ID here");

        void Populate(ModelOption[] models) => model.PlaceholderText =
            ModelMenu(menu, models, draft.Model(target), id => { model.Text = id; Populate(models); }, () => { model.Focus(); model.SelectAll(); });

        System.Threading.CancellationTokenSource? pending = null;
        async void Refresh(bool force)
        {
            pending?.Cancel();
            var custom = input.Text.Trim();
            bool overridden = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(key));
            var path = vm.Find(target, draft);
            var error = ToolError(custom, file);
            if (overridden && path == null) error = L($"请检查环境变量 {key}", $"Check {key}");
            if (overridden && path != null) error ??= ToolError(path, file);
            input.PlaceholderText = path ?? L($"自动查找 {file}", $"Auto-detect {file}");
            input.ToolTip = path ?? file;
            guide.Visibility = path == null || error != null ? Visibility.Visible : Visibility.Collapsed;
            refresh.IsEnabled = true;
            status.Foreground = Paint("Warning");
            Populate([]);
            if (path == null || error != null)
            {
                status.Text = error ?? L($"未找到 {file}，请安装或浏览选择。", $"Install or locate {file}.");
                return;
            }
            var prefix = overridden ? key + " · " : "";
            status.Foreground = Paint("Muted");
            // Do not execute a newly typed path until the user confirms it.
            if (!force && !overridden && custom.Length > 0 && custom != current.For(target).Exe)
            {
                status.Text = L("确认路径可信后，点击「重新检测」获取模型。", "If you trust this file, click Detect again to list models.");
                return;
            }
            void Show(ToolReport report)
            {
                Populate(report.Models);
                var count = report.Models.Length;
                if (!report.SignedIn || count == 0) status.Foreground = Paint("Warning");
                status.Text = prefix + report.Version + (report.SignedIn ? L(" · 已登录", " · Signed in") : L(" · 未确认登录", " · Sign-in unconfirmed")) +
                    (count > 0 ? L($" · {count} 个模型选项", count == 1 ? " · 1 model option" : $" · {count} model options") : L(" · 未获取到模型，可手动输入 ID", " · No models found. Enter an ID manually."));
            }
            using var request = new System.Threading.CancellationTokenSource();
            pending = request;
            probes.Add(request);
            refresh.IsEnabled = false;
            status.Text = prefix + L("正在检测版本、登录状态和模型…", "Checking version, sign-in and models…");
            try
            {
                var report = await QueryModels(target, path, force, request.Token);
                if (!request.IsCancellationRequested) Show(report);
            }
            catch (Exception)
            {
                if (request.IsCancellationRequested) return;
                status.Foreground = Paint("Warning");
                status.Text = prefix + L("检测失败，请重试或手动输入模型 ID。", "Detection failed. Retry or type a model ID.");
            }
            finally
            {
                probes.Remove(request);
                if (pending == request) { pending = null; refresh.IsEnabled = true; }
            }
        }
        refresh.Click += (_, _) => Refresh(true);
        input.TextChanged += (_, _) => Refresh(false);
        Refresh(false);
    }

    void ToolsPanel()
    {
        var assistants = Assistants.All.Where(a => !InGuide || draft.Selected(a.Id)).ToArray();
        var roles = new UniformGrid { Columns = Math.Min(3, assistants.Length), Margin = new(0, 0, 0, 8) };
        Form.Children.Add(roles);
        foreach (var a in assistants)
        {
            var id = a.Id;
            var config = draft.For(id);
            bool active = config.HostEnabled || config.TargetEnabled;
            var box = new StackPanel();
            var header = new DockPanel();
            if (!active)
            {
                var badge = Caption(L("未启用", "Disabled"), 11, "Muted");
                badge.VerticalAlignment = VerticalAlignment.Center;
                DockPanel.SetDock(badge, Dock.Right);
                header.Children.Add(badge);
            }
            header.Children.Add(AssistantLabel(id, a.Name, 15, active ? "Ink" : "Muted", true, 18));
            box.Children.Add(header);
            void Role(string name, string text, bool enabled, bool available, Action<bool> change)
            {
                var check = new CheckBox { Name = name + id, Content = text, IsChecked = enabled,
                    IsEnabled = available, Foreground = Paint(active ? "Ink" : "Muted"), Margin = new(0, 6, 0, 0) };
                check.Click += (_, _) => { change(check.IsChecked == true); RenderSection(); };
                box.Children.Add(check);
            }
            Role("Host_", L("发起协作", "Send requests"), config.HostEnabled, a.CanHost && (!InGuide || config.TargetEnabled),
                b => draft = draft.Update(id, draft.For(id) with { HostEnabled = b }));
            Role("Target_", L("接收任务", "Receive tasks"), config.TargetEnabled, a.Callable && (!InGuide || config.HostEnabled),
                b => draft = draft.Update(id, draft.For(id) with { TargetEnabled = b }));
            roles.Children.Add(new Border { Child = box, Background = Paint("Field"), CornerRadius = new(7),
                Opacity = active ? 1.0 : 0.58,
                Margin = new(0, 0, 6, 0), Padding = new(12, 10, 8, 12) });
        }
        if (!SkillSetup.Directions(draft).Any())
        {
            if (InGuide) SaveButton.IsEnabled = false;
            Form.Children.Add(Caption(L("请至少选择一位发起方和另一位接收方。", "Select a sender and a different recipient."), 13, "Warning"));
        }
        foreach (var assistant in Assistants.All.Where(a => a.Callable && draft.For(a.Id).TargetEnabled))
        {
            var heading = AssistantLabel(assistant.Id, assistant.Name, 16, "Ink", true, 20);
            heading.Margin = new(0, 15, 0, 0);
            Form.Children.Add(heading);
            ToolField(assistant);
        }
        var help = Caption(L("命令行 --model 优先。程序路径环境变量优先于此处的设置。", "--model takes priority. Executable environment variables override these paths."), 13, "Muted");
        Form.Children.Add(new Expander { Header = L("高级说明", "Advanced"), Content = help, Margin = new(0, 16, 0, 0) });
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
        var minimize = new Ui.ToggleSwitch { Name = "MinimizeToTray", IsChecked = draft.MinimizeToTray };
        minimize.Click += (_, _) => draft = draft with { MinimizeToTray = minimize.IsChecked == true };
        Row(L("最小化到系统托盘", "Minimize to system tray"),
            L("开启后，点击任务栏图标最小化也会隐藏任务栏按钮。关闭则保留按钮。", "When on, minimizing hides the taskbar button, even if you minimize from the taskbar. Turn off to keep it visible."), minimize);
        var close = new Ui.ToggleSwitch { Name = "CloseToTray", IsChecked = draft.CloseToTray };
        close.Click += (_, _) => draft = draft with { CloseToTray = close.IsChecked == true };
        Row(L("关闭窗口时最小化到托盘", "Close to system tray"),
            L("开启后，点击 × 隐藏到托盘。单击托盘图标恢复窗口，右键选择「退出」可彻底关闭。", "When on, clicking × hides the window in the tray. Click the tray icon to restore or right-click and choose Exit to quit."), close);
    }
}

