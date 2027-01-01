using AgentRally.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using System.Diagnostics;

namespace Desktop;

public partial class MainWindow
{
    readonly Dictionary<string, (string Path, DateTime Until, ToolReport Report)> modelCache = new();
    readonly List<CancellationTokenSource> probes = new();
    readonly HashSet<string> expandedTools = new(StringComparer.Ordinal);
    bool expandedToolsInitialized;
    readonly SemaphoreSlim detectionSlots = new(3);
    string connectionSearch = "";

    // Keep controls and their pending edits intact when filtering a long catalog.
    Action<Assistant, Control> AssistantSearch(int count, bool connections)
    {
        if (count <= 3) return (_, _) => { };
        var rows = new List<(Assistant Agent, Control Card)>();
        var search = new TextBox
        {
            Name = "AssistantSearch",
            Watermark = L("按助手名称或命令搜索", "Search by assistant name or command"),
            Text = connections ? connectionSearch : "",
            Margin = new Thickness(0, 0, 0, 8)
        };
        var empty = Caption(L("没有匹配的助手", "No matching assistants"), 13, "Muted");
        empty.IsVisible = false;
        Form.Children.Add(search);
        Form.Children.Add(empty);
        bool Matches(Assistant a)
        {
            var query = search.Text?.Trim() ?? "";
            return a.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                a.Id.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                a.Command.Contains(query, StringComparison.OrdinalIgnoreCase);
        }
        search.TextChanged += (_, _) =>
        {
            if (connections) connectionSearch = search.Text ?? "";
            foreach (var (agent, card) in rows) card.IsVisible = Matches(agent);
            empty.IsVisible = !rows.Any(row => row.Card.IsVisible);
        };
        return (agent, card) =>
        {
            rows.Add((agent, card));
            card.IsVisible = Matches(agent);
            if (rows.Count == count) empty.IsVisible = !rows.Any(row => row.Card.IsVisible);
        };
    }

    string EffortLabel(string level, bool verbose = false) => level.ToLowerInvariant() switch
    {
        "" => verbose ? L("跟随工具默认", "CLI default") : L("跟随默认", "Default"),
        "none" => L("关闭", "None"),
        "low" => L("低", "Low"),
        "medium" => L("中", "Medium"),
        "high" => L("高", "High"),
        "xhigh" => L("极高", "Extra high"),
        "max" => L("最高", "Max"),
        _ => level
    };

    void CancelProbes()
    {
        foreach (var probe in probes.ToArray()) probe.Cancel();
    }

    async Task<ToolReport> QueryModels(string target, string path, bool force, CancellationToken token)
    {
        if (!force && modelCache.TryGetValue(target, out var cached) && cached.Path == path && cached.Until > DateTime.UtcNow)
            return cached.Report;
        modelCache.Remove(target);
        await detectionSlots.WaitAsync(token);
        ToolReport report;
        try { report = await vm.Detect(path, target, token); }
        finally { detectionSlots.Release(); }
        token.ThrowIfCancellationRequested();
        if (report.CanCache)
            modelCache[target] = (path, DateTime.UtcNow.AddMinutes(5), report);
        return report;
    }

    string AuthLabel(ToolReport report) => report.OpenCode switch
    {
        { Compatible: false } => L($"接收任务需要 {OpenCode.VerifiedVersion}", $"Receiving requires {OpenCode.VerifiedVersion}"),
        { CredentialProviders: null } => L("凭据状态未知", "Credentials unknown"),
        { CredentialProviders: 0 } => L("未检测到凭据", "No credentials detected"),
        { CredentialProviders: int n } => L($"{n} 家供应商已配置凭据", $"Credentials configured for {n} {(n == 1 ? "provider" : "providers")}"),
        _ => report.SignedIn ? L("已登录", "Signed in") : L("未确认登录", "Sign-in unconfirmed")
    };

    string DiscoverySummary(ToolReport report)
    {
        var summary = report.Version + " · " + AuthLabel(report);
        if (report.OpenCode is { Compatible: false }) return summary;
        int n = report.Models.Length;
        return summary + (n > 0 ? L($" · {n} 个模型", n == 1 ? " · 1 model" : $" · {n} models") :
            L(" · 未获取到模型，可手动输入 ID", " · No models found. Enter an ID manually."));
    }

    static ContextMenu AttachModelMenu(Button choose)
    {
        var menu = new ContextMenu();
        choose.ContextMenu = menu;
        choose.Click += (_, _) =>
        {
            if (menu.IsOpen) menu.Close();
            else menu.Open(choose);
        };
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
            var item = new MenuItem { Header = (active ? "✓  " : "     ") + text };
            ToolTip.SetTip(item, id.Length == 0 ? text : id);
            item.Click += (_, _) => select(id);
            menu.Items.Add(item);
        }
        Add(label, "");
        foreach (var option in models)
            Add(option.Name + (option.IsDefault ? L("  ·  默认", "  ·  Default") : ""), option.Id);
        menu.Items.Add(new Separator());
        var custom = new MenuItem { Header = "     " + L("自定义模型 ID…", "Custom model ID…") };
        custom.Click += (_, _) => edit();
        menu.Items.Add(custom);
        return label;
    }

    const string AgyWinInstallCommand = "irm https://antigravity.google/cli/install.ps1 | iex";
    const string AgyUnixInstallCommand = "curl -fsSL https://antigravity.google/cli/install.sh | sh";

    async Task RunAgyCliInstallAsync(TextBlock status, Button trigger, Action onCompleted)
    {
        if (!OperatingSystem.IsWindows())
        {
            var unixMsg = L(
                $"将在剪贴板复制官方安装命令，请在终端中运行：\n\n{AgyUnixInstallCommand}\n\n安装完成后点击「重新检测」。是否复制？",
                $"Copy the official installer command and run it in your terminal:\n\n{AgyUnixInstallCommand}\n\nThen click Detect again. Copy command now?");
            if (await ConfirmDialogAsync(L("安装 Antigravity CLI", "Install Antigravity CLI"), unixMsg))
            {
                CopyMarkdownText(AgyUnixInstallCommand);
                status.Foreground = Paint("Link");
                status.Text = L("已复制安装命令，请在终端执行后点击「重新检测」。", "Command copied. Run it in your terminal, then click Detect again.");
            }
            return;
        }

        var message = L(
            $"将打开 PowerShell 执行官方安装脚本：\n\n{AgyWinInstallCommand}\n\n安装完成后可按提示登录，关闭窗口后会自动重新检测。继续？",
            $"Open PowerShell and run the official installer:\n\n{AgyWinInstallCommand}\n\nSign in if prompted. AgentRally will detect again after the window closes. Continue?");
        if (!await ConfirmDialogAsync(L("一键安装 Antigravity CLI", "Install Antigravity CLI"), message))
            return;

        trigger.IsEnabled = false;
        status.Foreground = Paint("Muted");
        status.Text = L("正在 PowerShell 中安装 Antigravity CLI…", "Installing Antigravity CLI in PowerShell…");
        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoExit -Command \"{AgyWinInstallCommand}\"",
                UseShellExecute = true
            });
            if (process != null) await process.WaitForExitAsync();
            if (IsLoaded) onCompleted();
        }
        catch (Exception ex)
        {
            if (IsLoaded)
            {
                status.Foreground = Paint("Warning");
                status.Text = L("无法启动 PowerShell：", "Could not launch PowerShell: ") + ex.Message;
            }
        }
        finally
        {
            if (IsLoaded) trigger.IsEnabled = true;
        }
    }

    void ToolField(Assistant assistant, Panel container, Action<string?, string?>? onMetaUpdate = null)
    {
        var target = assistant.Id;
        string file = SettingsLogic.ExecutableFileName(assistant.Command);
        string key = assistant.EnvKey;
        var openCode = assistant.Discovery == DiscoveryProtocol.OpenCodeModels;
        var names = openCode && OperatingSystem.IsWindows() ? "opencode.exe / opencode-cli.exe" : file;
        var input = Field(L("命令行工具 ", "Command-line tool ") + names, draft.For(target).Exe,
            value => draft = draft.Update(target, draft.For(target) with { Exe = value }), file, container: container);
        input.Name = ControlName("Exe_", target);

        var status = Caption("", 13);
        status.Name = ControlName("Detection_", target);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
        DockPanel.SetDock(actions, Dock.Right);
        row.Children.Add(actions);
        row.Children.Add(status);
        container.Children.Add(row);

        var guide = ActionButton(L("安装指南 ↗", "Install guide ↗"), () =>
        {
            if (Uri.TryCreate(assistant.InstallUrl, UriKind.Absolute, out var uri))
                OpenMarkdownLink(uri);
        });
        Button? installCli = null;
        if (target == "antigravity")
        {
            installCli = ActionButton(L("一键安装 CLI", "Install CLI"), null);
            installCli.Name = "InstallCli_antigravity";
            installCli.Classes.Clear();
            installCli.Classes.Add("control");
            actions.Children.Add(installCli);
        }
        var refresh = ActionButton(L("重新检测", "Detect again"), null);
        refresh.Name = ControlName("RefreshTool_", target);
        actions.Children.Add(guide);
        actions.Children.Add(refresh);

        var choose = ActionButton(L("选择模型  ▾", "Choose model  ▾"), null);
        choose.Name = ControlName("ChooseModel_", target);

        Panel modelHost = container;
        if (assistant.EffortLevels.Count > 0)
        {
            var pair = new Grid();
            pair.ColumnDefinitions.Add(new ColumnDefinition(2, GridUnitType.Star));
            pair.ColumnDefinitions.Add(new ColumnDefinition(12, GridUnitType.Pixel));
            pair.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star) { MinWidth = 148 });
            var leftCol = new StackPanel();
            Grid.SetColumn(leftCol, 0);
            pair.Children.Add(leftCol);

            var rightCol = new StackPanel();
            Grid.SetColumn(rightCol, 2);
            var effortTitle = Caption(L("思考强度", "Reasoning effort"), 13, "Muted");
            effortTitle.Margin = new Thickness(0, 12, 0, 5);
            rightCol.Children.Add(effortTitle);
            var effortValues = assistant.EffortLevels.Prepend("").ToArray();
            var effortLabels = effortValues.Select(v => EffortLabel(v, verbose: true)).ToArray();
            var currentEffort = draft.Effort(target);
            int effortIndex = Math.Max(0, Array.FindIndex(effortValues, v => v.Equals(currentEffort, StringComparison.OrdinalIgnoreCase)));
            var effortBox = new ComboBox
            {
                Name = ControlName("Effort_", target),
                ItemsSource = effortLabels,
                SelectedIndex = effortIndex,
                Height = 38,
                FontSize = 13,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            int lastEffortIndex = effortIndex;
            effortBox.SelectionChanged += (_, _) =>
            {
                if (effortBox.SelectedIndex < 0 || effortBox.SelectedIndex == lastEffortIndex) return;
                lastEffortIndex = effortBox.SelectedIndex;
                draft = draft.Update(target, draft.For(target) with { Effort = effortValues[lastEffortIndex] });
                onMetaUpdate?.Invoke(null, null);
            };
            rightCol.Children.Add(effortBox);
            pair.Children.Add(rightCol);
            container.Children.Add(pair);
            modelHost = leftCol;
        }

        string? detectedDefaultModel = null;
        string? detectedState = null;
        var model = Field(L("默认模型（可选）", "Default model (optional)"), draft.Model(target),
            value =>
            {
                draft = draft.Update(target, draft.For(target) with { Model = value });
                onMetaUpdate?.Invoke(detectedDefaultModel, detectedState);
            }, choose: choose, container: modelHost);
        model.Name = ControlName("Model_", target);
        var picker = BindModelPicker(choose, assistant, () => model.Text?.Trim() ?? "", () => { model.Focus(); model.SelectAll(); });
        ToolTip.SetTip(model, openCode ? "provider/model · provider/model#variant" : L("可直接输入模型 ID", "You can type a model ID here"));
        if (openCode)
        {
            var hint = Caption(L("仅接收只读任务。可搜索或输入 供应商/模型。模型列表包含无需登录的选项，实际可用性取决于供应商配置。",
                "Read-only requests. Search or enter provider/model. Some models work without credentials. Availability depends on provider settings."), 12, "Muted");
            hint.Margin = new Thickness(0, 6, 0, 0);
            container.Children.Add(hint);
        }

        void Populate(ModelOption[] models)
        {
            detectedDefaultModel = models.FirstOrDefault(m => m.IsDefault)?.Name;
            model.Watermark = picker(models, id => { model.Text = id; Populate(models); });
            onMetaUpdate?.Invoke(detectedDefaultModel, detectedState);
        }

        CancellationTokenSource? pending = null;
        async void Refresh(bool force)
        {
            pending?.Cancel();
            var custom = (input.Text ?? "").Trim();
            bool overridden = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(key));
            var path = vm.Find(target, draft);
            var error = SettingsLogic.ValidateToolPath(custom, file, Chinese);
            if (overridden && path == null) error = L($"请检查环境变量 {key}", $"Check {key}");
            if (overridden && path != null) error ??= SettingsLogic.ValidateToolPath(path, file, Chinese);
            input.Watermark = path ?? L($"自动查找 {file}", $"Auto-detect {file}");
            ToolTip.SetTip(input, path ?? file);
            bool missingOrError = path == null || error != null;
            guide.IsVisible = missingOrError;
            if (installCli != null) installCli.IsVisible = missingOrError;
            refresh.IsEnabled = true;
            if (openCode) choose.IsEnabled = true;
            status.Foreground = Paint("Warning");
            detectedState = missingOrError ? L("未找到 CLI", "CLI missing") : null;
            Populate([]);
            if (path == null || error != null)
            {
                status.Text = error ?? L($"未找到 {file}，请安装或浏览选择。", $"Install or locate {file}.");
                return;
            }
            var prefix = overridden ? key + " · " : "";
            status.Foreground = Paint("Muted");
            if (!force && !overridden && custom.Length > 0 && custom != current.For(target).Exe)
            {
                status.Text = L("确认路径可信后，点击「重新检测」获取模型。", "If you trust this file, click Detect again to list models.");
                return;
            }

            void Show(ToolReport report)
            {
                detectedState = AuthLabel(report);
                Populate(report.Models);
                status.Foreground = Paint(report.CanCache ? "Success" : "Warning");
                status.Text = prefix + DiscoverySummary(report);
                if (report.OpenCode is { Compatible: false }) guide.IsVisible = true;
            }

            using var request = new CancellationTokenSource();
            pending = request;
            probes.Add(request);
            refresh.IsEnabled = false;
            if (openCode) choose.IsEnabled = false;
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
                detectedState = L("检测失败", "Check failed");
                onMetaUpdate?.Invoke(detectedDefaultModel, detectedState);
                status.Text = prefix + L("检测失败，请重试或手动输入模型 ID。", "Detection failed. Retry or type a model ID.");
            }
            finally
            {
                probes.Remove(request);
                if (pending == request) { pending = null; refresh.IsEnabled = choose.IsEnabled = true; }
            }
        }

        if (installCli != null) installCli.Click += async (_, _) => await RunAgyCliInstallAsync(status, installCli, () => Refresh(true));
        refresh.Click += (_, _) => Refresh(true);
        input.TextChanged += (_, _) => Refresh(false);
        Refresh(false);
    }

    void ToolsPanel()
    {
        var assistants = AgentRegistry.All;
        var addSearchRow = AssistantSearch(assistants.Count, connections: true);
        if (!expandedToolsInitialized)
        {
            expandedToolsInitialized = true;
            var initial = assistants.FirstOrDefault(a => draft.Selected(a.Id))?.Id ?? assistants.FirstOrDefault()?.Id;
            if (initial != null) expandedTools.Add(initial);
        }

        foreach (var a in assistants)
        {
            var id = a.Id;
            var config = draft.For(id);
            bool active = config.HostEnabled || config.TargetEnabled;
            bool expanded = expandedTools.Contains(id);

            var chevron = Caption(expanded ? "▾" : "▸", 13, "Muted");
            chevron.Width = 18;
            var summary = Caption("", 12, "Muted");
            summary.TextWrapping = TextWrapping.NoWrap;
            summary.TextTrimming = TextTrimming.CharacterEllipsis;
            summary.HorizontalAlignment = HorizontalAlignment.Right;

            string? lastDefaultModel = null;
            string? lastProbeState = null;
            void UpdateSummary(string? defaultModel = null, string? probeState = null)
            {
                if (defaultModel != null) lastDefaultModel = defaultModel;
                if (probeState != null) lastProbeState = probeState;
                var latest = draft.For(id);
                var role = (latest.HostEnabled, latest.TargetEnabled) switch
                {
                    (true, true) => L("双向", "Send & receive"),
                    (true, false) => L("仅发起", "Send only"),
                    (false, true) => L("仅接收", "Receive only"),
                    _ => L("未启用", "Disabled")
                };
                var parts = new List<string>(4) { role };
                if (latest.TargetEnabled && a.Callable)
                {
                    var m = latest.Model.Length > 0 ? latest.Model : (lastDefaultModel ?? L("默认模型", "CLI default"));
                    parts.Add(m);
                    if (latest.Effort.Length > 0) parts.Add(EffortLabel(latest.Effort));
                    if (!string.IsNullOrEmpty(lastProbeState)) parts.Add(lastProbeState);
                }
                summary.Text = string.Join(" · ", parts);
            }
            UpdateSummary();

            var headerLeft = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            headerLeft.Children.Add(chevron);
            headerLeft.Children.Add(AssistantLabel(id, a.Name, 15, active ? "Ink" : "Muted", true, 18));

            var headerDock = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(headerLeft, Dock.Left);
            headerDock.Children.Add(headerLeft);
            summary.Margin = new Thickness(14, 0, 0, 0);
            headerDock.Children.Add(summary);

            var headerBtn = ActionButton("", null);
            headerBtn.Name = ControlName("Accordion_", id);
            headerBtn.Content = headerDock;
            headerBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
            headerBtn.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            headerBtn.Padding = new Thickness(14, 11);

            var body = new StackPanel
            {
                Margin = new Thickness(14, 0, 14, 14),
                IsVisible = expanded
            };
            body.Children.Add(new Border
            {
                Height = 1,
                Background = Paint("Line"),
                Margin = new Thickness(0, 0, 0, 12)
            });

            var roleRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 4), VerticalAlignment = VerticalAlignment.Center };
            var roleTitle = Caption(L("协作角色", "Roles"), 13, "Muted");
            roleTitle.Margin = new Thickness(0, 0, 16, 0);
            roleRow.Children.Add(roleTitle);

            void Role(string name, string text, bool enabled, bool available, Action<bool> change)
            {
                var check = new CheckBox
                {
                    Name = ControlName(name, id),
                    Content = text,
                    IsChecked = enabled,
                    IsEnabled = available,
                    Foreground = Paint(active ? "Ink" : "Muted"),
                    Margin = new Thickness(0, 0, 18, 0)
                };
                bool lastChecked = enabled;
                check.IsCheckedChanged += (_, _) =>
                {
                    var next = check.IsChecked == true;
                    if (next == lastChecked) return;
                    lastChecked = next;
                    expandedTools.Add(id);
                    change(next);
                    RenderSection();
                };
                roleRow.Children.Add(check);
            }

            Role("Host_", L("发起协作", "Send requests"), config.HostEnabled, a.CanHost,
                b => draft = draft.Update(id, draft.For(id) with { HostEnabled = b }));
            Role("Target_", L("接收任务", "Receive tasks"), config.TargetEnabled, a.Callable,
                b => draft = draft.Update(id, draft.For(id) with { TargetEnabled = b }));
            body.Children.Add(roleRow);

            bool configured = false;
            void EnsureFields()
            {
                if (configured || !a.Callable || !config.TargetEnabled) return;
                // Lazy expansion happens after styling. Assign control names before attaching.
                var fields = new StackPanel();
                ToolField(a, fields, UpdateSummary);
                body.Children.Add(fields);
                configured = true;
            }
            if (expanded || assistants.Count <= 3) EnsureFields();
            if (config.HostEnabled && !(a.Callable && config.TargetEnabled))
            {
                var note = Caption(L("当前仅作为发起方，无需配置命令行工具、模型和思考强度。", "Send only. No CLI, model or effort configuration needed."), 12, "Muted");
                note.Margin = new Thickness(0, 6, 0, 0);
                body.Children.Add(note);
            }

            headerBtn.Click += (_, _) =>
            {
                bool next = !body.IsVisible;
                body.IsVisible = next;
                chevron.Text = next ? "▾" : "▸";
                if (next) { expandedTools.Add(id); EnsureFields(); }
                else expandedTools.Remove(id);
            };

            var cardStack = new StackPanel();
            cardStack.Children.Add(headerBtn);
            cardStack.Children.Add(body);
            var card = new Border
            {
                Child = cardStack,
                Background = Paint("Card"),
                BorderBrush = Paint("CardBorder"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Opacity = active ? 1.0 : 0.72,
                Margin = new Thickness(0, 0, 0, 8)
            };
            addSearchRow(a, card);
            Form.Children.Add(card);
        }

        if (!SkillSetup.Directions(draft).Any())
            Form.Children.Add(Caption(L("请至少选择一位发起方和另一位接收方。", "Select a sender and a different recipient."), 13, "Warning"));
        var help = Caption(L("命令行 --model 和 --effort 优先。程序路径环境变量优先于此处的设置。", "--model and --effort take priority. Executable environment variables override these paths."), 13, "Muted");
        Form.Children.Add(new Expander { Header = L("高级说明", "Advanced"), Content = help, Margin = new Thickness(0, 12, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch });
    }

    void GuideEnvironmentRows()
    {
        var selected = AgentRegistry.All.Where(a => draft.Selected(a.Id)).ToArray();
        foreach (var assistant in selected)
        {
            var target = assistant.Id;
            var config = draft.For(target);
            if (!assistant.Callable || !config.TargetEnabled)
            {
                var mutedStatus = Caption(L("仅发起协作（无需 CLI）", "Send only (no CLI needed)"), 12, "Muted");
                mutedStatus.Margin = new Thickness(0, 4, 0, 0);
                var mutedLeft = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
                mutedLeft.Children.Add(AssistantLabel(target, assistant.Name, 15, "Muted", true, 18));
                mutedLeft.Children.Add(mutedStatus);
                var mutedDock = new DockPanel { Name = ControlName("Env_", target) };
                if (assistant.Callable)
                {
                    var restore = ActionButton(L("恢复接收", "Enable receiving"), () =>
                    {
                        draft = draft.Update(target, draft.For(target) with { TargetEnabled = true });
                        RenderSection();
                    });
                    restore.Name = ControlName("RestoreTarget_", target);
                    restore.VerticalAlignment = VerticalAlignment.Center;
                    DockPanel.SetDock(restore, Dock.Right);
                    mutedDock.Children.Add(restore);
                }
                mutedDock.Children.Add(mutedLeft);
                Form.Children.Add(new Border
                {
                    Child = mutedDock,
                    Background = Paint("Card"),
                    BorderBrush = Paint("CardBorder"),
                    BorderThickness = new Thickness(1),
                    Opacity = 0.78,
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(14, 11, 10, 11),
                    Margin = new Thickness(0, 0, 0, 8)
                });
                continue;
            }

            string file = SettingsLogic.ExecutableFileName(assistant.Command);
            string key = assistant.EnvKey;
            var status = Caption("", 12, "Muted");
            status.Margin = new Thickness(0, 4, 0, 0);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Spacing = 4 };
            Button? installCli = null;
            if (target == "antigravity")
            {
                installCli = ActionButton(L("一键安装 CLI", "Install CLI"), null);
                installCli.Name = "InstallCli_antigravity";
                installCli.Classes.Clear();
                installCli.Classes.Add("control");
                actions.Children.Add(installCli);
            }
            var canSendOnly = assistant.CanHost &&
                SkillSetup.Directions(draft.Update(target, config with { TargetEnabled = false })).Any();
            var sendOnly = ActionButton(L("仅作发起方", "Send only"), () =>
            {
                draft = draft.Update(target, draft.For(target) with { TargetEnabled = false });
                RenderSection();
            });
            sendOnly.Name = ControlName("SendOnly_", target);
            var browse = ActionButton(L("浏览…", "Browse…"), null);
            var guide = ActionButton(L("安装指南 ↗", "Install guide ↗"), () =>
            {
                if (Uri.TryCreate(assistant.InstallUrl, UriKind.Absolute, out var uri))
                    OpenMarkdownLink(uri);
            });
            var refresh = ActionButton(L("重新检测", "Detect again"), null);
            actions.Children.Add(sendOnly);
            actions.Children.Add(browse);
            actions.Children.Add(guide);
            actions.Children.Add(refresh);

            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            left.Children.Add(AssistantLabel(target, assistant.Name, 15, "Ink", true, 18));
            left.Children.Add(status);

            var dock = new DockPanel { Name = ControlName("Env_", target) };
            DockPanel.SetDock(actions, Dock.Right);
            dock.Children.Add(actions);
            dock.Children.Add(left);

            Form.Children.Add(new Border
            {
                Child = dock,
                Background = Paint("Card"),
                BorderBrush = Paint("CardBorder"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(14, 11, 10, 11),
                Margin = new Thickness(0, 0, 0, 8)
            });

            CancellationTokenSource? pending = null;
            async void Probe(bool force)
            {
                pending?.Cancel();
                var custom = draft.For(target).Exe.Trim();
                bool overridden = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(key));
                var path = vm.Find(target, draft);
                var error = SettingsLogic.ValidateToolPath(custom, file, Chinese);
                if (overridden && path == null) error = L($"请检查环境变量 {key}", $"Check {key}");
                if (overridden && path != null) error ??= SettingsLogic.ValidateToolPath(path, file, Chinese);
                bool missingOrError = path == null || error != null;
                if (installCli != null) installCli.IsVisible = missingOrError;
                sendOnly.IsVisible = missingOrError && canSendOnly;
                guide.IsVisible = missingOrError;
                browse.IsVisible = missingOrError;
                refresh.IsEnabled = true;
                if (missingOrError)
                {
                    status.Foreground = Paint("Warning");
                    status.Text = error ?? L($"未找到 {file}，请安装或浏览选择。", $"Install or locate {file}.");
                    return;
                }
                var prefix = overridden ? key + " · " : "";
                status.Foreground = Paint("Muted");
                ToolTip.SetTip(status, path);
                if (!force && !overridden && custom.Length > 0 && custom != current.For(target).Exe)
                {
                    status.Text = L("确认路径可信后，点击「重新检测」。", "If you trust this file, click Detect again.");
                    return;
                }
                using var request = new CancellationTokenSource();
                pending = request;
                probes.Add(request);
                refresh.IsEnabled = false;
                status.Text = prefix + L("正在检测版本和登录状态…", "Checking version and sign-in…");
                try
                {
                    var report = await QueryModels(target, path!, force, request.Token);
                    if (request.IsCancellationRequested) return;
                    status.Foreground = Paint(report.CanCache ? "Success" : "Warning");
                    status.Text = prefix + DiscoverySummary(report);
                    if (report.OpenCode is { Compatible: false })
                    {
                        guide.IsVisible = browse.IsVisible = true;
                        sendOnly.IsVisible = canSendOnly;
                    }
                }
                catch (Exception)
                {
                    if (request.IsCancellationRequested) return;
                    status.Foreground = Paint("Warning");
                    status.Text = prefix + L("检测失败，请重试或在设置中检查。", "Detection failed. Retry or check in Settings.");
                }
                finally
                {
                    probes.Remove(request);
                    if (pending == request) { pending = null; refresh.IsEnabled = true; }
                }
            }

            if (installCli != null) installCli.Click += async (_, _) => await RunAgyCliInstallAsync(status, installCli, () => Probe(true));
            browse.Click += async (_, _) =>
            {
                if (await PickExecutableFileAsync(L("命令行工具 ", "Command-line tool ") + file, file) is not { } picked) return;
                draft = draft.Update(target, draft.For(target) with { Exe = picked.Trim() });
                Probe(true);
            };
            refresh.Click += (_, _) => Probe(true);
            Probe(false);
        }
    }
}
