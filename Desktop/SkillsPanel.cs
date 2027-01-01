using AgentRally.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using System.IO;

namespace Desktop;

public partial class MainWindow
{
    string installMessage = "";

    Button Primary(string text, Action action)
    {
        var button = new Button { Content = text, Padding = new Thickness(18, 9) };
        button.Classes.Add("primary");
        button.Click += (_, _) => action();
        return button;
    }

    void Notice(string value)
    {
        installMessage = value;
        if (Options.IsVisible) RenderSection();
        else if (activeSession == null) Draw(null);
        else Status.Text = value;
    }

    void ChangeSkills(IEnumerable<SkillSetup> skills, bool remove = false, bool reinstall = false)
    {
        if (Options.IsVisible && draft != current)
        {
            ErrorText.Text = L("请先保存更改，再管理技能。", "Save your settings first.");
            return;
        }
        try
        {
            if (vm.RescanSettings())
            {
                modelCache.Clear();
                Notice(L("检测到外部配置更新，已重新扫描。请确认新路径后再操作。", "Settings changed on disk. Check the refreshed paths before continuing."));
                return;
            }
            if (!remove) vm.EnsureLauncher();
        }
        catch (Exception ex) { Notice(ex.Message); return; }

        var report = new List<string>();
        foreach (var skill in skills)
        {
            try
            {
                if (remove) skill.Uninstall(); else skill.Install(reinstall);
                var state = skill.Inspect();
                if (state != (remove ? InstallState.Missing : InstallState.Current))
                    throw new IOException(L("无法验证结果", "Could not verify result"));
                if (remove || reinstall) report.Add(skill.Host + " · " + skill.Name +
                    (remove ? L(" 已卸载", " removed") : L(" 已重新安装", " reinstalled")));
            }
            catch (Exception ex) { report.Add(skill.Host + " → " + TargetName(skill) + " · " + ex.Message); }
        }
        Notice(string.Join("   /   ", report));
    }

    void RescanSkills()
    {
        if (draft != current)
        {
            ErrorText.Text = L("请先保存或取消更改，再重新扫描。", "Save or discard your changes before scanning.");
            return;
        }
        try
        {
            vm.RescanSettings();
            modelCache.Clear();
            var skills = vm.Skills();
            if (vm.PublishedCliHash != null && (File.Exists(SkillLauncher.Registration) ||
                File.Exists(SkillLauncher.Entry) || skills.Any(s => File.Exists(s.FileName)))) vm.EnsureLauncher();
            int found = 0, update = 0, conflicts = 0;
            foreach (var skill in skills)
            {
                try
                {
                    switch (skill.Inspect())
                    {
                        case InstallState.Current: found++; break;
                        case InstallState.Outdated: update++; break;
                        case InstallState.Conflict: conflicts++; break;
                    }
                }
                catch (Exception) { conflicts++; }
            }
            var tools = AgentRegistry.All.Where(a => current.For(a.Id).TargetEnabled).ToArray();
            int available = tools.Count(a => vm.Find(a.Id, current) != null);
            int missing = skills.Length - found - update - conflicts;
            var inactive = vm.DisabledSkills().Count();
            Notice(L($"扫描完成 · CLI {available}/{tools.Length} · 已安装 {found} · 待更新 {update} · 未安装 {missing} · 冲突 {conflicts} · 已停用 {inactive}",
                $"Scan complete · CLI {available}/{tools.Length} · Current {found} · Update {update} · Missing {missing} · Conflicts {conflicts} · Disabled {inactive}"));
        }
        catch (Exception ex) { Notice(ex.Message); }
    }

    Button RemoveSkillButton(SkillSetup skill)
    {
        var button = ActionButton(L("卸载", "Uninstall"), async () =>
        {
            var title = L("卸载此技能？", "Uninstall this skill?");
            var message = $"{skill.Host} → {TargetName(skill)}\n{skill.FileName}\n\n" +
                L("仅删除此技能文件，保留其他文件、设置和历史记录。", "Only this skill file will be removed. Other files, settings and history are kept.");
            if (await ConfirmDialogAsync(title, message))
                ChangeSkills([skill], remove: true);
        });
        button.Name = ControlName("Remove_", skill.Source + "_" + skill.Target);
        return button;
    }

    static string TargetName(SkillSetup skill) => AgentRegistry.Get(skill.Target).Name;

    Border SkillCard(StackPanel content) => new()
    {
        Tag = "SkillCard",
        Child = content,
        Padding = new Thickness(16, 12),
        Margin = new Thickness(0, 0, 0, 10),
        Background = Paint("Card"),
        BorderBrush = Paint("CardBorder"),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(8)
    };

    DockPanel CopyLine(string text, bool example, bool highlight = false)
    {
        var row = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
        var copy = ActionButton(L("复制", "Copy"), null);
        ToolTip.SetTip(copy, example ? L("复制调用示例", "Copy example") : L("复制技能名称", "Copy skill name"));
        copy.Click += (_, _) =>
        {
            copy.Content = CopyMarkdownText(text) ? L("已复制", "Copied") : L("重试", "Retry");
        };
        DockPanel.SetDock(copy, Dock.Right);
        row.Children.Add(copy);
        row.Children.Add(Caption(text, 13, highlight ? "Link" : "Ink", highlight));
        return row;
    }

    async void CardModel(StackPanel card, SkillSetup skill, string? path)
    {
        string target = skill.Target;
        var adapter = AgentRegistry.Get(target);
        var status = Caption(L("检测中…", "Checking…"), 12, "Muted");
        status.Margin = new Thickness(0, 4, 0, 6);
        card.Children.Add(status);

        var choose = new Button
        {
            Name = ControlName("CardModel_", skill.Source + "_" + target),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(10, 7)
        };
        choose.Classes.Add("control");
        var picker = BindModelPicker(choose, adapter, () => current.Model(target), ConfigureTool);

        if (adapter.EffortLevels.Count > 0)
        {
            var pair = new Grid();
            pair.ColumnDefinitions.Add(new ColumnDefinition(1.7, GridUnitType.Star));
            pair.ColumnDefinitions.Add(new ColumnDefinition(8, GridUnitType.Pixel));
            pair.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star) { MinWidth = 96 });

            var modelCol = new StackPanel();
            modelCol.Children.Add(Caption(L("使用模型", "Model"), 12, "Muted"));
            choose.Margin = new Thickness(0, 4, 0, 0);
            modelCol.Children.Add(choose);
            Grid.SetColumn(modelCol, 0);
            pair.Children.Add(modelCol);

            var effortCol = new StackPanel();
            effortCol.Children.Add(Caption(L("思考强度", "Effort"), 12, "Muted"));
            var effortChoose = new Button
            {
                Name = ControlName("CardEffort_", skill.Source + "_" + target),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(10, 7),
                Margin = new Thickness(0, 4, 0, 0)
            };
            effortChoose.Classes.Add("control");
            var effortMenu = AttachModelMenu(effortChoose);

            void PopulateEffort()
            {
                effortMenu.Items.Clear();
                var selectedEffort = current.Effort(target);
                foreach (var level in adapter.EffortLevels.Prepend(""))
                {
                    bool active = level.Equals(selectedEffort, StringComparison.OrdinalIgnoreCase);
                    var item = new MenuItem { Header = (active ? "✓  " : "     ") + EffortLabel(level, verbose: level.Length == 0) };
                    item.Click += (_, _) =>
                    {
                        try
                        {
                            draft = current.Update(target, current.For(target) with { Effort = level });
                            vm.Save();
                            PopulateEffort();
                        }
                        catch (Exception ex) { draft = current; Notice(ex.Message); }
                    };
                    effortMenu.Items.Add(item);
                }
                var label = Caption(EffortLabel(selectedEffort) + "  ▾", 13);
                label.TextWrapping = TextWrapping.NoWrap;
                label.TextTrimming = TextTrimming.CharacterEllipsis;
                effortChoose.Content = label;
                ToolTip.SetTip(effortChoose, L("思考强度：", "Reasoning effort: ") + EffortLabel(selectedEffort, verbose: true));
            }

            PopulateEffort();
            effortCol.Children.Add(effortChoose);
            Grid.SetColumn(effortCol, 2);
            pair.Children.Add(effortCol);
            card.Children.Add(pair);
        }
        else
        {
            card.Children.Add(Caption(L("使用模型", "Model"), 12, "Muted"));
            choose.Margin = new Thickness(0, 4, 0, 0);
            card.Children.Add(choose);
        }

        void ConfigureTool() => ShowOptions(InGuide ? GuideStart + 1 : 2);
        void Populate(ModelOption[] models)
        {
            var selected = current.Model(target);
            var label = picker(models, id =>
            {
                try
                {
                    draft = current.Update(target, current.For(target) with { Model = id });
                    vm.Save();
                    Populate(models);
                }
                catch (Exception ex) { draft = current; Notice(ex.Message); }
            });
            var name = selected.Length == 0 ? label : models.FirstOrDefault(x => x.Id == selected)?.Name ?? selected;
            var value = Caption(name + "   ▾", 13);
            value.TextWrapping = TextWrapping.NoWrap;
            value.TextTrimming = TextTrimming.CharacterEllipsis;
            choose.Content = value;
            ToolTip.SetTip(choose, selected.Length == 0 ? label : selected);
        }

        Populate([]);
        void Warn(string text)
        {
            status.Text = text;
            status.Foreground = Paint("Warning");
            status.Cursor = new Cursor(StandardCursorType.Hand);
            status.TextDecorations = TextDecorations.Underline;
            status.PointerPressed += (_, _) => ConfigureTool();
        }

        if (path == null)
        {
            Warn(L("未找到工具 · 去配置", "CLI missing · Open connections"));
            return;
        }
        using var request = new CancellationTokenSource();
        probes.Add(request);
        if (adapter.Discovery == DiscoveryProtocol.OpenCodeModels) choose.IsEnabled = false;
        try
        {
            var report = await QueryModels(target, path, false, request.Token);
            if (request.IsCancellationRequested) return;
            Populate(report.Models);
            if (report.OpenCode != null)
            {
                if (!report.OpenCode.Compatible || report.Models.Length == 0) Warn(DiscoverySummary(report));
                else status.Text = DiscoverySummary(report);
            }
            else if (!report.SignedIn) Warn(L("未确认登录 · 请检查账号", "Check CLI sign-in"));
            else if (report.Models.Length == 0) Warn(L("模型获取失败 · 检查连接", "No models · Check connection"));
            else
            {
                status.Foreground = Paint("Link");
                int count = report.Models.Length;
                status.Text = L($"环境已就绪 · 已登录 · {count} 个模型选项", $"CLI ready · Signed in · {count} {(count == 1 ? "model option" : "model options")}");
            }
        }
        catch (Exception)
        {
            if (!request.IsCancellationRequested) Warn(L("检测失败 · 检查连接", "Check failed · Open connections"));
        }
        finally { probes.Remove(request); choose.IsEnabled = true; }
    }

    string activeHost = "";
    void SkillCards(StackPanel panel, bool settings)
    {
        var all = vm.Skills();
        if (all.Length == 0)
        {
            panel.Children.Add(Caption(L("还没有可用方向。请在「AI 连接」选择发起方和接收方。", "Choose a sender and a recipient in Connections."), 14, "Muted"));
            panel.Children.Add(ActionButton(L("选择助手", "Choose assistants"), () => ShowOptions(InGuide ? GuideStart + 1 : 2)));
            return;
        }
        var hosts = all.Select(x => x.Source).Distinct().ToArray();
        bool grouped = hosts.Length > 1 && (settings || all.Length > 2);
        if (!hosts.Contains(activeHost)) activeHost = hosts[0];
        if (grouped)
        {
            var tabs = new WrapPanel { Margin = new Thickness(0, 8, 0, 4) };
            var senderLabel = Caption(L("发起方", "Send from"), 13, "Muted");
            senderLabel.Margin = new Thickness(0, 0, 12, 8);
            tabs.Children.Add(senderLabel);
            foreach (var host in hosts)
            {
                var tab = ActionButton("", () =>
                {
                    activeHost = host;
                    if (Options.IsVisible) RenderSection(); else Draw(null);
                });
                tab.Name = ControlName("Tab_", host);
                tab.Margin = new Thickness(0, 0, 8, 8);
                tab.Content = AssistantLabel(host, AgentRegistry.Display(host), 13, host == activeHost ? "Link" : "Ink", false, 18);
                {
                    tab.Background = Paint("Selected");
                    tab.BorderBrush = Paint("ControlBorder");
                    tab.BorderThickness = new Thickness(1);
                }
                tabs.Children.Add(tab);
            }
            panel.Children.Add(tabs);
        }

        var visible = all.Where(x => !grouped || x.Source == activeHost).ToArray();
        var grid = new UniformGrid { Columns = !settings && visible.Length > 1 ? 2 : 1 };
        if (!settings)
        {
            grid.SizeChanged += (_, e) => grid.Columns = e.NewSize.Width >= 630 && visible.Length > 1 ? 2 : 1;
            panel.Children.Add(grid);
        }

        var pending = new List<SkillSetup>();
        int installed = 0;
        bool conflict = false;
        foreach (var skill in visible)
        {
            var card = new StackPanel();
            var row = new DockPanel();
            var state = InstallState.Conflict;
            try { state = skill.Inspect(); }
            catch (Exception ex) { card.Children.Add(Caption(ex.Message, 12, "Warning")); }
            bool ready = state == InstallState.Current;
            var mark = Caption(state switch
            {
                InstallState.Current => L("已安装", "Installed"),
                InstallState.Outdated => L("待更新", "Update available"),
                InstallState.Missing => L("未安装", "Not installed"),
                _ => L("文件冲突", "Conflict")
            }, 12, ready ? "Link" : state == InstallState.Conflict ? "Warning" : "Muted");
            DockPanel.SetDock(mark, Dock.Right);
            row.Children.Add(mark);
            row.Children.Add(RouteLabel(skill.Source, skill.Host, skill.Target, TargetName(skill)));
            card.Children.Add(row);

            var name = CopyLine(skill.Name, false);
            var tag = Caption(L("技能  ", "Skill  "), 13, "Muted");
            name.Children.Insert(1, tag);
            card.Children.Add(name);

            var target = AgentRegistry.Get(skill.Target);
            var access = current.Access(target);
            card.Children.Add(Caption(access switch
            {
                "read-only" => L("仅只读", "Read only"),
                "full-access" => L("完全访问", "Full access"),
                _ when current.WriteMode(target) == "file-edit" => L("项目内文件编辑 · 无终端", "Project file edits · No shell"),
                _ => L("项目内读写", "Workspace read & write")
            }, 12, "Muted"));

            if (settings)
            {
                var display = skill.FileName.StartsWith(vm.Home + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                    ? "~" + skill.FileName[vm.Home.Length..] : skill.FileName;
                var location = Caption(display, 12, "Muted");
                location.TextWrapping = TextWrapping.NoWrap;
                location.TextTrimming = TextTrimming.CharacterEllipsis;
                ToolTip.SetTip(location, skill.FileName);
                card.Children.Add(location);
                var model = current.Model(skill.Target);
                var effort = current.Effort(skill.Target);
                var effortPart = effort.Length > 0 ? L("  ·  思考强度  ", "  ·  Effort  ") + EffortLabel(effort) : "";
                card.Children.Add(Caption(L("使用模型  ", "Model  ") + (model.Length == 0 ? L("跟随工具默认值", "CLI default") : model) + effortPart, 13, "Muted"));
            }
            else CardModel(card, skill, vm.Find(skill.Target, current));

            var prefix = AgentRegistry.Get(skill.Source).Prefix;
            var example = (prefix.Length == 0 ? L("使用技能 ", "Use skill ") : prefix) +
                skill.Name + L(" 请复核项目说明。", " Review the README.");
            var hint = Caption(L($"在 {skill.Host} 中输入", $"Try in {skill.Host}"), 12, "Muted");
            hint.Margin = new Thickness(0, 12, 0, 0);
            card.Children.Add(hint);
            card.Children.Add(CopyLine(example, true, ready));

            var controls = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 8, 0, 0) };
            if (skill.Conflict)
                card.Children.Add(Caption(L("技能目录与其他助手的目录重叠，请改用独立目录。", "Skill folders overlap. Choose a separate folder for each assistant."), 13, "Warning"));
            if (state == InstallState.Conflict)
            {
                conflict = true;
                if (!skill.Conflict) card.Children.Add(Caption(L("文件已被修改或不属于 AgentRally，已保留原文件。", "Modified or unmanaged file. Kept unchanged."), 13, "Warning"));
            }
            else if (ready)
            {
                installed++;
                if (!settings) controls.Children.Add(ActionButton(L("管理技能", "Manage skill"), () => ShowOptions(1)));
            }
            else
            {
                pending.Add(skill);
                if (!settings || state == InstallState.Missing)
                {
                    var button = ActionButton(state == InstallState.Missing ? L("安装技能", "Install skill") : L("更新 / 修复", "Update / repair"), () => ChangeSkills([skill]));
                    button.Classes.Clear();
                    button.Classes.Add("control");
                    controls.Children.Add(button);
                }
            }
            if (settings && state is InstallState.Current or InstallState.Outdated)
            {
                var reinstall = ActionButton(L("重新安装", "Reinstall"), () => ChangeSkills([skill], reinstall: true));
                reinstall.Name = ControlName("Reinstall_", skill.Source + "_" + skill.Target);
                ToolTip.SetTip(reinstall, L("读取已保存的配置，重新生成并替换此技能。", "Read saved settings and regenerate this skill."));
                reinstall.Classes.Clear();
                reinstall.Classes.Add("control");
                controls.Children.Add(reinstall);
                controls.Children.Add(RemoveSkillButton(skill));
            }
            card.Children.Add(controls);

            var view = SkillCard(card);
            if (settings) panel.Children.Add(view);
            else { view.Margin = new Thickness(5, 0, 5, 10); grid.Children.Add(view); }
        }

        if (grouped && pending.Count > 1)
            panel.Children.Add(ActionButton(L($"安装或更新 {AgentRegistry.Display(activeHost)} 的 {pending.Count} 个技能",
                $"Install or update {pending.Count} skills for {AgentRegistry.Display(activeHost)}"), () => ChangeSkills(pending)));

        var eligible = all.Where(skill =>
        {
            try { return skill.Inspect() is InstallState.Missing or InstallState.Outdated; }
            catch { return false; }
        }).ToArray();
        if (eligible.Length > 1 && (!grouped || eligible.Length > pending.Count))
        {
            var bulk = Primary(L($"安装或更新全部 {eligible.Length} 个待处理技能", $"Install or update all {eligible.Length} pending skills"), () => ChangeSkills(eligible));
            bulk.Name = "InstallBoth";
            bulk.Margin = new Thickness(0, 4, 0, 6);
            bulk.HorizontalAlignment = HorizontalAlignment.Center;
            panel.Children.Add(bulk);
        }
        if (installed == visible.Length) panel.Children.Add(Caption(L("当前技能均已安装", "All shown skills installed"), 14, "Link", true));
        if (conflict) panel.Children.Add(Caption(L("已保留同名或手动修改的文件。请在技能管理中检查路径，另一方向可单独安装。", "Existing files preserved. Check the path in Skills. You can install the other direction independently."), 13, "Warning"));
        if (!settings && installMessage.Length > 0) panel.Children.Add(Caption(installMessage, 13, "Ink"));
        if (installed > 0)
            panel.Children.Add(Caption(L("复制已安装技能的示例，在对应助手的新会话中试用。若未识别技能，请重启该助手。", "Paste an installed skill’s example into a new chat. Restart the calling app if the skill is not listed."), 13, "Muted"));
    }

    void SetupPanel()
    {
        var title = Caption(L("连接你的 AI 助手", "Connect your assistants"), 25, "Ink", true);
        title.Margin = new Thickness(0, 4, 0, 8);
        Body.Children.Add(title);
        var intro = Caption(L("模型选择自动保存，切换模型无需重装技能。检测可能联网，不发送提问。", "Model changes save immediately without reinstalling. Detection may go online without sending a prompt."), 14, "Muted");
        intro.Margin = new Thickness(0, 0, 0, 16);
        Body.Children.Add(intro);

        var privacy = new DockPanel { Margin = new Thickness(0, 0, 0, 17) };
        var toggle = new ToggleSwitch { IsChecked = current.AutoSave, VerticalAlignment = VerticalAlignment.Center, OnContent = "", OffContent = "" };
        toggle.IsCheckedChanged += (_, _) =>
        {
            var next = toggle.IsChecked == true;
            if (next == current.AutoSave) return;
            try { draft = current with { AutoSave = next }; vm.Save(); Reload(true); }
            catch (Exception ex) { draft = current; Notice(ex.Message); }
        };
        DockPanel.SetDock(toggle, Dock.Right);
        privacy.Children.Add(toggle);
        var copy = new StackPanel();
        copy.Children.Add(Caption(L("自动记录协作问答", "Save AgentRally history automatically"), 14, "Ink", true));
        copy.Children.Add(Caption(L("本机明文保存，仅限通过 AgentRally 发起的任务。可用 --no-save 跳过当轮。", "Plaintext on this device, only for AgentRally requests. Use --no-save to skip a turn."), 12, "Muted"));
        privacy.Children.Add(copy);
        Body.Children.Add(privacy);

        SkillCards(Body, false);
        var links = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        links.Children.Add(ActionButton(L("AI 连接", "Connections"), () => ShowOptions(2)));
        links.Children.Add(ActionButton(L("设置向导", "Setup guide"), () => ShowOptions(GuideStart)));
        links.Children.Add(ActionButton(L("存储与隐私", "Privacy"), () => ShowOptions(5)));
        links.Children.Add(TestButton());
        Body.Children.Add(links);
    }

    Button TestButton()
    {
        var button = ActionButton(L("离线自检", "Check setup"), null);
        button.Click += async (_, _) =>
        {
            button.IsEnabled = false;
            try
            {
                var count = await vm.CheckSetup();
                int total = AgentRegistry.All.Count(a => a.Callable && current.For(a.Id).TargetEnabled);
                button.Content = L($"自检通过 · 找到 {count}/{total} 个 CLI", $"Check passed · {count}/{total} CLIs found");
                ToolTip.SetTip(button, L("离线自检不验证登录状态", "Offline check does not verify sign-in"));
            }
            catch (Exception ex)
            {
                button.Content = L("自检失败 · 重试", "Check failed · Retry");
                ToolTip.SetTip(button, ex.Message);
            }
            finally { button.IsEnabled = true; }
        };
        return button;
    }

    void SkillsPanel()
    {
        var guide = ActionButton(L("重新打开设置向导", "Open setup guide"), () =>
        {
            if (draft != current) { ErrorText.Text = L("请先保存或取消更改。", "Save or discard your changes first."); return; }
            ShowOptions(GuideStart);
        });
        guide.Name = "OpenGuide";

        var commands = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        var scan = ActionButton(L("重新扫描", "Rescan"), RescanSkills);
        scan.Name = "RescanSkills";
        ToolTip.SetTip(scan, L("重新读取已保存配置、CLI 路径和本机技能状态，不会发送提问。", "Reload settings, CLI paths and skill files offline."));
        scan.Classes.Clear();
        scan.Classes.Add("control");
        scan.Margin = new Thickness(0, 0, 6, 0);
        commands.Children.Add(scan);
        commands.Children.Add(TestButton());
        commands.Children.Add(guide);
        Form.Children.Add(commands);

        if (vm.LauncherProblem != null && vm.LauncherProblem != installMessage) Form.Children.Add(Caption(vm.LauncherProblem, 13, "Warning"));
        else if (!File.Exists(vm.CliPath)) Form.Children.Add(Caption(L($"未找到 {SkillLauncher.CliFileName}，请完整解压便携包。", $"Missing {SkillLauncher.CliFileName}. Extract the complete package."), 13, "Warning"));
        if (installMessage.Length > 0) Form.Children.Add(Caption(installMessage, 13, "Ink"));

        SkillCards(Form, true);

        var disabled = vm.DisabledSkills().ToArray();
        if (disabled.Length > 0)
        {
            Form.Children.Add(Caption(L("已停用的技能", "Disabled skills"), 15, "Ink", true));
            foreach (var skill in disabled)
                Row(skill.Host + " → " + TargetName(skill) + " · " + skill.Name, skill.FileName, RemoveSkillButton(skill));
        }

        foreach (var a in AgentRegistry.All.Where(a => a.CanHost && draft.For(a.Id).HostEnabled))
            PathField(a.Name + L(" 技能目录", " skills folder"), draft.For(a.Id).SkillsRoot, a.DefaultRoot(vm.Home),
                x => draft = draft.Update(a.Id, draft.For(a.Id) with { SkillsRoot = x }));

        var note = Caption(L("更改目录不会移动旧技能。需要时请先卸载。仅选择助手能识别的受信任目录。", "Changing folders leaves earlier installs in place. Remove them first if needed. Choose trusted folders recognized by the host."), 12, "Muted");
        note.Margin = new Thickness(0, 10, 0, 0);
        Form.Children.Add(note);
    }
}
