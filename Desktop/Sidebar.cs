using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Desktop;

public partial class MainWindow
{
    LibraryLayout Layout => vm.Tree.Layout;
    bool Filtering => vm.FilterCount != 0 || !string.IsNullOrWhiteSpace(vm.Query);

    Point dragStart;
    LibraryRow? pressed;
    LibraryRow? dragging;
    ListBoxItem? dropTarget;

    void AttachSidebarHandlers()
    {
        Threads.AddHandler(InputElement.PointerPressedEvent, OnThreadsPointerPressed, RoutingStrategies.Tunnel);
        Threads.AddHandler(InputElement.PointerMovedEvent, OnThreadsPointerMoved, RoutingStrategies.Tunnel);
        Threads.AddHandler(InputElement.PointerReleasedEvent, OnThreadsPointerReleased, RoutingStrategies.Tunnel);
        Threads.AddHandler(InputElement.KeyDownEvent, OnTreeKeyDown, RoutingStrategies.Tunnel);
        Threads.AddHandler(DragDrop.DragOverEvent, OnDragOverRow);
        Threads.AddHandler(DragDrop.DropEvent, OnDropRow);
    }

    void RebuildRows()
    {
        ListGlyph.IsVisible = !Layout.Flat;
        FolderGlyph.IsVisible = Layout.Flat;
        ToolTip.SetTip(SwitchView, Layout.Flat ? L("分组视图", "Grouped view") : L("列表视图", "List view"));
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
            renderedSession = null;
            Reload(true);
        }
        catch (Exception ex) { Reload(true); Status.Text = ex.Message; }
    }

    void ResizeSidebar(object? sender, VectorEventArgs e)
    {
        Layout.Width = RootGrid.ColumnDefinitions[0].ActualWidth;
        PersistLayout();
    }

    void ToggleView(object? sender, RoutedEventArgs e)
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
        var replacement = Threads.ItemsSource?.OfType<LibraryRow>().FirstOrDefault(x => x.Key == row.Key && x.Folder == row.Folder);
        if (replacement != null)
        {
            Threads.SelectedItem = replacement;
            if (Threads.ContainerFromItem(replacement) is Control container) container.Focus();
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

    void OnTreeKeyDown(object? sender, KeyEventArgs e)
    {
        if (Threads.SelectedItem is not LibraryRow row) return;
        switch (e.Key)
        {
            case Key.F2: _ = RenameAsync(row); break;
            case Key.Delete: _ = DeleteAsync(row); break;
            case Key.Apps:
            case Key.F10 when e.KeyModifiers == KeyModifiers.Shift:
                ShowActions(row, Threads.ContainerFromItem(row) as Control ?? Threads); break;
            case Key.Space or Key.Enter when row.Item == null: ToggleBranch(row); break;
            case Key.Left when row.Item == null && row.Expanded: ToggleBranch(row); break;
            case Key.Right when row.Item == null && !row.Expanded: ToggleBranch(row); break;
            default: return;
        }
        e.Handled = true;
    }

    static ListBoxItem? FindRowContainer(object? source) =>
        (source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true);

    static bool IsInsideButton(object? source, Visual stop)
    {
        for (var v = source as Visual; v != null && v != stop; v = v.GetVisualParent())
            if (v is Button) return true;
        return false;
    }

    void OnThreadsPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        pressed = null;
        var container = FindRowContainer(e.Source);
        if (container?.DataContext is not LibraryRow row) return;
        var props = e.GetCurrentPoint(Threads).Properties;
        if (props.IsRightButtonPressed)
        {
            e.Handled = true;
            ShowActions(row, container);
            return;
        }
        if (!props.IsLeftButtonPressed || IsInsideButton(e.Source, container)) return;
        dragStart = e.GetPosition(Threads);
        pressed = row;
    }

    void OnThreadsPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (pressed is { Item: null } row && ReferenceEquals(FindRowContainer(e.Source)?.DataContext, row))
            ToggleBranch(row);
        pressed = null;
    }

    async void OnThreadsPointerMoved(object? sender, PointerEventArgs e)
    {
        if (pressed == null || Layout.Flat || !e.GetCurrentPoint(Threads).Properties.IsLeftButtonPressed) return;
        var delta = e.GetPosition(Threads) - dragStart;
        if (Math.Abs(delta.X) < 6 && Math.Abs(delta.Y) < 6) return;
        var row = pressed;
        pressed = null;
        if (row.Kind == RowType.Pinned || row.Key == ConversationTree.Inbox ||
            vm.Tree.Members(row).Any(t => vm.SessionHasRunning(t.Group))) return;
        dragging = row;
        try
        {
            var data = new DataTransfer();
            data.Add(DataTransferItem.CreateText(row.Key));
            await DragDrop.DoDragDropAsync(e, data, DragDropEffects.Move);
        }
        finally
        {
            dragging = null;
            HighlightDrop(null);
        }
    }

    void RowActions(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: LibraryRow row } button) ShowActions(row, button);
        e.Handled = true;
    }

    void HighlightDrop(ListBoxItem? item)
    {
        if (dropTarget == item) return;
        if (dropTarget != null) dropTarget.Opacity = 1.0;
        dropTarget = item;
        if (item != null) item.Opacity = 0.55;
    }

    bool CanMove(LibraryRow row, string id) => row.Kind == RowType.Folder
        ? id != ConversationTree.Inbox && !vm.Tree.Ancestors(id).Contains(row.Key) && vm.Tree.Folders[row.Key].Parent != id
        : row.Folder != id;

    void OnDragOverRow(object? sender, DragEventArgs e)
    {
        var item = FindRowContainer(e.Source);
        bool valid = dragging != null && item?.DataContext is LibraryRow { Kind: RowType.Folder } dest && CanMove(dragging, dest.Key);
        HighlightDrop(valid ? item : null);
        e.DragEffects = valid ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    void OnDropRow(object? sender, DragEventArgs e)
    {
        if (dragging is { } row && FindRowContainer(e.Source)?.DataContext is LibraryRow { Kind: RowType.Folder } dest && CanMove(row, dest.Key))
            EditLayout(tree => tree.Move(row, dest.Key));
        HighlightDrop(null);
        e.Handled = true;
    }
}
