using AgentRally.Core;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Ui = Wpf.Ui.Controls;

namespace Desktop;

public partial class MainWindow
{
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
            MarkdownView.OpenDirectory(current.DataDirectory(), Chinese, err => ErrorText.Text = err);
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
}
