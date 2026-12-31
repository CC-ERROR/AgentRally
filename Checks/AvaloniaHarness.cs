using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;

static class AvaloniaHarness
{
    static bool initialized;

    public static void EnsureInitialized()
    {
        if (initialized) return;
        AppBuilder.Configure<Desktop.App>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = true })
            .WithInterFont()
            .SetupWithoutStarting();
        initialized = true;
    }

    public static void Flush(Window? win = null)
    {
        Dispatcher.UIThread.RunJobs();
        if (win != null)
        {
            win.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
        }
    }

    public static void WaitFor(Window win, Task task)
    {
        var deadline = Environment.TickCount64 + 10000;
        while (!task.IsCompleted)
        {
            if (Environment.TickCount64 > deadline) throw new TimeoutException("UI task did not finish.");
            Flush(win);
            Thread.Sleep(5);
        }
        task.GetAwaiter().GetResult();
        Flush(win);
    }

    public static void Click(Button button)
    {
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    public static void ClickMenu(MenuItem item)
    {
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    }

    public static IEnumerable<T> FindAll<T>(object root) where T : class
    {
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        IEnumerable<T> Walk(object node)
        {
            if (!visited.Add(node)) yield break;
            if (node is T hit) yield return hit;

            if (node is Visual v)
            {
                foreach (var child in v.GetVisualChildren())
                    foreach (var found in Walk(child)) yield return found;
            }
            if (node is ILogical l)
            {
                foreach (var child in l.GetLogicalChildren())
                    foreach (var found in Walk(child)) yield return found;
            }
        }
        return Walk(root);
    }
}
