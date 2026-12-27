using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Forms = System.Windows.Forms;

namespace Desktop;

public partial class MainWindow
{
    const int SwRestore = 9;

    [DllImport("user32.dll")]
    static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    static extern bool SetForegroundWindow(IntPtr hWnd);

    WindowState restoreState = WindowState.Normal;

    internal void EnableTray()
    {
        using var resource = Application.GetResourceStream(new Uri("pack://application:,,,/AgentRally;component/app.ico")).Stream;
        var icon = new System.Drawing.Icon(resource, Forms.SystemInformation.SmallIconSize);
        var menu = new Forms.ContextMenuStrip();
        var open = menu.Items.Add("AgentRally", null, (_, _) => RestoreWindow());
        menu.Items.Add(new Forms.ToolStripSeparator());
        var exit = menu.Items.Add("Exit", null, (_, _) => Application.Current.Shutdown());
        menu.Opening += (_, _) =>
        {
            open.Text = L("打开 AgentRally", "Open AgentRally");
            exit.Text = L("退出", "Exit");
        };
        var tray = new Forms.NotifyIcon { Text = "AgentRally", Icon = icon, ContextMenuStrip = menu, Visible = true };
        tray.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) RestoreWindow();
        };
        StateChanged += (_, _) =>
        {
            if (WindowState != WindowState.Minimized) restoreState = WindowState;
            else if (current.MinimizeToTray) HideToTray();
        };
        Closing += (_, e) =>
        {
            // Explicit Application.Shutdown also raises Closing, but cannot be cancelled.
            if (!current.CloseToTray || !IsVisible) return;
            e.Cancel = true;
            Dispatcher.InvokeAsync(() => { if (IsVisible) HideToTray(); });
        };
        Closed += (_, _) =>
        {
            tray.Dispose();
            menu.Dispose();
            icon.Dispose();
        };
    }

    void HideToTray()
    {
        timer.Stop();
        Hide();
    }

    internal void RestoreWindow()
    {
        if (!IsVisible)
        {
            Show();
            if (Options.Visibility != Visibility.Visible)
            {
                Configure();
                Reload(false);
            }
        }
        var hwnd = new WindowInteropHelper(this).Handle;
        if (WindowState == WindowState.Minimized)
        {
            if (hwnd != IntPtr.Zero && restoreState == WindowState.Normal) ShowWindow(hwnd, SwRestore);
            WindowState = restoreState;
        }
        if (hwnd != IntPtr.Zero) SetForegroundWindow(hwnd);
        bool wasTopmost = Topmost;
        Topmost = true;
        Topmost = wasTopmost;
        Activate();
        Focus();
    }
}
