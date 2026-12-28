using AgentRally.Core;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Desktop;

public partial class MainWindow
{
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
            var error = SettingsLogic.ValidateToolPath(custom, file, Chinese);
            if (overridden && path == null) error = L($"请检查环境变量 {key}", $"Check {key}");
            if (overridden && path != null) error ??= SettingsLogic.ValidateToolPath(path, file, Chinese);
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
        var assistants = AgentRegistry.All.Where(a => !InGuide || draft.Selected(a.Id)).ToArray();
        var roles = new UniformGrid { Columns = Math.Clamp(assistants.Length, 1, 3), Margin = new(0, 0, 0, 8) };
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
                var check = new CheckBox
                {
                    Name = ControlName(name, id), Content = text, IsChecked = enabled,
                    IsEnabled = available, Foreground = Paint(active ? "Ink" : "Muted"), Margin = new(0, 6, 0, 0)
                };
                check.Click += (_, _) => { change(check.IsChecked == true); RenderSection(); };
                box.Children.Add(check);
            }
            Role("Host_", L("发起协作", "Send requests"), config.HostEnabled, a.CanHost && (!InGuide || config.TargetEnabled),
                b => draft = draft.Update(id, draft.For(id) with { HostEnabled = b }));
            Role("Target_", L("接收任务", "Receive tasks"), config.TargetEnabled, a.Callable && (!InGuide || config.HostEnabled),
                b => draft = draft.Update(id, draft.For(id) with { TargetEnabled = b }));
            roles.Children.Add(new Border
            {
                Child = box, Background = Paint("Field"), CornerRadius = new(7),
                Opacity = active ? 1.0 : 0.58,
                Margin = new(0, 0, 6, 6), Padding = new(12, 10, 8, 12)
            });
        }
        if (!SkillSetup.Directions(draft).Any())
        {
            if (InGuide) SaveButton.IsEnabled = false;
            Form.Children.Add(Caption(L("请至少选择一位发起方和另一位接收方。", "Select a sender and a different recipient."), 13, "Warning"));
        }
        foreach (var assistant in AgentRegistry.All.Where(a => a.Callable && draft.For(a.Id).TargetEnabled))
        {
            var heading = AssistantLabel(assistant.Id, assistant.Name, 16, "Ink", true, 20);
            heading.Margin = new(0, 15, 0, 0);
            Form.Children.Add(heading);
            ToolField(assistant);
        }
        var help = Caption(L("命令行 --model 优先。程序路径环境变量优先于此处的设置。", "--model takes priority. Executable environment variables override these paths."), 13, "Muted");
        Form.Children.Add(new Expander { Header = L("高级说明", "Advanced"), Content = help, Margin = new(0, 16, 0, 0) });
    }
}
