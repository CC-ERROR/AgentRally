using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using ListBoxItem = System.Windows.Controls.ListBoxItem;

namespace Desktop;

public partial class MainWindow
{
    LibraryLayout Layout => vm.Tree.Layout;
    bool Filtering => vm.FilterCount != 0 || !string.IsNullOrWhiteSpace(vm.Query);

    void RebuildRows()
    {
        ListGlyph.Visibility = Layout.Flat ? Visibility.Collapsed : Visibility.Visible;
        FolderGlyph.Visibility = Layout.Flat ? Visibility.Visible : Visibility.Collapsed;
        SwitchView.ToolTip = Layout.Flat ? L("分组视图", "Grouped view") : L("列表视图", "List view");
        var rows = vm.Tree.Rows(vm.Sessions, Filtering);
        buildingTree = true;
        try
        {
            Threads.ItemsSource = rows;
            Threads.SelectedItem = rows.LastOrDefault(r => r.Item != null && r.Key == activeSession?.Group);
        }
        finally { buildingTree = false; }
    }

    void PersistLayout()
    {
        try { vm.StoreLayout(); }
        catch (Exception ex) { Reload(true); Status.Text = ex.Message; }
    }

    void EditLayout(Action<ConversationTree> edit)
    {
        try
        {
            edit(vm.Tree);
            vm.StoreLayout();
            Reload(true);
        }
        catch (Exception ex) { Reload(true); Status.Text = ex.Message; }
    }

    void ResizeSidebar(object sender, DragCompletedEventArgs e)
    {
        Layout.Width = Sidebar.ActualWidth;
        PersistLayout();
    }

    void ToggleView(object sender, RoutedEventArgs e)
    {
        Layout.Flat = !Layout.Flat;
        PersistLayout();
        RebuildRows();
    }

    void ToggleBranch(LibraryRow row)
    {
        if (Filtering) return;
        var key = row.Kind == RowType.Origin ? ConversationTree.Branch(row.Folder, row.Key) : row.Key;
        if (!Layout.Collapsed.Remove(key)) Layout.Collapsed.Add(key);
        PersistLayout();
        RebuildRows();
        var replacement = Threads.Items.OfType<LibraryRow>().FirstOrDefault(x => x.Key == row.Key && x.Folder == row.Folder);
        if (replacement != null)
        {
            Threads.SelectedItem = replacement;
            (Threads.ItemContainerGenerator.ContainerFromItem(replacement) as ListBoxItem)?.Focus();
        }
    }

    void ExpandAll(LibraryRow row, bool open)
    {
        var tree = vm.Tree;
        var keys = tree.Folders.Keys.Where(id => tree.Ancestors(id).Contains(row.Key)).ToHashSet();
        keys.UnionWith(tree.All.Where(t => keys.Contains(tree.Location(t)) && tree.Origin(t) != "").Select(tree.Branch).ToArray());
        if (open) Layout.Collapsed.ExceptWith(keys);
        else Layout.Collapsed.UnionWith(keys);
        PersistLayout();
        RebuildRows();
    }

    void TreeKeys(object sender, KeyEventArgs e)
    {
        if (Threads.SelectedItem is not LibraryRow row) return;
        switch (e.Key)
        {
            case Key.F2: Rename(row); break;
            case Key.Delete: Delete(row); break;
            case Key.Apps:
            case Key.F10 when Keyboard.Modifiers == ModifierKeys.Shift:
                ShowActions(row, Threads.ItemContainerGenerator.ContainerFromItem(row) as FrameworkElement ?? Threads); break;
            case Key.Space or Key.Enter when row.Item == null: ToggleBranch(row); break;
            case Key.Left when row.Item == null && row.Expanded: ToggleBranch(row); break;
            case Key.Right when row.Item == null && !row.Expanded: ToggleBranch(row); break;
            default: return;
        }
        e.Handled = true;
    }

    ListBoxItem? Container(RoutedEventArgs e) =>
        ItemsControl.ContainerFromElement(Threads, e.OriginalSource as DependencyObject) as ListBoxItem;

    void SuppressRightSelection(object sender, MouseButtonEventArgs e)
    {
        if (Container(e)?.DataContext is LibraryRow) e.Handled = true;
    }

    void RightClickRow(object sender, MouseButtonEventArgs e)
    {
        if (Container(e)?.DataContext is not LibraryRow row) return;
        ShowActions(row, Threads, true);
        e.Handled = true;
    }

    void RowActions(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: LibraryRow row } button) ShowActions(row, button);
        e.Handled = true;
    }

    Point dragStart;
    LibraryRow? pressed;
    LibraryRow? dragging;
    ListBoxItem? dropTarget;

    void BeginMove(object sender, MouseButtonEventArgs e)
    {
        pressed = null;
        var container = Container(e);
        if (container?.DataContext is not LibraryRow row) return;
        for (var child = e.OriginalSource as Visual; child != null && child != container; child = VisualTreeHelper.GetParent(child) as Visual)
            if (child is ButtonBase) return;
        dragStart = e.GetPosition(Threads);
        pressed = row;
    }

    void EndMove(object sender, MouseButtonEventArgs e)
    {
        if (pressed is { Item: null } row && ReferenceEquals(Container(e)?.DataContext, row)) ToggleBranch(row);
        pressed = null;
    }

    void DragRow(object sender, MouseEventArgs e)
    {
        if (pressed == null || e.LeftButton != MouseButtonState.Pressed || Layout.Flat) return;
        var delta = e.GetPosition(Threads) - dragStart;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        var row = pressed;
        pressed = null;
        if (row.Kind == RowType.Pinned || row.Key == ConversationTree.Inbox || vm.Tree.Members(row).Any(t => vm.SessionHasRunning(t.Group))) return;
        dragging = row;
        try { DragDrop.DoDragDrop(Threads, new DataObject("AgentRally.LibraryRow", row.Key), DragDropEffects.Move); }
        finally { dragging = null; Highlight(null); }
    }

    void Highlight(ListBoxItem? item)
    {
        if (dropTarget == item) return;
        dropTarget?.ClearValue(OpacityProperty);
        dropTarget = item;
        if (item != null) item.Opacity = 0.55;
    }

    bool CanMove(LibraryRow row, string id) => row.Kind == RowType.Folder
        ? id != ConversationTree.Inbox && !vm.Tree.Ancestors(id).Contains(row.Key) && vm.Tree.Folders[row.Key].Parent != id
        : row.Folder != id;

    void DragOverRow(object sender, DragEventArgs e)
    {
        var item = Container(e);
        bool valid = dragging != null && item?.DataContext is LibraryRow { Kind: RowType.Folder } dest && CanMove(dragging, dest.Key);
        Highlight(valid ? item : null);
        e.Effects = valid ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    void DropRow(object sender, DragEventArgs e)
    {
        if (dragging is { } row && Container(e)?.DataContext is LibraryRow { Kind: RowType.Folder } dest && CanMove(row, dest.Key))
            EditLayout(tree => tree.Move(row, dest.Key));
        e.Handled = true;
    }
}
