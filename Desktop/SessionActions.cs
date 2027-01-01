using AgentRally.Core;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using System.IO;

namespace Desktop;

public partial class MainWindow
{
    internal ContextMenu? ActiveRowMenu { get; private set; }
    string OpenCodeDeletionNote => L("\n删除 OpenCode 接收方会话时，其子会话也会一并删除。",
        "\nDeleting an OpenCode recipient session also deletes its child sessions.");

    void ShowActions(LibraryRow row, Control anchor)
    {
        ActiveRowMenu?.Close();
        var menu = BuildActions(row);
        ActiveRowMenu = menu;
        menu.Open(anchor);
    }

    void CopyText(string text)
    {
        if (text.Length == 0) return;
        CopyMarkdownText(text);
    }

    internal ContextMenu BuildActions(LibraryRow row)
    {
        var menu = new ContextMenu();
        MenuItem Add(string title, Action? run = null, bool enabled = true, MenuItem? parent = null)
        {
            var entry = new MenuItem { Header = title, IsEnabled = enabled };
            if (run != null) entry.Click += (_, _) =>
            {
                try { run(); }
                catch (Exception ex) { Status.Text = ex.Message; }
            };
            (parent?.Items ?? menu.Items).Add(entry);
            return entry;
        }
        void Sep() => menu.Items.Add(new Separator());
        void AddSourceCopy(Turn? turn, MenuItem? parent = null)
        {
            if (turn is { Source: "opencode" } && AgentRegistry.ValidSourceSession(turn.Source, turn.SourceSessionId))
                Add(L("复制原始对话 ID", "Copy source ID"), () => CopyText(turn.SourceSessionId), parent: parent);
            else
            {
                var link = turn?.SourceLink ?? "";
                Add(L("复制原始对话链接", "Copy source link"), () => CopyText(link), link != "", parent);
            }
        }

        if (row.Kind == RowType.Pinned || row.Key == ConversationTree.Inbox)
        {
            Add(row.Expanded ? L("折叠", "Collapse") : L("展开", "Expand"), () => ToggleBranch(row), !Filtering);
            return menu;
        }

        bool idle = !vm.Tree.Members(row).Any(t => vm.SessionHasRunning(t.Group));
        if (row.Kind == RowType.Folder)
        {
            var folder = vm.Tree.Folders[row.Key];
            Add(L("新建子文件夹", "New subfolder"), () => _ = CreateFolderAsync(row.Key));
            Add(folder.Pinned ? L("取消置顶", "Unpin") : L("置顶", "Pin"),
                () => EditLayout(tree => tree.PutFolder(row.Key, folder with { Pinned = !folder.Pinned })));
        }
        if (row.Item is { } session)
            Add(session.Favorite ? L("取消置顶", "Unpin") : L("置顶", "Pin"),
                () => UpdateSession(session, session.Alias, !session.Favorite), idle);
        Add(L("重命名  (F2)", "Rename  (F2)"), () => _ = RenameAsync(row), row.Item == null || idle);
        Sep();

        if (row.Item is { } item)
        {
            var copy = Add(L("复制", "Copy"));
            Add(L("复制对话链接", "Copy conversation link"), () => CopyText(item.SessionLink), item.SessionLink != "", copy);
            AddSourceCopy(item, copy);
            Add(L("复制纯 ID", "Copy ID only"), () => CopyText(item.Session), item.Session != "", copy);
            Add(L("复制为 Markdown", "Copy as Markdown"), () => CopyText(History.Markdown(item, vm.LoadFullSession(item))), true, copy);
            Add(L("复制全部对话内容", "Copy full conversation"), () =>
                CopyText(string.Join("\n\n", vm.LoadFullSession(item).Select(t =>
                    $"{(t.Source == "" ? L("提问", "Request") : Assistants.Display(t.Source))}\n{t.Question.TrimEnd()}\n\n{Assistants.Display(t.Target)}\n{t.Answer.TrimEnd()}"))), true, copy);
            Add(L("复制工作目录", "Copy working directory"), () => CopyText(item.Folder), item.Folder != "", copy);

            Add(L("导出 Markdown…", "Export Markdown…"), () => _ = ExportMarkdownAsync(item));
            Add(L("打开工作目录", "Open working directory"), () =>
            {
                if (FileDirectoryOpener != null) FileDirectoryOpener(item.Folder);
                else MarkdownView.OpenDirectory(item.Folder, Chinese, err => Status.Text = err);
            }, Directory.Exists(item.Folder));
        }
        else if (row.Kind == RowType.Origin)
        {
            AddSourceCopy(vm.Tree.Members(row).FirstOrDefault());
        }
        else
        {
            Add(L("全部展开", "Expand all"), () => ExpandAll(row, true), !Filtering);
            Add(L("全部折叠", "Collapse all"), () => ExpandAll(row, false), !Filtering);
        }

        var move = Add(L("移动到文件夹", "Move to folder"), enabled: idle);
        if (row.Kind == RowType.Folder)
            Add(L("顶层", "Top level"), () => EditLayout(tree => tree.Move(row, "")), CanMove(row, ""), move);
        foreach (var id in vm.Tree.Folders.Keys.OrderBy(vm.Tree.Breadcrumb))
        {
            if (row.Kind == RowType.Folder && (id == ConversationTree.Inbox || vm.Tree.Ancestors(id).Contains(row.Key))) continue;
            var eligible = CanMove(row, id);
            Add((eligible ? "" : "✓ ") + vm.Tree.Breadcrumb(id), () => EditLayout(tree => tree.Move(row, id)), eligible, move);
        }
        Add(L("新建文件夹…", "New folder…"), () => _ = CreateFolderAsync("", row), true, move);
        Sep();

        var delete = Add(row.Kind switch
        {
            RowType.Folder => L("删除文件夹…", "Delete folder…"),
            RowType.Origin => L("删除整组对话…", "Delete conversation group…"),
            _ => L("删除对话…", "Delete conversation…")
        }, () => _ = DeleteAsync(row));
        delete.Foreground = Paint(ThemeTokens.DangerKey);
        return menu;
    }

    async Task ExportMarkdownAsync(Turn item)
    {
        try
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = L("导出 Markdown", "Export Markdown"),
                SuggestedFileName = "AgentRally-" + item.Time.Replace('/', '-').Replace(':', '-') + ".md",
                DefaultExtension = "md",
                FileTypeChoices = [new FilePickerFileType("Markdown") { Patterns = ["*.md"] }]
            });
            if (file == null) return;
            Status.Text = await WriteMarkdownAsync(item, vm.LoadFullSession, file.OpenWriteAsync)
                ? L("已导出", "Exported")
                : L("会话已不存在，无法导出。", "The conversation no longer exists.");
        }
        catch (Exception ex) { Status.Text = ex.Message; }
    }

    void NewFolder(object? sender, RoutedEventArgs e) => _ = CreateFolderAsync("");

    internal static async Task<bool> WriteMarkdownAsync(Turn item, Func<Turn, List<Turn>> load, Func<Task<Stream>> open)
    {
        // Opening an existing destination can truncate it immediately.
        var rows = load(item);
        if (rows.Count == 0) return false;
        var markdown = History.Markdown(item, rows);
        await using var stream = await open();
        await using var writer = new StreamWriter(stream);
        await writer.WriteAsync(markdown);
        return true;
    }

    async Task CreateFolderAsync(string parent, LibraryRow? move = null)
    {
        if (await InputDialogAsync(L("新建文件夹", "New folder"), "") is not string name) return;
        var id = "folder:" + Guid.NewGuid().ToString("N");
        EditLayout(tree =>
        {
            tree.PutFolder(id, new(name, parent));
            Layout.Flat = false;
            if (move != null) tree.Move(move, id);
        });
        if (Filtering) { Search.Text = ""; vm.Limit(); }
        var added = Threads.ItemsSource?.OfType<LibraryRow>().FirstOrDefault(r => r.Key == id);
        if (added != null) Threads.ScrollIntoView(added);
    }

    void UpdateSession(Turn t, string title, bool pinned)
    {
        try
        {
            using var db = new History(current.DataDirectory());
            db.UpdateSession(t, title, pinned);
            renderedSession = null;
            Reload(true);
        }
        catch (Exception ex) { Status.Text = ex.Message; }
    }

    async Task RenameAsync(LibraryRow row)
    {
        if (row.Kind == RowType.Pinned || row.Key == ConversationTree.Inbox || (row.Item != null && vm.SessionHasRunning(row.Item.Group))) return;
        var value = row.Kind == RowType.Folder ? vm.Tree.Folders[row.Key].Name : row.Item?.Title ?? row.Title;
        if (await InputDialogAsync(L("重命名", "Rename"), value) is not string name) return;
        if (row.Item is { } item) UpdateSession(item, name, item.Favorite);
        else if (row.Kind == RowType.Origin) EditLayout(_ => Layout.Titles[row.Key] = name);
        else EditLayout(tree => tree.PutFolder(row.Key, tree.Folders[row.Key] with { Name = name }));
    }

    string FormatNativeCleanupWarning(IReadOnlyList<NativeSessionDeleteFailure> failures, bool cleared = false)
    {
        var zhTargets = string.Join("、", failures.Select(f => Assistants.Display(f.Target)).Distinct());
        var enTargets = string.Join(", ", failures.Select(f => Assistants.Display(f.Target)).Distinct());
        return cleared
            ? L($"本地历史已清空，但有 {failures.Count} 个原生会话未能清理（{zhTargets}），悬停查看详情。",
                $"Local history cleared, but {failures.Count} native session(s) could not be cleaned up ({enTargets}). Hover for details.")
            : L($"本地记录已删除，但有 {failures.Count} 个原生会话未能清理（{zhTargets}），悬停查看详情。",
                $"Local history deleted, but {failures.Count} native session(s) could not be cleaned up ({enTargets}). Hover for details.");
    }

    static string FormatNativeCleanupDetails(IReadOnlyList<NativeSessionDeleteFailure> failures) =>
        string.Join("\n", failures.Select(f => $"{Assistants.Display(f.Target)} ({f.Session}): {f.Reason}"));

    async Task DeleteAsync(LibraryRow row)
    {
        if (row.Kind == RowType.Pinned || row.Key == ConversationTree.Inbox) return;
        if (row.Kind == RowType.Folder)
        {
            if (await ConfirmDialogAsync(L("确认删除", "Confirm deletion"),
                L($"删除文件夹「{row.Title}」？对话移入未分类，子文件夹提升一级。磁盘文件不受影响。",
                  $"Delete folder “{row.Title}”? Conversations move to Unfiled. Subfolders move up one level. Files on disk are unaffected."), danger: true))
                EditLayout(tree => tree.RemoveFolder(row.Key));
            return;
        }

        var members = vm.Tree.Members(row);
        var totalTurns = members.Sum(m => vm.SessionTurnCount(m.Group));
        var message = L($"永久删除「{row.Title}」（{members.Length} 个协作会话，共 {totalTurns} 轮问答），并同步清理被调用 AI 的原生会话记录？包含筛选隐藏的记录。此操作无法撤销，不影响发起方原对话及项目文件。",
            $"Permanently delete “{row.Title}” ({members.Length} {(members.Length == 1 ? "conversation" : "conversations")}, {totalTurns} {(totalTurns == 1 ? "turn" : "turns")}), including filtered entries, and also remove the recipient AI's native session data? This cannot be undone. Original host chats and project files are unaffected.");
        if (members.Any(m => m.Target == "opencode")) message += OpenCodeDeletionNote;
        if (members.Any(m => vm.SessionHasRunning(m.Group))) message += L("\n删除不会停止正在运行的任务。", "\nRunning tasks will continue.");
        if (!await ConfirmDialogAsync(L("确认删除", "Confirm deletion"), message, danger: true)) return;

        List<NativeSessionRef> removed;
        try
        {
            vm.Tree.Forget(members);
            removed = vm.StoreLayout(members, totalTurns);
        }
        catch (Exception ex) { Reload(true); Status.Text = ex.Message; return; }

        renderedSession = null;
        await ReloadAsync(true);
        if (removed.Count == 0 || !IsLoaded) return;
        Status.Text = L("正在清理被调用方原生会话…", "Cleaning up recipient native sessions…");
        ToolTip.SetTip(Status, null);
        try
        {
            var failures = await vm.DeleteNativeSessionsAsync(removed);
            if (!IsLoaded) return;
            if (failures.Count == 0)
            {
                Status.Text = L("已删除协作记录及对应原生会话", "Deleted conversation and native session data");
                ToolTip.SetTip(Status, null);
            }
            else
            {
                Status.Text = FormatNativeCleanupWarning(failures);
                ToolTip.SetTip(Status, FormatNativeCleanupDetails(failures));
            }
        }
        catch (Exception ex)
        {
            if (IsLoaded) { Status.Text = ex.Message; ToolTip.SetTip(Status, null); }
        }
    }
}
