using AgentRally.Core;
using AgentRally.Markdown;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Ui = Wpf.Ui.Controls;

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
    Turn? activeSession;
    string? renderedGroup;
    readonly List<Turn> loadedTurns = [];
    int loadedSessionTotal;
    bool hasMoreOlder;
    long? olderCursorStarted;
    string? olderCursorKey;
    bool loadingOlder;
    CancellationTokenSource? renderCts;
    readonly Dictionary<string, FrameworkElement> turnAnchors = new(StringComparer.Ordinal);
    readonly List<DeferredAnswer> deferredAnswers = [];
    Button? loadOlderButton;
    bool buildingTree;

    sealed class DeferredAnswer(Border container, Turn row, string projectRoot)
    {
        public Border Container { get; } = container;
        public Turn Row { get; } = row;
        public string ProjectRoot { get; } = projectRoot;
        public bool Materialized { get; set; }
    }

    internal MarkdownCache ParseCache { get; } = new();
    internal IReadOnlyList<Turn> LoadedTurns => loadedTurns;
    internal bool HasMoreOlderTurns => hasMoreOlder;
    internal Action<Uri>? LinkOpener { get; set; }
    internal Action<string>? FileDirectoryOpener { get; set; }
    internal Func<string, bool>? ClipboardWriter { get; set; }
    internal Func<string, MdDocument>? MarkdownParser { get; set; }
    internal TimeSpan? CopyFeedbackDuration { get; set; }
    bool Chinese => draft.InterfaceLanguage() == "zh-CN";
    string L(string zh, string en) => Chinese ? zh : en;
    string State(string value) => Chinese ? value : value switch
    {
        "已完成" => "Completed",
        "进行中" => "Running",
        "失败" => "Failed",
        "已取消" => "Cancelled",
        "已超时" => "Timed out",
        "网络错误" => "Network error",
        _ => value
    };
    string AccessLabel(string access) => access switch
    {
        "sandbox-shell" => L("沙箱命令", "Sandbox commands"),
        "full-access" => L("完全访问权限", "Full access"),
        "file-edit" => L("文件编辑", "File edit"),
        "workspace-write" => L("工作区修改", "Workspace edit"),
        _ => L("只读复核", "Read only")
    };
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(3) };
    public MainWindow() : this(new WorkspaceViewModel()) => EnableTray();
    public MainWindow(WorkspaceViewModel model)
    {
        vm = model;
        InitializeComponent();
        savedTimer.Tick += (_, _) => ClearSavedFeedback();
        RowMenu.Closed += RowMenuClosed;
        Scroll.ScrollChanged += OnScrollChanged;
        VersionLabel.Text = "AgentRally    " + App.ReleaseVersion.ToString(3);
        Icon = AppIcon;
        var warning = vm.Load();
        DataContext = vm;
        Search.SetBinding(TextBox.TextProperty, new System.Windows.Data.Binding(nameof(vm.Query)) { Source = vm, UpdateSourceTrigger = System.Windows.Data.UpdateSourceTrigger.PropertyChanged });
        vm.DataInvalidated += () => ParseCache.Clear();
        vm.Filtered += Populate;
        ApplyAppearance();
        Configure();
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += SystemChanged;
        Closed += (_, _) =>
        {
            CancelRender();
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

    void CancelRender()
    {
        try { renderCts?.Cancel(); } catch (ObjectDisposedException) { }
        renderCts?.Dispose();
        renderCts = null;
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

    async Task<bool> ReloadAsync(bool force)
    {
        try
        {
            if (force) vm.Refresh();
            else if (!await vm.PollAsync()) return false;
            Status.Text = current.AutoSave ? L("自动记录开启 · 本机明文", "History on · Local plaintext") : L("自动记录已关闭", "History off");
            Status.ToolTip = current.RefreshSeconds == 0 ? L("仅本机  ·  手动刷新", "Local  ·  Manual refresh") : L($"仅本机  ·  每 {current.RefreshSeconds} 秒刷新", $"Local  ·  Refresh every {current.RefreshSeconds}s");
            return true;
        }
        catch (Exception ex) { Status.Text = L("读取失败 · ", "Read failed · ") + ex.Message; return false; }
    }

    async void Reload(bool force) => await ReloadAsync(force);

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
        void Group(string title, IEnumerable<string> options, string selected, Action<string> change, Func<string, string> label, bool sort = true)
        {
            var group = new MenuItem { Header = title };
            IEnumerable<string> values = options.Distinct();
            if (sort) values = values.OrderBy(x => x);
            foreach (var value in values.Prepend(""))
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
        Group(L("发起方", "Sender"), vm.Facets.Senders, vm.Sender,
            s => vm.Limit(s, vm.Recipient, vm.Model, vm.Access), Assistants.Display);
        Group(L("接收方", "Recipient"), vm.Facets.Recipients, vm.Recipient,
            s => vm.Limit(vm.Sender, s, vm.Model, vm.Access), Assistants.Display);
        Group(L("模型", "Model"), vm.Facets.Models, vm.Model,
            s => vm.Limit(vm.Sender, vm.Recipient, s, vm.Access), s => s);
        Group(L("任务类型", "Access"), ["read-only", "file-edit", "workspace-write", "sandbox-shell", "full-access"], vm.Access,
            s => vm.Limit(vm.Sender, vm.Recipient, vm.Model, s), AccessLabel, sort: false);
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

    TextBlock CreateLabel(string text, string color = "Muted", int size = 13) => new()
    {
        Text = text,
        Foreground = Paint(color),
        FontSize = size,
        FontWeight = FontWeights.Medium,
        TextWrapping = TextWrapping.Wrap,
        Margin = new(0, 8, 0, 10)
    };

    void Label(string text, string color = "Muted", int size = 13) => Body.Children.Add(CreateLabel(text, color, size));

    bool CopyMarkdownText(string text)
    {
        if (ClipboardWriter != null) return ClipboardWriter(text);
        try
        {
            Clipboard.SetText(text);
            Status.Text = L("已复制到剪贴板", "Copied to clipboard");
            return true;
        }
        catch
        {
            Status.Text = L("剪贴板忙，请重试", "Clipboard busy. Try again.");
            return false;
        }
    }

    void OpenMarkdownLink(Uri uri)
    {
        if (LinkOpener != null) LinkOpener(uri);
        else MarkdownView.OpenExternalLink(uri, err => Status.Text = err);
    }

    void OpenMarkdownFileDirectory(string fullPath, string? projectRoot)
    {
        if (FileDirectoryOpener != null) FileDirectoryOpener(fullPath);
        else MarkdownView.OpenContainingDirectory(fullPath, projectRoot, Chinese, err => Status.Text = err);
    }

    MarkdownRenderOptions CreateRenderOptions(string? projectRoot) => new(
        Theme: CurrentMarkdownTheme(),
        FontFamily: FontFamily,
        FontSize: draft.TextSize,
        Chinese: Chinese,
        CopyText: CopyMarkdownText,
        OpenLink: OpenMarkdownLink,
        CopyFeedbackDuration: CopyFeedbackDuration,
        Parse: md => MarkdownParser != null ? MarkdownParser(md) : ParseCache.GetOrParse(md, projectRoot),
        ProjectRoot: projectRoot,
        OpenFileDirectory: path => OpenMarkdownFileDirectory(path, projectRoot));

    FrameworkElement BuildAnswerHeader(string name, string rawAnswer)
    {
        var copyLabel = L("复制", "Copy");
        var copiedLabel = L("已复制", "Copied");
        var copyButton = new Ui.Button
        {
            Tag = "CopyAnswerButton",
            Content = copyLabel,
            Appearance = Ui.ControlAppearance.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(8, 2, 8, 2),
            FontFamily = FontFamily,
            FontSize = 12,
            Foreground = Paint("Muted"),
            VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(copyButton, L("复制回答", "Copy answer"));

        var feedbackTimer = new DispatcherTimer
        {
            Interval = CopyFeedbackDuration ?? TimeSpan.FromMilliseconds(1600)
        };
        feedbackTimer.Tick += (_, _) =>
        {
            feedbackTimer.Stop();
            copyButton.Content = copyLabel;
            copyButton.Foreground = Paint("Muted");
        };
        copyButton.Unloaded += (_, _) => feedbackTimer.Stop();
        copyButton.Click += (_, _) =>
        {
            if (CopyMarkdownText(rawAnswer))
            {
                copyButton.Content = copiedLabel;
                copyButton.Foreground = Paint("Success");
                feedbackTimer.Stop();
                feedbackTimer.Start();
            }
        };

        var title = new TextBlock
        {
            Text = name,
            Foreground = Paint("Ink"),
            FontSize = 14,
            FontWeight = FontWeights.Medium,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        };

        var dock = new DockPanel { Margin = new Thickness(0, 8, 0, 10) };
        DockPanel.SetDock(copyButton, Dock.Right);
        dock.Children.Add(copyButton);
        dock.Children.Add(title);
        return dock;
    }

    readonly HashSet<string> stopping = new();

    Button CreateStopButton(string key)
    {
        var button = new Button
        {
            Content = L("停止任务", "Stop task"), HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 5, 0, 5), IsEnabled = !stopping.Contains(key),
            ToolTip = L("停止本轮执行或回审，保留已写入的文件。", "Stop this turn or review. Keep existing edits.")
        };
        button.Click += async (_, _) =>
        {
            if (!stopping.Add(key)) return;
            button.IsEnabled = false;
            try
            {
                var accepted = await TaskStop.Request(key);
                if (!button.IsLoaded) return;
                button.Content = accepted ? L("正在停止…", "Stopping…") : L("未连接，重试停止", "Unavailable. Retry stop");
                button.IsEnabled = !accepted;
                if (accepted)
                {
                    // Manual-refresh profiles also need the final history update after cleanup.
                    for (int i = 0; i < 10 && button.IsLoaded; i++)
                    {
                        await Task.Delay(300);
                        if (!button.IsLoaded) break;
                        await ReloadAsync(false);
                        if (!loadedTurns.Any(t => t.Key == key && t.State == "进行中")) break;
                    }
                }
                else await ReloadAsync(false);
            }
            finally { stopping.Remove(key); }
        };
        return button;
    }

    List<UIElement> BuildTurnElements(Turn row, bool deferAnswer)
    {
        var elements = new List<UIElement>(6);
        if (row.ReviewState.Length > 0)
            elements.Add(CreateLabel(L("回审 · ", "Review · ") + (row.Reviewer == "" ? "" : Assistants.Display(row.Reviewer) + " · ") +
                (row.ReviewState switch { "completed" => L("已完成", "Completed"), "failed" => L("失败", "Failed"), _ => L("未执行", "Skipped") })));
        var access = row.Access switch
        {
            "sandbox-shell" => L("文件编辑及沙箱命令", "File edits and sandbox commands"),
            "full-access" => L("完全访问权限", "Full access"),
            "file-edit" => L("文件编辑", "File edit"),
            "workspace-write" => L("工作区修改", "Workspace edit"),
            _ => L("只读复核", "Read only")
        };
        var meta = CreateLabel($"{row.Time}     /     {State(row.State)}     {access}     {(row.ActualModel == "" ? row.Model : row.ActualModel)}");
        turnAnchors[row.Key] = meta;
        elements.Add(meta);
        if (row.State == "进行中") elements.Add(CreateStopButton(row.Key));

        var options = CreateRenderOptions(row.Folder);
        elements.Add(new Border
        {
            Child = MarkdownView.CreatePlainText(row.Question, options),
            Background = Paint("Bubble"),
            CornerRadius = new(17),
            Padding = new(16, 10, 16, 10),
            Margin = new(58, 6, 0, 17),
            HorizontalAlignment = HorizontalAlignment.Right
        });

        bool hasAnswer = !string.IsNullOrWhiteSpace(row.Answer);
        var assistantName = Assistants.Display(row.Target);
        if (!hasAnswer)
        {
            elements.Add(CreateLabel(assistantName, "Ink", 14));
            var statusText = row.State == "进行中" ? L("等待回复…", "Waiting for a reply…") : L("未找到最终回复", "No final response");
            elements.Add(new Border
            {
                Child = MarkdownView.CreatePlainText(statusText, options),
                Background = Brushes.Transparent,
                CornerRadius = new(17),
                Padding = new(0),
                Margin = new(0, 0, 0, 22),
                HorizontalAlignment = HorizontalAlignment.Stretch
            });
        }
        else
        {
            elements.Add(BuildAnswerHeader(assistantName, row.Answer));
            var answerBorder = new Border
            {
                Tag = "AnswerContent",
                Background = Brushes.Transparent,
                Margin = new(0, 0, 0, 22),
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            if (deferAnswer)
            {
                answerBorder.MinHeight = 36;
                deferredAnswers.Add(new DeferredAnswer(answerBorder, row, row.Folder));
            }
            else
            {
                answerBorder.Child = MarkdownView.Render(row.Answer, options).Element;
            }
            elements.Add(answerBorder);
        }

        return elements;
    }

    void MaterializeAnswer(DeferredAnswer slot)
    {
        if (slot.Materialized) return;
        slot.Materialized = true;
        slot.Container.ClearValue(MinHeightProperty);
        slot.Container.Child = MarkdownView.Render(slot.Row.Answer, CreateRenderOptions(slot.ProjectRoot)).Element;
    }

    bool IsNearViewport(FrameworkElement element)
    {
        if (!element.IsLoaded || Scroll.ViewportHeight <= 0) return false;
        try
        {
            var top = element.TransformToAncestor(Scroll).Transform(new Point(0, 0)).Y;
            var bottom = top + element.ActualHeight;
            return bottom >= -Scroll.ViewportHeight && top <= Scroll.ViewportHeight * 2;
        }
        catch (InvalidOperationException) { return false; }
    }

    void MaterializeVisibleAnswers()
    {
        if (deferredAnswers.Count == 0) return;
        for (int i = 0; i < deferredAnswers.Count; i++)
        {
            var slot = deferredAnswers[i];
            if (!slot.Materialized && IsNearViewport(slot.Container))
                MaterializeAnswer(slot);
        }
    }

    void ScheduleDeferredRendering(CancellationToken token)
    {
        if (deferredAnswers.Count == 0) return;
        Dispatcher.InvokeAsync(() =>
        {
            if (token.IsCancellationRequested) return;
            DeferredAnswer? next = deferredAnswers.FirstOrDefault(s => !s.Materialized && IsNearViewport(s.Container))
                ?? deferredAnswers.LastOrDefault(s => !s.Materialized);
            if (next == null) return;
            MaterializeAnswer(next);
            if (!token.IsCancellationRequested && deferredAnswers.Any(s => !s.Materialized))
                ScheduleDeferredRendering(token);
        }, DispatcherPriority.Background);
    }

    Button CreateLoadOlderButton()
    {
        var btn = new Ui.Button
        {
            Tag = "LoadOlderButton",
            Content = L("加载更早记录", "Load older turns"),
            Appearance = Ui.ControlAppearance.Secondary,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 14),
            Padding = new Thickness(14, 5, 14, 5),
            FontSize = 12
        };
        btn.Click += (_, _) => LoadOlderTurns();
        return btn;
    }

    void OnScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        MaterializeVisibleAnswers();
        if (e.VerticalChange < 0 && hasMoreOlder && !loadingOlder && Scroll.ScrollableHeight > 0 && Scroll.VerticalOffset <= 60)
            LoadOlderTurns();
    }

    internal bool LoadOlderTurns()
    {
        if (loadingOlder || !hasMoreOlder || activeSession == null || !olderCursorStarted.HasValue || olderCursorKey == null)
            return false;
        loadingOlder = true;
        try
        {
            var older = vm.LoadSessionPage(activeSession, olderCursorStarted, olderCursorKey);
            if (older.Turns.Count == 0)
            {
                hasMoreOlder = false;
                if (loadOlderButton != null)
                {
                    Body.Children.Remove(loadOlderButton);
                    loadOlderButton = null;
                }
                return false;
            }

            Body.UpdateLayout();
            Scroll.UpdateLayout();
            double previousExtent = Scroll.ExtentHeight;
            double previousOffset = Scroll.VerticalOffset;

            loadedTurns.InsertRange(0, older.Turns);
            hasMoreOlder = older.HasMore;
            olderCursorStarted = older.CursorStarted;
            olderCursorKey = older.CursorKey;

            int insertIndex = loadOlderButton != null ? 1 : 0;
            if (!hasMoreOlder && loadOlderButton != null)
            {
                Body.Children.Remove(loadOlderButton);
                loadOlderButton = null;
                insertIndex = 0;
            }

            foreach (var row in older.Turns)
            {
                foreach (var el in BuildTurnElements(row, deferAnswer: false))
                    Body.Children.Insert(insertIndex++, el);
            }

            Body.UpdateLayout();
            Scroll.UpdateLayout();
            double delta = Scroll.ExtentHeight - previousExtent;
            Scroll.ScrollToVerticalOffset(Math.Max(0, previousOffset + delta));
            return true;
        }
        finally { loadingOlder = false; }
    }

    void Draw(Turn? t)
    {
        CancelRender();
        if (Options.Visibility != Visibility.Visible) CancelProbes();

        bool sameSession = t != null && t.Group == renderedGroup;
        double oldOffset = Scroll.VerticalOffset;
        double oldScrollable = Scroll.ScrollableHeight;
        bool wasNearBottom = sameSession && oldScrollable > 0 && (oldScrollable - oldOffset) <= 48;

        Body.Children.Clear();
        turnAnchors.Clear();
        deferredAnswers.Clear();
        loadOlderButton = null;

        Copy.Visibility = t == null ? Visibility.Collapsed : Visibility.Visible;
        Copy.IsEnabled = t?.Session.Length > 0;
        if (t == null)
        {
            renderedGroup = null;
            loadedTurns.Clear();
            loadedSessionTotal = 0;
            hasMoreOlder = false;
            olderCursorStarted = null;
            olderCursorKey = null;
            Scroll.ScrollToTop();
            Heading.Text = L("AgentRally 使用指南", "Getting started");
            Sub.ToolTip = null;
            Sub.Text = L("AgentRally    /    本地查看器", "AgentRally    /    Local viewer");
            if (vm.TotalTurns > 0) { Label(L("没有匹配的会话，请调整关键词或筛选条件。", "No results. Try another keyword.")); return; }
            if (Options.Visibility != Visibility.Visible) SetupPanel();
            return;
        }

        string? hitTurnKey = !string.IsNullOrWhiteSpace(vm.Query) && vm.SearchHits.TryGetValue(t.Group, out var hit) ? hit : null;
        TurnPage page;
        if (hitTurnKey != null && (!sameSession || !loadedTurns.Any(x => x.Key == hitTurnKey)))
        {
            page = vm.LoadSessionToTurn(t, hitTurnKey);
        }
        else if (sameSession)
        {
            int added = Math.Max(0, vm.SessionTurnCount(t.Group) - loadedSessionTotal);
            int keepCount = Math.Max(vm.PageSize, loadedTurns.Count + added);
            page = History.ReadExistingSessionPage(current.DataDirectory(), t.Target, t.Session, t.Key, keepCount);
        }
        else
        {
            page = vm.LoadSessionPage(t);
        }

        loadedTurns.Clear();
        loadedTurns.AddRange(page.Turns);
        loadedSessionTotal = page.TotalCount;
        hasMoreOlder = page.HasMore;
        olderCursorStarted = page.CursorStarted;
        olderCursorKey = page.CursorKey;
        renderedGroup = t.Group;

        Heading.Text = t.Title;
        Sub.Text = $"{t.Route}    ·    {page.TotalCount} {L("轮", page.TotalCount == 1 ? "turn" : "turns")}    ·    {State(t.State)}";
        Sub.ToolTip = t.Folder + "\n" + t.Session;

        if (hasMoreOlder)
        {
            loadOlderButton = CreateLoadOlderButton();
            Body.Children.Add(loadOlderButton);
        }

        int count = loadedTurns.Count;
        int immediateStart = 0;
        int immediateEnd = count - 1;
        if (count > 8)
        {
            if (hitTurnKey != null)
            {
                int hitIndex = loadedTurns.FindIndex(x => x.Key == hitTurnKey);
                if (hitIndex >= 0)
                {
                    immediateStart = Math.Max(0, hitIndex - 3);
                    immediateEnd = Math.Min(count - 1, hitIndex + 3);
                }
            }
            else if (!sameSession)
            {
                immediateStart = 0;
                immediateEnd = Math.Min(count - 1, 5);
            }
            else if (wasNearBottom)
            {
                immediateStart = Math.Max(0, count - 6);
                immediateEnd = count - 1;
            }
            else if (oldScrollable > 0)
            {
                int center = Math.Clamp((int)Math.Round((oldOffset / oldScrollable) * (count - 1)), 0, count - 1);
                immediateStart = Math.Max(0, center - 3);
                immediateEnd = Math.Min(count - 1, center + 3);
            }
        }

        for (int i = 0; i < count; i++)
        {
            bool defer = i < immediateStart || i > immediateEnd;
            foreach (var el in BuildTurnElements(loadedTurns[i], defer))
                Body.Children.Add(el);
        }

        if (hitTurnKey != null && turnAnchors.TryGetValue(hitTurnKey, out var hitElement))
        {
            Body.UpdateLayout();
            Scroll.UpdateLayout();
            hitElement.BringIntoView();
        }
        else if (!sameSession)
        {
            Scroll.ScrollToTop();
        }
        else
        {
            Body.UpdateLayout();
            Scroll.UpdateLayout();
            if (wasNearBottom) Scroll.ScrollToBottom();
            else Scroll.ScrollToVerticalOffset(Math.Clamp(oldOffset, 0, Scroll.ScrollableHeight));
        }

        if (deferredAnswers.Count > 0)
        {
            renderCts = new CancellationTokenSource();
            ScheduleDeferredRendering(renderCts.Token);
        }
    }

    void CopyId(object sender, RoutedEventArgs e)
    {
        if (activeSession != null) CopyText(activeSession.SessionLink);
    }

}
