using AgentRally.Core;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Desktop;

public partial class MainWindow : Wpf.Ui.Controls.FluentWindow
{
    // WPF otherwise upscales the first (16px) ICO entry in the title bar.
    static readonly BitmapFrame AppIcon = new IconBitmapDecoder(
        new Uri("pack://application:,,,/AgentRally;component/app.ico"),
        BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames.MaxBy(f => f.PixelWidth)!;
    readonly WorkspaceViewModel vm;
    Preferences current => vm.Saved;
    Preferences draft
    {
        get => vm.Draft;
        set
        {
            vm.Draft = value;
            ClearSavedFeedback();
        }
    }
    IReadOnlyList<Turn> turns => vm.Turns;
    Turn? activeSession;
    bool buildingTree;
    bool Chinese => draft.InterfaceLanguage() == "zh-CN";
    string L(string zh, string en) => Chinese ? zh : en;
    string State(string value) => Chinese ? value : value switch
    {
        "已完成" => "Completed",
        "进行中" => "Running",
        "失败" => "Failed",
        _ => value
    };
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(3) };
    public MainWindow() : this(new WorkspaceViewModel()) => EnableTray();
    public MainWindow(WorkspaceViewModel model)
    {
        vm = model;
        InitializeComponent();
        savedTimer.Tick += (_, _) => ClearSavedFeedback();
        RowMenu.Closed += RowMenuClosed;
        VersionLabel.Text = "AgentRally    " + App.ReleaseVersion.ToString(3);
        Icon = AppIcon;
        var warning = vm.Load();
        DataContext = vm;
        Search.SetBinding(TextBox.TextProperty, new System.Windows.Data.Binding(nameof(vm.Query)) { Source = vm, UpdateSourceTrigger = System.Windows.Data.UpdateSourceTrigger.PropertyChanged });
        vm.Filtered += Populate;
        ApplyAppearance();
        Configure();
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += SystemChanged;
        Closed += (_, _) =>
        {
            CancelProbes();
            timer.Stop();
            savedTimer.Stop();
            Microsoft.Win32.SystemEvents.UserPreferenceChanged -= SystemChanged;
        };
        timer.Tick += (_, _) => Reload(false);
        if (warning == null && current.NeedsSetup()) ShowOptions(GuideStart);
        else Reload(true);
        if (warning != null)
        {
            timer.Stop();
            Status.Text = L("配置读取失败，请打开设置检查或恢复默认。", "Settings could not be loaded. Open Settings to check or reset.");
            Status.ToolTip = warning;
        }
    }

    void Configure()
    {
        Filters.Content = L("筛选 ▾", "Filter ▾");
        Workspace.Text = L("协作记录", "Conversations");
        Hint.Text = L("搜索对话、助手或模型", "Search chats or models");
        SkillsLabel.Text = L("技能管理", "Manage skills");
        SettingsLabel.Text = L("设置", "Settings");
        PreferencesButton.ToolTip = SettingsLabel.Text + "  Ctrl+,";
        Copy.ToolTip = L("复制对话链接", "Copy conversation link");
        AddFolder.ToolTip = L("新建文件夹", "New folder");
        RefreshButton.ToolTip = L("刷新", "Refresh");
        timer.Stop();
        if (current.RefreshSeconds > 0)
        {
            timer.Interval = TimeSpan.FromSeconds(current.RefreshSeconds);
            timer.Start();
        }
    }

    async void Reload(bool force)
    {
        try
        {
            if (force) vm.Refresh();
            else if (!await vm.PollAsync()) return;
            Status.Text = current.AutoSave ? L("自动记录开启 · 本机明文", "History on · Local plaintext") : L("自动记录已关闭", "History off");
            Status.ToolTip = current.RefreshSeconds == 0 ? L("仅本机  ·  手动刷新", "Local  ·  Manual refresh") : L($"仅本机  ·  每 {current.RefreshSeconds} 秒刷新", $"Local  ·  Refresh every {current.RefreshSeconds}s");

        }
        catch (Exception ex) { Status.Text = L("读取失败 · ", "Read failed · ") + ex.Message; }
    }

    static Wpf.Ui.Controls.SymbolIcon CheckMarkIcon(bool visible) => new()
    {
        Symbol = Wpf.Ui.Controls.SymbolRegular.Checkmark16,
        FontSize = 14,
        Visibility = visible ? Visibility.Visible : Visibility.Hidden
    };

    void Refresh(object sender, RoutedEventArgs e) => Reload(true);
    void ChooseFilter(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = Filters, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        void Group(string title, IEnumerable<string> options, string selected, Action<string> change, Func<string, string> label)
        {
            var group = new MenuItem { Header = title };
            foreach (var value in options.Distinct().OrderBy(x => x).Prepend(""))
            {
                bool active = value == selected;
                var item = new MenuItem
                {
                    Header = value == "" ? L("全部", "All") : label(value),
                    IsChecked = active,
                    Icon = CheckMarkIcon(active)
                };
                item.Click += (_, _) => change(value);
                group.Items.Add(item);
            }
            menu.Items.Add(group);
        }
        Group(L("发起方", "Sender"), turns.Select(t => t.Source).Where(x => x != ""), vm.Sender,
            s => vm.Limit(s, vm.Recipient, vm.Model, vm.Editing), Assistants.Display);
        Group(L("接收方", "Recipient"), turns.Select(t => t.Target), vm.Recipient,
            s => vm.Limit(vm.Sender, s, vm.Model, vm.Editing), Assistants.Display);
        Group(L("模型", "Model"), turns.SelectMany(t => new[] { t.ActualModel, t.Model }).Where(x => x != ""), vm.Model,
            s => vm.Limit(vm.Sender, vm.Recipient, s, vm.Editing), s => s);
        Group(L("任务类型", "Access"), ["edit", "read"], vm.Editing == null ? "" : vm.Editing.Value ? "edit" : "read",
            s => vm.Limit(vm.Sender, vm.Recipient, vm.Model, s == "" ? null : s == "edit"),
            s => s == "edit" ? L("工作区修改", "Workspace edit") : L("只读复核", "Read only"));
        var clear = new MenuItem { Header = L("清除筛选", "Clear filters"), IsEnabled = vm.FilterCount > 0 };
        clear.Click += (_, _) => vm.Limit();
        menu.Items.Add(clear);
        Filters.ContextMenu = menu;
        menu.Opened += (_, _) => Filters.IsHitTestVisible = false;
        menu.Closed += (_, _) =>
        {
            Filters.IsHitTestVisible = true;
            if (Filters.ContextMenu == menu) Filters.ContextMenu = null;
        };
        menu.IsOpen = true;
    }

    void Populate()
    {
        Hint.Visibility = vm.Query.Length == 0 ? Visibility.Visible : Visibility.Hidden;
        var groups = vm.Sessions;
        Filters.Content = vm.FilterCount == 0 ? L("筛选 ▾", "Filter ▾") : L($"筛选 ({vm.FilterCount}) ▾", $"Filter ({vm.FilterCount}) ▾");
        Count.Text = L($"会话   {groups.Count}", $"Sessions   {groups.Count}");
        Sidebar.Width = new GridLength(Math.Clamp(vm.Tree.Layout.Width, 235, 460));
        activeSession = groups.FirstOrDefault(t => t.Group == vm.Tree.Layout.Selected) ??
            groups.FirstOrDefault(t => t.Group == activeSession?.Group) ?? groups.FirstOrDefault();
        RebuildRows();
        Draw(activeSession);
    }

    void SelectThread(object sender, SelectionChangedEventArgs e)
    {
        if (buildingTree || Threads.SelectedItem is not LibraryRow { Item: Turn t }) return;
        activeSession = t;
        vm.Tree.Layout.Selected = t.Group;
        PersistLayout();
        Draw(t);
    }
    static Brush ColorOf(string value) => (Brush)new BrushConverter().ConvertFromString(value)!;

    void Label(string text, string color = "Muted", int size = 13)
    {
        Body.Children.Add(new TextBlock
        {
            Text = text,
            Foreground = Paint(color),
            FontSize = size,
            FontWeight = FontWeights.Medium,
            TextWrapping = TextWrapping.Wrap,
            Margin = new(0, 8, 0, 10)
        });
    }

    void Message(string name, string text, bool question)
    {
        if (!question) Label(name, "Ink", 14);
        var box = new TextBox
        {
            Text = text.TrimEnd('\r', '\n'),
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            FontSize = draft.TextSize,
            IsReadOnlyCaretVisible = false,
            Foreground = Paint("Ink"),
            Padding = new(0)
        };
        TextBlock.SetLineHeight(box, draft.TextSize * 1.65);
        Body.Children.Add(new Border
        {
            Child = box,
            Background = question ? Paint("Bubble") : Brushes.Transparent,
            CornerRadius = new(17),
            Padding = question ? new(16, 10, 16, 10) : new(0),
            Margin = question ? new(58, 6, 0, 17) : new(0, 0, 0, 22),
            HorizontalAlignment = question ? HorizontalAlignment.Right : HorizontalAlignment.Stretch
        });
    }

    void Draw(Turn? t)
    {
        if (Options.Visibility != Visibility.Visible) CancelProbes();
        Body.Children.Clear();
        Scroll.ScrollToTop();
        Copy.Visibility = t == null ? Visibility.Collapsed : Visibility.Visible;
        Copy.IsEnabled = t?.Session.Length > 0;
        if (t == null)
        {
            Heading.Text = L("AgentRally 使用指南", "Getting started");
            Sub.ToolTip = null;
            Sub.Text = L("AgentRally    /    本地查看器", "AgentRally    /    Local viewer");
            if (turns.Count > 0) { Label(L("没有匹配的会话，请调整关键词或筛选条件。", "No results. Try another keyword.")); return; }
            if (Options.Visibility != Visibility.Visible) SetupPanel();
            return;
        }
        var items = turns.Where(x => x.Group == t.Group).Reverse().ToArray();
        Heading.Text = t.Title;
        Sub.Text = $"{t.Route}    ·    {items.Length} {L("轮", items.Length == 1 ? "turn" : "turns")}    ·    {State(t.State)}";
        Sub.ToolTip = t.Folder + "\n" + t.Session;
        foreach (var row in items)
        {
            if (row.ReviewState.Length > 0)
                Label(L("回审 · ", "Review · ") + (row.Reviewer == "" ? "" : Assistants.Display(row.Reviewer) + " · ") +
                    (row.ReviewState switch { "completed" => L("已完成", "Completed"), "failed" => L("失败", "Failed"), _ => L("未执行", "Skipped") }));
            Label($"{row.Time}     /     {State(row.State)}     {(row.Access == "file-edit" ? L("文件编辑", "File edit") : row.Write ? L("工作区修改", "Workspace edit") : L("只读复核", "Read only"))}     {(row.ActualModel == "" ? row.Model : row.ActualModel)}");
            Message(L("提问", "Request"), row.Question, true);
            Message(Assistants.Display(row.Target), row.Answer.Length > 0 ? row.Answer :
                row.State == "进行中" ? L("等待回复…", "Waiting for a reply…") : L("未找到最终回复", "No final response"), false);
        }
    }

    void CopyId(object sender, RoutedEventArgs e)
    {
        if (activeSession != null) CopyText(activeSession.SessionLink);
    }

}
