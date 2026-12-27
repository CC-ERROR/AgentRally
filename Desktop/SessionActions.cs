using AgentRally.Core;
using Microsoft.Win32;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Glyph = Wpf.Ui.Controls.SymbolRegular;
using Ui = Wpf.Ui.Controls;

namespace Desktop;

public partial class MainWindow
{
    internal ContextMenu RowMenu { get; } = new();

    void RowMenuClosed(object sender, RoutedEventArgs e)
    {
        if (RowMenu.IsOpen) return;
        if (RowMenu.PlacementTarget is ButtonBase button) button.ClearValue(IsHitTestVisibleProperty);
        RowMenu.PlacementTarget = null;
        RowMenu.Items.Clear();
    }

    void ShowActions(LibraryRow row, FrameworkElement anchor, bool mouse = false)
    {
        if (RowMenu.PlacementTarget is ButtonBase previous)
        {
            if (RowMenu.IsOpen && previous == anchor) { RowMenu.IsOpen = false; return; }
            // The previous popup can still be fading out when another row is invoked.
            previous.ClearValue(IsHitTestVisibleProperty);
        }
        var menu = BuildActions(row);
        menu.PlacementTarget = anchor;
        menu.Placement = mouse ? PlacementMode.MousePoint : PlacementMode.Bottom;
        if (anchor is ButtonBase) anchor.IsHitTestVisible = false;
        menu.IsOpen = true;
    }

    void CopyText(string text)
    {
        if (text.Length == 0) return;
        try { Clipboard.SetText(text); Status.Text = L("已复制到剪贴板", "Copied to clipboard"); }
        catch { Status.Text = L("剪贴板忙，请重试", "Clipboard busy. Try again."); }
    }

    internal ContextMenu BuildActions(LibraryRow row)
    {
        // All entry points use the window's typography, independent of the placement target.
        var menu = RowMenu;
        menu.Items.Clear();
        menu.FontFamily = FontFamily;
        menu.FontSize = FontSize;
        menu.FontWeight = FontWeights.Normal;
        MenuItem Add(string title, Glyph glyph, Action? run = null, bool enabled = true, MenuItem? parent = null)
        {
            var entry = new MenuItem
            {
                Header = title, IsEnabled = enabled,
                FontFamily = menu.FontFamily, FontSize = menu.FontSize, FontWeight = menu.FontWeight,
                MinHeight = 28, Padding = new Thickness(8, 3, 8, 3),
                Icon = new Wpf.Ui.Controls.SymbolIcon { Symbol = glyph, FontSize = 16 }
            };
            if (run != null) entry.Click += (_, _) =>
            {
                try { run(); }
                catch (Exception ex) { Status.Text = ex.Message; }
            };
            (parent?.Items ?? menu.Items).Add(entry);
            return entry;
        }
        void Separator() => menu.Items.Add(new Separator());
        if (row.Kind == RowType.Pinned || row.Key == ConversationTree.Inbox)
        {
            Add(row.Expanded ? L("折叠", "Collapse") : L("展开", "Expand"), Glyph.Folder24, () => ToggleBranch(row), !Filtering);
            return menu;
        }
        bool idle = !vm.Tree.Members(row).Any(t => t.State == "进行中");
        if (row.Kind == RowType.Folder)
        {
            var folder = vm.Tree.Folders[row.Key];
            Add(L("新建子文件夹", "New subfolder"), Glyph.FolderAdd24, () => CreateFolder(row.Key));
            Add(folder.Pinned ? L("取消置顶", "Unpin") : L("置顶", "Pin"), Glyph.Pin24,
                () => EditLayout(tree => tree.PutFolder(row.Key, folder with { Pinned = !folder.Pinned })));
        }
        if (row.Item is { } session)
            Add(session.Favorite ? L("取消置顶", "Unpin") : L("置顶", "Pin"), Glyph.Pin24,
                () => UpdateSession(session, session.Alias, !session.Favorite), idle);
        Add(L("重命名", "Rename"), Glyph.Edit24, () => Rename(row), row.Item == null || idle).InputGestureText = "F2";
        Separator();
        if (row.Item is { } item)
        {
            var rows = turns.Where(t => t.Group == item.Group).Reverse().ToArray();
            var copy = Add(L("复制", "Copy"), Glyph.Copy24);
            Add(L("复制对话链接", "Copy conversation link"), Glyph.Link24, () => CopyText(item.SessionLink), item.SessionLink != "", copy);
            Add(L("复制原始对话链接", "Copy source link"), Glyph.Link24, () => CopyText(item.SourceLink), item.SourceLink != "", copy);
            Add(L("复制纯 ID", "Copy ID only"), Glyph.Copy24, () => CopyText(item.Session), item.Session != "", copy);
            Add(L("复制为 Markdown", "Copy as Markdown"), Glyph.Document24, () => CopyText(History.Markdown(item, rows)), true, copy);
            Add(L("复制全部对话内容", "Copy full conversation"), Glyph.Chat24, () =>
                CopyText(string.Join("\n\n", rows.Select(t => $"{(t.Source == "" ? L("提问", "Request") : Assistants.Display(t.Source))}\n{t.Question.TrimEnd()}\n\n{Assistants.Display(t.Target)}\n{t.Answer.TrimEnd()}"))), true, copy);
            Add(L("复制工作目录", "Copy working directory"), Glyph.Folder24, () => CopyText(item.Folder), item.Folder != "", copy);
            Add(L("导出 Markdown…", "Export Markdown…"), Glyph.Save24, () =>
            {
                var save = new SaveFileDialog { Filter = "Markdown (*.md)|*.md", FileName = "AgentRally-" + item.Time.Replace('/', '-').Replace(':', '-') + ".md" };
                if (save.ShowDialog(this) != true) return;
                File.WriteAllText(save.FileName, History.Markdown(item, rows));
                Status.Text = L("已导出", "Exported");
            });
            Add(L("打开工作目录", "Open working directory"), Glyph.FolderOpen24, () =>
            {
                if (Directory.Exists(item.Folder) && Path.IsPathFullyQualified(item.Folder))
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(item.Folder) { UseShellExecute = true });
            }, Directory.Exists(item.Folder));
        }
        else if (row.Kind == RowType.Origin)
        {
            var origin = vm.Tree.Members(row).FirstOrDefault()?.SourceLink ?? "";
            Add(L("复制原始对话链接", "Copy source link"), Glyph.Link24, () => CopyText(origin), origin != "");
        }
        else
        {
            Add(L("全部展开", "Expand all"), Glyph.ChevronDown24, () => ExpandAll(row, true), !Filtering);
            Add(L("全部折叠", "Collapse all"), Glyph.ChevronRight24, () => ExpandAll(row, false), !Filtering);
        }
        var move = Add(L("移动到文件夹", "Move to folder"), Glyph.Folder24, enabled: idle);
        if (row.Kind == RowType.Folder)
            Add(L("顶层", "Top level"), Glyph.Folder24, () => EditLayout(tree => tree.Move(row, "")), CanMove(row, ""), move);
        foreach (var id in vm.Tree.Folders.Keys.OrderBy(vm.Tree.Breadcrumb))
        {
            if (row.Kind == RowType.Folder && (id == ConversationTree.Inbox || vm.Tree.Ancestors(id).Contains(row.Key))) continue;
            var eligible = CanMove(row, id);
            Add(vm.Tree.Breadcrumb(id), eligible ? Glyph.Folder24 : Glyph.Checkmark16,
                () => EditLayout(tree => tree.Move(row, id)), eligible, move);
        }
        Add(L("新建文件夹…", "New folder…"), Glyph.FolderAdd24, () => CreateFolder("", row), true, move);
        Separator();
        var delete = Add(row.Kind switch
        {
            RowType.Folder => L("删除文件夹…", "Delete folder…"),
            RowType.Origin => L("删除整组对话…", "Delete conversation group…"),
            _ => L("删除对话…", "Delete conversation…")
        }, Glyph.Delete24, () => Delete(row));
        delete.InputGestureText = "Del";
        delete.Foreground = new SolidColorBrush(Color.FromRgb(226, 77, 77));
        return menu;
    }

    string? AskName(string title, string value)
    {
        var input = new Ui.TextBox
        {
            Text = value, MaxLength = 120, Margin = new(0, 0, 0, 14),
            Background = Paint("Field"), Foreground = Paint("Ink"), CaretBrush = Paint("Ink")
        };
        var header = new Ui.TitleBar
        {
            Title = title, Height = 38, ApplicationTheme = Chrome.ApplicationTheme,
            Icon = new Ui.ImageIcon { Source = Icon }, Background = Paint("Side"),
            Foreground = Paint("Ink"), ButtonsForeground = Paint("Ink"),
            ShowMinimize = false, ShowMaximize = false, CanMaximize = false
        };
        var panel = new StackPanel { Margin = new(18, 16, 18, 16) };
        var content = new StackPanel { Background = Paint("Page") };
        content.Children.Add(new Border { Child = header, BorderBrush = Paint("Line"), BorderThickness = new(0, 0, 0, 1) });
        content.Children.Add(panel);
        var dialog = new Ui.FluentWindow
        {
            Title = title, Owner = this, Width = 410, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ExtendsContentIntoTitleBar = true, WindowBackdropType = Ui.WindowBackdropType.None, ShowInTaskbar = false,
            SizeToContent = SizeToContent.Height, MinHeight = 0, ResizeMode = ResizeMode.NoResize, Icon = Icon,
            FontFamily = FontFamily, Background = Paint("Page"), Foreground = Paint("Ink"), Content = content
        };
        var ok = Primary(L("保存", "Save"), () => dialog.DialogResult = true);
        ok.IsDefault = true;
        void ValidateName()
        {
            ok.IsEnabled = !string.IsNullOrWhiteSpace(input.Text);
            ok.Foreground = ok.IsEnabled ? Brushes.White : Paint("Muted");
        }
        ValidateName();
        input.TextChanged += (_, _) => ValidateName();
        var cancel = ActionButton(L("取消", "Cancel"), null);
        cancel.IsCancel = true;
        cancel.Margin = new(0, 0, 8, 0);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(cancel); buttons.Children.Add(ok);
        panel.Children.Add(input); panel.Children.Add(buttons);
        dialog.Loaded += (_, _) => { input.Focus(); input.SelectAll(); };
        return dialog.ShowDialog() == true ? input.Text.Trim() : null;
    }

    void NewFolder(object sender, RoutedEventArgs e) => CreateFolder("");

    void CreateFolder(string parent, LibraryRow? move = null)
    {
        if (AskName(L("新建文件夹", "New folder"), "") is not string name) return;
        var id = "folder:" + Guid.NewGuid().ToString("N");
        EditLayout(tree =>
        {
            tree.PutFolder(id, new(name, parent));
            Layout.Flat = false;
            if (move != null) tree.Move(move, id);
        });
        if (Filtering) { Search.Clear(); vm.Limit(); }
        var added = Threads.Items.OfType<LibraryRow>().FirstOrDefault(r => r.Key == id);
        if (added != null) Threads.ScrollIntoView(added);
    }

    void UpdateSession(Turn t, string title, bool pinned)
    {
        try
        {
            using var db = new History(current.DataDirectory());
            db.UpdateSession(t, title, pinned);
            Reload(true);
        }
        catch (Exception ex) { Status.Text = ex.Message; }
    }

    void Rename(LibraryRow row)
    {
        if (row.Kind == RowType.Pinned || row.Key == ConversationTree.Inbox || row.Item?.State == "进行中") return;
        var value = row.Kind == RowType.Folder ? vm.Tree.Folders[row.Key].Name : row.Item?.Title ?? row.Title;
        if (AskName(L("重命名", "Rename"), value) is not string name) return;
        if (row.Item is { } item) UpdateSession(item, name, item.Favorite);
        else if (row.Kind == RowType.Origin) EditLayout(_ => Layout.Titles[row.Key] = name);
        else EditLayout(tree => tree.PutFolder(row.Key, tree.Folders[row.Key] with { Name = name }));
    }

    void Delete(LibraryRow row)
    {
        if (row.Kind == RowType.Pinned || row.Key == ConversationTree.Inbox) return;
        bool Confirm(string text) => MessageBox.Show(this, text, L("确认删除", "Confirm deletion"),
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
        if (row.Kind == RowType.Folder)
        {
            if (Confirm(L($"删除文件夹「{row.Title}」？对话移入未分类，子文件夹提升一级。磁盘文件不受影响。",
                $"Delete folder “{row.Title}”? Conversations move to Unfiled. Subfolders move up one level. Files on disk are unaffected.")))
                EditLayout(tree => tree.RemoveFolder(row.Key));
            return;
        }
        var members = vm.Tree.Members(row);
        var keys = members.Select(t => t.Group).ToHashSet();
        var rows = turns.Where(t => keys.Contains(t.Group)).ToArray();
        var message = L($"永久删除「{row.Title}」在此文件夹下的 {members.Length} 个本地会话，共 {rows.Length} 轮问答？包含筛选隐藏的记录。此操作无法撤销，不影响原服务记录。",
            $"Permanently delete “{row.Title}” in this folder, including filtered entries? {members.Length} local conversations, {rows.Length} turns. This cannot be undone. Provider history is unaffected.");
        if (rows.Any(t => t.State == "进行中")) message += L("\n删除不会停止正在运行的任务。", "\nRunning tasks will continue.");
        if (!Confirm(message)) return;
        try
        {
            vm.Tree.Forget(members);
            vm.StoreLayout(members, rows.Length);
            Reload(true);
        }
        catch (Exception ex) { Reload(true); Status.Text = ex.Message; }
    }
}
