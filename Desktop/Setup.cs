using AgentRally.Core;
using Microsoft.Win32;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Ui = Wpf.Ui.Controls;

namespace Desktop;

public partial class MainWindow
{
    string installMessage = "";
    void OpenSkills(object sender, RoutedEventArgs e) => ShowOptions(1);

    Button Primary(string text, Action action)
    {
        var button = ActionButton(text, action);
        button.Background = Paint("Accent");
        button.Foreground = System.Windows.Media.Brushes.White;
        button.Padding = new(18, 9, 18, 9);
        return button;
    }

    void Notice(string value)
    {
        installMessage = value;
        if (Options.Visibility == Visibility.Visible) RenderSection();
        else if (activeSession == null) Draw(null); else Status.Text = value;
    }

    void ChangeSkills(IEnumerable<SkillSetup> skills, bool remove = false, bool reinstall = false)
    {
        if (Options.Visibility == Visibility.Visible && draft != current)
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
            var tools = Assistants.All.Where(a => current.For(a.Id).TargetEnabled).ToArray();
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
        var button = ActionButton(L("卸载", "Uninstall"), () =>
        {
            var title = L("卸载此技能？", "Uninstall this skill?");
            var message = $"{skill.Host} → {TargetName(skill)}\n{skill.FileName}\n\n" +
                L("仅删除此技能文件，保留其他文件、设置和历史记录。", "Only this skill file will be removed. Other files, settings and history are kept.");
            if (MessageBox.Show(this, message, title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
                ChangeSkills([skill], remove: true);
        });
        button.Name = "Remove_" + skill.Source + "_" + skill.Target;
        return button;
    }

    static string TargetName(SkillSetup skill) => Assistants.Get(skill.Target).Name;

    Ui.Card SkillCard(StackPanel content) => new()
    {
        Content = content, Padding = new(16, 12, 16, 12), Margin = new(0, 0, 0, 10),
        HorizontalContentAlignment = HorizontalAlignment.Stretch, Background = Paint("Field"), BorderBrush = Paint("Line")
    };

    DockPanel CopyLine(string text, bool example, bool highlight = false)
    {
        var row = new DockPanel { Margin = new(0, 4, 0, 0) };
        var copy = ActionButton(L("复制", "Copy"), null);
        copy.ToolTip = example ? L("复制调用示例", "Copy example") : L("复制技能名称", "Copy skill name");
        copy.Click += (_, _) =>
        {
            try { Clipboard.SetText(text); copy.Content = L("已复制", "Copied"); }
            catch { copy.Content = L("重试", "Retry"); }
        };
        DockPanel.SetDock(copy, Dock.Right);
        row.Children.Add(copy);
        row.Children.Add(Caption(text, 13, highlight ? "Link" : "Ink", highlight));
        return row;
    }

    async void CardModel(StackPanel card, SkillSetup skill, string? path)
    {
        string target = skill.Target;
        var status = Caption(L("检测中…", "Checking…"), 12, "Muted");
        status.Margin = new(0, 4, 0, 6);
        card.Children.Add(status);
        var choose = ActionButton("", null);
        choose.HorizontalAlignment = HorizontalAlignment.Stretch;
        choose.Background = Paint("Selected");
        choose.Padding = new(10, 8, 10, 8);
        var menu = AttachModelMenu(choose);
        card.Children.Add(Caption(L("使用模型", "Model"), 12, "Muted"));
        card.Children.Add(choose);
        void ConfigureTool() => ShowOptions(InGuide ? GuideStart + 1 : 2);
        void Populate(ModelOption[] models)
        {
            var selected = current.Model(target);
            var label = ModelMenu(menu, models, selected, id =>
            {
                try
                {
                    draft = current.Update(target, current.For(target) with { Model = id });
                    vm.Save();
                    Populate(models);
                }
                catch (Exception ex) { draft = current; Notice(ex.Message); }
            }, ConfigureTool);
            var name = selected.Length == 0 ? label : models.FirstOrDefault(x => x.Id == selected)?.Name ?? selected;
            var value = Caption(name + "   ▾", 13);
            value.TextWrapping = TextWrapping.NoWrap;
            value.TextTrimming = TextTrimming.CharacterEllipsis;
            choose.Content = value;
            choose.ToolTip = selected.Length == 0 ? label : selected;
        }
        Populate([]);
        void Warn(string text)
        {
            status.Text = text;
            status.Foreground = Paint("Warning");
            status.Cursor = System.Windows.Input.Cursors.Hand;
            status.TextDecorations = TextDecorations.Underline;
            status.MouseLeftButtonUp += (_, _) => ConfigureTool();
        }
        if (path == null)
        {
            Warn(L("未找到工具 · 去配置", "CLI missing · Open connections"));
            return;
        }
        using var request = new System.Threading.CancellationTokenSource();
        probes.Add(request);
        try
        {
            var report = await QueryModels(target, path, false, request.Token);
            if (request.IsCancellationRequested) return;
            Populate(report.Models);
            if (!report.SignedIn) Warn(L("未确认登录 · 请检查账号", "Check CLI sign-in"));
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
        finally { probes.Remove(request); }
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
            var tabs = new WrapPanel { Margin = new(0, 8, 0, 4) };
            var senderLabel = Caption(L("发起方", "Send from"), 13, "Muted");
            senderLabel.Margin = new(0, 0, 12, 8);
            tabs.Children.Add(senderLabel);
            foreach (var host in hosts)
            {
                var tab = ActionButton(Assistants.Display(host), () =>
                {
                    activeHost = host;
                    if (Options.Visibility == Visibility.Visible) RenderSection(); else Draw(null);
                });
                tab.Name = "Tab_" + host;
                tab.Margin = new(0, 0, 8, 8);
                tab.Content = AssistantLabel(host, Assistants.Display(host), 13, host == activeHost ? "Link" : "Ink", false, 15);
                if (host == activeHost) { tab.Background = Paint("Selected"); tab.Foreground = Paint("Link"); }
                tabs.Children.Add(tab);
            }
            panel.Children.Add(tabs);
        }
        var visible = all.Where(x => !grouped || x.Source == activeHost).ToArray();
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 1 };
        if (!settings)
        {
            grid.SizeChanged += (_, _) => grid.Columns = grid.ActualWidth >= 630 && visible.Length > 1 ? 2 : 1;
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
            var target = Assistants.Get(skill.Target);
            var access = current.Access(target);
            card.Children.Add(Caption(access switch
            {
                "read-only" => L("只读复核", "Read-only review"),
                "full-access" => L("完全访问权限", "Full access"),
                "workspace-write" when current.WriteMode(target) == "file-edit" => L("允许修改文件 · 无终端", "File edits only · No shell"),
                _ when current.WriteMode(target) == "file-edit" => L("按任务授权 · 仅文件编辑", "File edits on request"),
                "workspace-write" => L("允许工作区修改", "Workspace edits allowed"),
                _ => L("修改需按任务授权", "Edits on request")
            }, 12, "Muted"));
            if (settings)
            {
                var display = skill.FileName.StartsWith(vm.Home + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ? "~" + skill.FileName[vm.Home.Length..] : skill.FileName;
                var location = Caption(display, 12, "Muted");
                location.TextWrapping = TextWrapping.NoWrap;
                location.TextTrimming = TextTrimming.CharacterEllipsis;
                location.ToolTip = skill.FileName;
                card.Children.Add(location);
                var model = current.Model(skill.Target);
                card.Children.Add(Caption(L("使用模型  ", "Model  ") + (model.Length == 0 ? L("跟随工具默认值", "CLI default") : model), 13, "Muted"));
            }
            else CardModel(card, skill, vm.Find(skill.Target, current));

            var example = Assistants.Get(skill.Source).Prefix + skill.Name + L(" 请复核项目说明。", " Review the README.");
            var hint = Caption(L($"在 {skill.Host} 中输入", $"Try in {skill.Host}"), 12, "Muted");
            hint.Margin = new(0, 12, 0, 0);
            card.Children.Add(hint);
            card.Children.Add(CopyLine(example, true, ready));
            var controls = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, 8, 0, 0) };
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
                    button.Background = Paint("Selected");
                    controls.Children.Add(button);
                }
            }
            if (settings && state is InstallState.Current or InstallState.Outdated)
            {
                var reinstall = ActionButton(L("重新安装", "Reinstall"), () => ChangeSkills([skill], reinstall: true));
                reinstall.Name = "Reinstall_" + skill.Source + "_" + skill.Target;
                reinstall.ToolTip = L("读取已保存的配置，重新生成并替换此技能。", "Read saved settings and regenerate this skill.");
                reinstall.Background = Paint("Selected");
                controls.Children.Add(reinstall);
                controls.Children.Add(RemoveSkillButton(skill));
            }
            card.Children.Add(controls);
            var view = SkillCard(card);
            if (settings) panel.Children.Add(view);
            else { view.Margin = new(5, 0, 5, 10); grid.Children.Add(view); }
        }
        if (grouped && pending.Count > 1)
            panel.Children.Add(ActionButton(L($"安装或更新 {Assistants.Display(activeHost)} 的 {pending.Count} 个技能",
                $"Install or update {pending.Count} skills for {Assistants.Display(activeHost)}"), () => ChangeSkills(pending)));
        var eligible = all.Where(skill =>
        {
            try { return skill.Inspect() is InstallState.Missing or InstallState.Outdated; }
            catch { return false; }
        }).ToArray();
        if (eligible.Length > 1 && (!grouped || eligible.Length > pending.Count))
        {
            var bulk = Primary(L($"安装或更新全部 {eligible.Length} 个待处理技能", $"Install or update all {eligible.Length} pending skills"), () => ChangeSkills(eligible));
            bulk.Name = "InstallBoth";
            bulk.Margin = new(0, 4, 0, 6); bulk.HorizontalAlignment = HorizontalAlignment.Center;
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
        title.Margin = new(0, 4, 0, 8); Body.Children.Add(title);
        var intro = Caption(L("模型选择自动保存，切换模型无需重装技能。检测可能联网，不发送提问。", "Model changes save immediately without reinstalling. Detection may go online without sending a prompt."), 14, "Muted");
        intro.Margin = new(0, 0, 0, 16); Body.Children.Add(intro);
        var privacy = new DockPanel { Margin = new(0, 0, 0, 17) };
        var toggle = new Ui.ToggleSwitch { IsChecked = current.AutoSave, VerticalAlignment = VerticalAlignment.Center };
        toggle.Click += (_, _) =>
        {
            try { draft = current with { AutoSave = toggle.IsChecked == true }; vm.Save(); Reload(true); }
            catch (Exception ex) { draft = current; Notice(ex.Message); }
        };
        DockPanel.SetDock(toggle, Dock.Right); privacy.Children.Add(toggle);
        var copy = new StackPanel();
        copy.Children.Add(Caption(L("自动记录协作问答", "Save AgentRally history automatically"), 14, "Ink", true));
        copy.Children.Add(Caption(L("本机明文保存，仅限通过 AgentRally 发起的任务。可用 --no-save 跳过当轮。", "Plaintext on this device, only for AgentRally requests. Use --no-save to skip a turn."), 12, "Muted"));
        privacy.Children.Add(copy); Body.Children.Add(privacy);
        SkillCards(Body, false);
        var links = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new(0, 12, 0, 0) };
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
                int total = Assistants.All.Count(a => a.Callable && current.For(a.Id).TargetEnabled);
                button.Content = L($"自检通过 · 找到 {count}/{total} 个 CLI", $"Check passed · {count}/{total} CLIs found");
                button.ToolTip = L("离线自检不验证登录状态", "Offline check does not verify sign-in");
            }
            catch (Exception ex)
            {
                button.Content = L("自检失败 · 重试", "Check failed · Retry");
                button.ToolTip = ex.Message;
            }
            finally { button.IsEnabled = true; }
        };
        return button;
    }

    void PathField(string label, string value, string hint, Action<string> update)
    {
        var name = Caption(label, 13, "Muted"); name.Margin = new(0, 14, 0, 6); Form.Children.Add(name);
        var row = new DockPanel();
        var text = new Ui.TextBox { Text = value, PlaceholderText = hint, ToolTip = hint };
        text.TextChanged += (_, _) => update(text.Text.Trim());
        var browse = ActionButton(L("浏览…", "Browse…"), () =>
        {
            var picker = new OpenFolderDialog { Title = label };
            if (picker.ShowDialog(this) == true) text.Text = picker.FolderName;
        });
        DockPanel.SetDock(browse, Dock.Right); row.Children.Add(browse);
        var clear = ActionButton(L("默认", "Default"), text.Clear);
        DockPanel.SetDock(clear, Dock.Right); row.Children.Add(clear);
        row.Children.Add(text); Form.Children.Add(row);
    }

    void SkillsPanel()
    {
        var guide = ActionButton(L("重新打开设置向导", "Open setup guide"), () =>
        {
            if (draft != current) { ErrorText.Text = L("请先保存或取消更改。", "Save or discard your changes first."); return; }
            ShowOptions(GuideStart);
        });
        guide.Name = "OpenGuide";
        var commands = new WrapPanel { Margin = new(0, 0, 0, 8) };
        var scan = ActionButton(L("重新扫描", "Rescan"), RescanSkills);
        scan.Name = "RescanSkills";
        scan.ToolTip = L("重新读取已保存配置、CLI 路径和本机技能状态，不会发送提问。", "Reload settings, CLI paths and skill files offline.");
        scan.Background = Paint("Selected");
        commands.Children.Add(scan);
        commands.Children.Add(TestButton());
        commands.Children.Add(guide);
        Form.Children.Add(commands);
        if (vm.LauncherProblem != null && vm.LauncherProblem != installMessage) Form.Children.Add(Caption(vm.LauncherProblem, 13, "Warning"));
        else if (!File.Exists(vm.CliPath)) Form.Children.Add(Caption(L("未找到 agent-rally-cli.exe，请完整解压便携包。", "Missing CLI. Extract the complete portable package."), 13, "Warning"));
        if (installMessage.Length > 0) Form.Children.Add(Caption(installMessage, 13, "Ink"));
        SkillCards(Form, true);
        var disabled = vm.DisabledSkills().ToArray();
        if (disabled.Length > 0)
        {
            Form.Children.Add(Caption(L("已停用的技能", "Disabled skills"), 15, "Ink", true));
            foreach (var skill in disabled)
                Row(skill.Host + " → " + TargetName(skill) + " · " + skill.Name, skill.FileName, RemoveSkillButton(skill));
        }
        foreach (var a in Assistants.All.Where(a => a.CanHost && draft.For(a.Id).HostEnabled))
            PathField(a.Name + L(" 技能目录", " skills folder"), draft.For(a.Id).SkillsRoot, a.DefaultRoot(vm.Home),
                x => draft = draft.Update(a.Id, draft.For(a.Id) with { SkillsRoot = x }));
        var note = Caption(L("更改目录不会移动旧技能。需要时请先卸载。仅选择助手能识别的受信任目录。", "Changing folders leaves earlier installs in place. Remove them first if needed. Choose trusted folders recognized by the host."), 12, "Muted");
        note.Margin = new(0, 10, 0, 0); Form.Children.Add(note);
    }

    void PrivacyPanel()
    {
        var toggle = new Ui.ToggleSwitch { IsChecked = draft.AutoSave };
        toggle.Click += (_, _) => draft = draft with { AutoSave = toggle.IsChecked == true };
        Row(L("自动记录", "Automatic history"), L("本机明文保存问题、答复、路径、时间和状态。--no-save 始终跳过当轮。", "Plaintext questions, answers, paths, times and status. --no-save always skips this turn."), toggle);
        PathField(L("历史数据库目录", "History folder"), draft.Storage, History.Root, x => draft = draft with { Storage = x });
        var note = Caption(L("切换目录只更改读写位置，不移动或删除历史。切回原目录可再次查看。关闭自动记录不会清除已有内容。", "Changing folders does not move or delete records. Switch back to see the previous history. Disabling recording keeps existing entries."), 13, "Muted");
        note.Margin = new(0, 14, 0, 0); Form.Children.Add(note);
        Row(L("当前数据库", "Current database"), Path.Combine(current.DataDirectory(), "AgentRally.db"), ActionButton(L("打开目录", "Open folder"), () =>
        {
            if (!Directory.Exists(current.DataDirectory()))
            {
                ErrorText.Text = L("历史目录尚未创建或不可用。", "History folder not created yet or unavailable.");
                return;
            }
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(current.DataDirectory()) { UseShellExecute = true }); }
            catch (Exception ex) { ErrorText.Text = ex.Message; }
        }));
        Row(L("清空历史记录", "Clear history"),
            L("仅清空当前数据库中的所有对话和分类，保留设置和技能。", "Clear all conversations and folders in this database. Keep settings and skills."),
            ActionButton(L("清空…", "Clear…"), () => RunCleanup(false, false, true)));
        var choices = new StackPanel { Visibility = Visibility.Collapsed };
        Row(L("卸载与清理", "Uninstall and clean up"),
            L("移除已配置的技能目录中的受管技能和固定入口。默认保留设置和历史记录。",
              "Remove managed skills in configured folders and the launcher. Settings and history are kept by default."),
            ActionButton(L("选择清理项", "Options"), () =>
            {
                choices.Visibility = choices.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
                if (choices.Visibility == Visibility.Visible) SettingsScroll.ScrollToEnd();
            }));
        CheckBox Option(string label)
        {
            var box = new CheckBox { Content = label, Foreground = Paint("Ink"), Margin = new(0, 8, 0, 0) };
            choices.Children.Add(box);
            return box;
        }
        var settings = Option(L("同时删除 settings.json", "Also delete settings.json"));
        var history = Option(L("同时清空当前历史记录和分类", "Also clear current history and folders"));
        var exit = ActionButton(L("清理并退出…", "Clean up and exit…"),
            () => RunCleanup(true, settings.IsChecked == true, history.IsChecked == true));
        exit.HorizontalAlignment = HorizontalAlignment.Right;
        choices.Children.Add(exit);
        Form.Children.Add(choices);
    }

    void RunCleanup(bool uninstall, bool settings, bool history)
    {
        if (draft != current)
        {
            ErrorText.Text = L("请先保存或放弃设置更改。", "Save or discard changes first.");
            return;
        }
        var title = uninstall ? L("清理并退出", "Clean up and exit") : L("清空历史记录", "Clear history");
        bool Confirm(string message) => MessageBox.Show(this, message, title, MessageBoxButton.YesNo,
            MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
        if (uninstall && !Confirm(L("移除所有受管技能（含停用项）和固定入口，然后退出？手改文件、助手和项目文件会保留。",
            "Remove managed skills (including disabled ones) and the launcher, then exit? Custom files, assistants and projects are kept.") +
            "\n\n" + SkillLauncher.Entry + (settings ? "\n" + L("删除设置：", "Delete settings: ") + Preferences.FilePath : "") +
            (history ? "\n" + L("同时清空当前历史记录。", "Also clear current history.") : ""))) return;
        if (history && !Confirm(L("永久清空下列数据库中的全部对话、别名、置顶和分类，包括筛选隐藏项？此操作无法撤销。",
            "Permanently clear all conversations, aliases, favorites and folders, including filtered items? This cannot be undone.") +
            "\n\n" + Path.Combine(current.DataDirectory(), "AgentRally.db"))) return;
        try
        {
            var skipped = vm.CleanUp(uninstall, settings, history);
            if (!uninstall)
            {
                vm.Refresh();
                ErrorText.Text = L("当前历史记录已清空。", "Current history cleared.");
                return;
            }
            var summary = L("清理后将退出。退出后可手动删除便携包文件。", "AgentRally will exit. You can then delete the portable package files.");
            if (skipped.Count > 0) summary += "\n\n" + L("已跳过手改文件或冲突路径：", "Skipped modified files or conflicting paths:") +
                "\n" + string.Join("\n", skipped);
            MessageBox.Show(this, summary, title, MessageBoxButton.OK, MessageBoxImage.Information);
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, L("清理未完成，请检查以下提示。已完成的操作不会撤销。\n", "Cleanup incomplete. Completed steps are not undone.\n") +
                ex.Message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    double CollaborationSelectorWidth => Chinese ? 190 : 220;

    void CommunicationRow()
    {
        string[] codes = ["ui", "auto", "zh-CN", "zh-TW", "en", "ja", "ko"];
        string[] labels = [L("跟随界面语言", "Follow interface"), L("跟随用户提问语言", "Match user question"),
            "简体中文", "繁體中文", "English", "日本語", "한국어", L("自定义语言…", "Custom language…")];
        int index = Array.IndexOf(codes, draft.CommunicationLanguage);
        var selector = Selector(labels, index < 0 ? codes.Length : index,
            i => draft = draft with { CommunicationLanguage = i == codes.Length ? "" : codes[i] });
        selector.Name = "CommunicationLanguage";
        selector.Width = CollaborationSelectorWidth;
        Row(L("AI 交流语言", "AI communication language"),
            L("各助手提问和回复使用同一种语言，修改后从下一轮生效。", "Applies to questions and replies in all directions from the next turn."), selector);
        if (index < 0)
        {
            var code = new Ui.TextBox { Text = draft.CommunicationLanguage, PlaceholderText = "fr / pt-BR", Width = 158 };
            code.TextChanged += (_, _) => draft = draft with { CommunicationLanguage = code.Text.Trim() };
            Row(L("语言代码", "Language code"), L("例如 fr（法语）或 pt-BR（巴西葡萄牙语）。", "For example, fr for French or pt-BR for Brazilian Portuguese."), code);
        }
        var preserve = new CheckBox
        {
            Content = L("保留代码、命令、路径、标识符和日志原文", "Keep code, commands, paths, identifiers and logs verbatim"),
            IsChecked = draft.PreserveTechnicalText, Foreground = Paint("Ink"), Margin = new(0, 7, 0, 0)
        };
        preserve.Click += (_, _) => draft = draft with { PreserveTechnicalText = preserve.IsChecked == true };
        Form.Children.Add(preserve);
    }

    void CollaborationPanel()
    {
        CommunicationRow();
        var note = Caption(L("升级后请在「技能管理」更新已有技能。以后更改语言和权限无需重装。",
            "Update existing skills once in Manage skills. Language and permission changes need no reinstall."), 12, "Muted");
        note.Margin = new(0, 6, 0, 4);
        Form.Children.Add(note);
        PermissionRows();
    }

    void PermissionRows()
    {
        string[] modes = ["read-only", "on-request", "workspace-write", "full-access"];
        bool locked = draft.DelegationPermission == "read-only";
        bool full = draft.DelegationPermission == "full-access";
        var access = Selector([L("只读复核", "Read only"), L("按任务授权（推荐）", "Per task (recommended)"),
            L("允许工作区修改", "Workspace edits"), L("完全访问权限", "Full access")], Array.IndexOf(modes, draft.DelegationPermission), i =>
            draft = draft with { DelegationPermission = modes[i], NestedDelegation = i == 0 ? "disabled" : draft.NestedDelegation });
        access.Name = "DelegationPermission";
        access.Width = CollaborationSelectorWidth;
        Row(L("全局权限", "Global access"), draft.DelegationPermission switch
        {
            "read-only" => L("仅分析和提出建议。桥接程序拒绝写入请求。", "Analysis and suggestions only. AgentRally rejects edit requests."),
            "workspace-write" => L("默认允许修改，仍受各助手权限限制。仅用于可信项目。", "Allow edits by default within each assistant’s limits. Use trusted projects only."),
            "full-access" => L("跟随全局的助手可以读写项目外的文件、运行命令并访问网络。", "Assistants using global access can edit files outside the project, run commands and use the network."),
            _ => L("默认只读。明确要求开发时，发起方用 --write 请求本轮修改，不会另弹确认框。", "Read only by default. For explicit edit tasks the caller passes --write. No additional confirmation dialog.")
        }, access);
        if (full)
        {
            var warning = Caption(L("高风险：命令可能无需确认就执行。此设置对所有项目生效，变更清单只显示项目内的文件。",
                "High risk. Commands may run without confirmation across all projects. The change list covers project files only."), 13, "Warning", true);
            warning.Margin = new(0, 12, 0, 0);
            Form.Children.Add(warning);
        }
        string[] choices = full
            ? [L("只读复核", "Read only"), L("跟随全局", "Use global"), L("限于工作区权限", "Workspace access only")]
            : [L("只读复核", "Read only"), L("跟随全局", "Use global")];
        foreach (var a in Assistants.All.Where(a => a.Callable && draft.For(a.Id).TargetEnabled))
        {
            var config = draft.For(a.Id);
            var edit = a.EditAccessLimit;
            var minimum = a.MinimumEditVersion;
            var outdated = minimum != null && modelCache.TryGetValue(a.Id, out var cached) &&
                cached.Until > DateTime.UtcNow && cached.Path == vm.Find(a.Id, draft) &&
                Version.TryParse(cached.Report.Version, out var installed) && installed < minimum;
            var unrestricted = draft.FullAccess(a);
            var canSelect = !locked && (a.CanEdit || full) && !outdated;
            var selected = config.AccessLimit == edit ? 1 : config.AccessLimit == "workspace-write" ? (full ? 2 : 1) : 0;
            var limit = Selector(choices, canSelect ? selected : 0,
                i => draft = draft.Update(a.Id, config with { AccessLimit = i switch { 1 => edit, 2 => "workspace-write", _ => "read-only" } }));
            limit.Name = "Access_" + a.Id;
            limit.Width = CollaborationSelectorWidth;
            limit.IsEnabled = canSelect;
            var when = draft.DelegationPermission == "on-request" ? L("本轮获得授权后，", "When authorized for a task, ") : "";
            var capabilities = a.FileEditsOnly && !draft.UseShell(a)
                ? L("可以新建和修改项目文件，不能运行命令。", "Claude Code can create and edit project files but cannot run commands.")
                : L("可以修改项目文件，并在沙箱内运行命令。", $"{a.Name} can edit project files and run commands in the sandbox.");
            Row(a.Name, locked ? L("全局权限设为只读，暂时无法修改项目文件。", "Global read-only access prevents project edits.")
                : !a.CanEdit && !unrestricted ? L("当前环境不支持沙箱写入，实际只读。", "Sandboxed edits unavailable. Read only.")
                : outdated ? L($"当前版本仅支持只读。请升级到 {minimum} 或更高版本，再到「AI 连接」重新检测。",
                    $"Read only. Update to {minimum} or later, then detect again in Connections.")
                : limit.SelectedIndex == 0 ? L("可以查看项目并提出建议，不能修改文件。", "Can review the project and suggest changes without editing files.")
                : unrestricted ? L("可以读写项目外的文件、运行命令并访问网络。", "Can edit files outside the project, run commands and use the network.")
                : when + capabilities, limit, indent: true);
            if (a.Id == "claude" && !unrestricted)
            {
                var shell = new CheckBox
                {
                    Name = "ClaudeSandboxShell", IsChecked = draft.ClaudeSandboxShell,
                    IsEnabled = WindowsShell.Available && limit.IsEnabled && limit.SelectedIndex != 0,
                    Content = WindowsShell.Available
                        ? L("允许 Claude Code 在 Windows 沙箱内运行 PowerShell", "Allow Claude Code to run PowerShell in a Windows sandbox")
                        : L("此系统不支持沙箱命令，Claude Code 仅可使用文件工具。", "Sandbox unavailable on this system. Claude Code uses file tools only."),
                    Foreground = Paint("Ink"), Margin = new(20, 10, 0, 0)
                };
                shell.Click += (_, _) =>
                {
                    draft = draft with { ClaudeSandboxShell = shell.IsChecked == true };
                    RenderSection();
                };
                Form.Children.Add(shell);
            }
        }
        var review = Selector([L("禁止二次委派", "Disabled"), L("允许一次只读回审", "One read-only review")],
            draft.NestedDelegation == "review-once" ? 1 : 0, i => draft = draft with { NestedDelegation = i == 0 ? "disabled" : "review-once" });
        review.Name = "NestedDelegation";
        review.Width = CollaborationSelectorWidth;
        review.IsEnabled = !locked;
        Row(L("二次委派", "Nested delegation"), locked ? L("只读任务不能继续委派。", "Read-only tasks cannot delegate.") :
            draft.NestedDelegation == "review-once"
            ? L("默认由发起方新开只读会话回审一次。指定第三方需明确授权，会额外消耗额度。", "Reviews use a new read-only session with the sender. Other reviewers require explicit selection. Extra quota applies.")
            : L("被委派方不能继续调用助手。发起方仍可安排后续任务。", "The recipient cannot call another assistant. The caller can still assign follow-up tasks."), review);
        int[] minutes = Preferences.IdleTimeoutOptions.ToArray();
        var timeout = Selector(minutes.Select(x => x + L(" 分钟", " min")).ToArray(), Array.IndexOf(minutes, draft.IdleTimeoutMinutes), n => draft = draft with { IdleTimeoutMinutes = minutes[n] });
        timeout.Name = "IdleTimeoutMinutes";
        timeout.Width = CollaborationSelectorWidth;
        Row(L("无响应超时", "Idle timeout"), L("收到任务进度后重新计时。工具长时间静默也会超时，已写入的文件会保留。", "Progress resets the timer. Silent tools can time out. Edits are kept."), timeout);
        var summary = new CheckBox
        {
            Content = L("返回工作区文件变更清单", "Include a workspace change list"), IsChecked = draft.ReturnChangeSummary,
            Foreground = Paint("Ink"), Margin = new(0, 12, 0, 0), IsEnabled = !locked
        };
        summary.Click += (_, _) => draft = draft with { ReturnChangeSummary = summary.IsChecked == true };
        Form.Children.Add(summary);
        var note = Caption(L("AgentRally 阻止同一项目的并发写入任务。请避免在编辑器或其他助手里同时修改相同文件。实际权限由目标 CLI 执行。",
            "AgentRally blocks concurrent AgentRally edits in the same project. Avoid editing the same files in other apps. The target CLI enforces access."), 13, "Muted");
        note.Margin = new(0, 10, 0, 0);
        Form.Children.Add(note);
    }

    void AboutPanel()
    {
        Form.Children.Add(Caption("AgentRally " + App.ReleaseVersion.ToString(3), 21, "Ink", true));
        const string repo = "https://github.com/CC-ERROR/AgentRally";
        Button Link(string label, string path) => ActionButton(label + " ↗", () =>
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(repo + path) { UseShellExecute = true }); }
            catch (Exception ex) { ErrorText.Text = ex.Message; }
        });
        Row(L("版本更新", "Updates"), L("在浏览器中查看最新发布版本。", "View the latest release in your browser."),
            Link(L("检查更新", "Check for updates"), "/releases/latest"));
        Row(L("项目主页", "Project"), "CC-ERROR / AgentRally", Link("GitHub", ""));
        Row(L("开源许可证", "License"), "GNU AGPL v3", Link(L("查看许可证", "View license"), "/blob/main/LICENSE"));
        Row(L("安装位置", "Application folder"), AppContext.BaseDirectory, Caption("Windows x64", 13, "Muted"));
        Row(L("设置文件", "Settings"), Preferences.FilePath, Caption("JSON", 13, "Muted"));
        Form.Children.Add(Caption(L("独立项目，未捆绑任何 AI 服务。使用助手可能消耗服务额度。", "Independent project. No AI providers are bundled. Provider requests may consume quota."), 13, "Muted"));
    }
}
