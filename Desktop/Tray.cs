using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using System.Runtime.InteropServices;
using System.Diagnostics;

namespace Desktop;

public partial class MainWindow
{
    TrayIcon? trayIcon;
    NativeMenuItem? trayOpenItem;
    NativeMenuItem? trayExitItem;
    WindowState restoreState = WindowState.Normal;
    bool shuttingDown;

    internal bool TraySupported { get; private set; } = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();

    // Desktop names don't guarantee a running tray. A session may have a
    // StatusNotifierWatcher without a registered host, or no D-Bus at all.
    static async Task<bool> HasLinuxTrayAsync()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/usr/bin/gdbus")) return false;
        try
        {
            using var probe = Process.Start(new ProcessStartInfo("/usr/bin/gdbus")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                ArgumentList =
                {
                    "call", "--session", "--timeout", "1", "--dest", "org.kde.StatusNotifierWatcher",
                    "--object-path", "/StatusNotifierWatcher", "--method", "org.freedesktop.DBus.Properties.Get",
                    "org.kde.StatusNotifierWatcher", "IsStatusNotifierHostRegistered"
                }
            });
            if (probe == null) return false;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            try
            {
                var result = await probe.StandardOutput.ReadToEndAsync(timeout.Token);
                await probe.WaitForExitAsync(timeout.Token);
                return probe.ExitCode == 0 && result.Contains("<true>", StringComparison.Ordinal);
            }
            finally { if (!probe.HasExited) probe.Kill(); }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    internal void PrepareShutdown() => shuttingDown = true;

    internal async void EnableTray()
    {
        if (OperatingSystem.IsLinux()) TraySupported = await HasLinuxTrayAsync();
        if (!TraySupported || shuttingDown) return;
        try
        {
            var menu = new NativeMenu();
            trayOpenItem = new NativeMenuItem("AgentRally");
            trayOpenItem.Click += (_, _) => RestoreWindow();
            trayExitItem = new NativeMenuItem("Exit");
            trayExitItem.Click += (_, _) => App.RequestShutdown();
            menu.Items.Add(trayOpenItem);
            menu.Items.Add(new NativeMenuItemSeparator());
            menu.Items.Add(trayExitItem);
            menu.Opening += (_, _) => UpdateTrayLabels();

            trayIcon = new TrayIcon
            {
                Icon = UiIcons.AppWindowIcon(),
                ToolTipText = "AgentRally",
                Menu = menu,
                IsVisible = true
            };
            trayIcon.Clicked += (_, _) => RestoreWindow();

            var icons = TrayIcon.GetIcons(Application.Current!) ?? new TrayIcons();
            icons.Add(trayIcon);
            TrayIcon.SetIcons(Application.Current!, icons);
            UpdateTrayLabels();

            PropertyChanged += (_, args) =>
            {
                if (args.Property != WindowStateProperty) return;
                if (WindowState != WindowState.Minimized) { trayRequest++; restoreState = WindowState; }
                else if (current.MinimizeToTray && TraySupported) HideToTray();
            };
            Closing += (_, e) =>
            {
                if (shuttingDown || !current.CloseToTray || !TraySupported || !IsVisible) return;
                e.Cancel = true;
                Dispatcher.UIThread.Post(() => { if (IsVisible && !shuttingDown) HideToTray(); });
            };
        }
        catch
        {
            TraySupported = false;
            DisposeTrayIcon();
        }
    }

    void UpdateTrayLabels()
    {
        if (trayOpenItem != null) trayOpenItem.Header = L("打开 AgentRally", "Open AgentRally");
        if (trayExitItem != null) trayExitItem.Header = L("退出", "Exit");
    }

    int trayRequest;

    async void HideToTray()
    {
        var request = ++trayRequest;
        if (OperatingSystem.IsLinux())
        {
            var available = await HasLinuxTrayAsync();
            if (request != trayRequest || shuttingDown || !IsVisible) return;
            if (!available)
            {
                TraySupported = false;
                WindowState = WindowState.Minimized;
                return;
            }
        }
        timer.Stop();
        Hide();
    }

    internal void CleanupTray()
    {
        shuttingDown = true;
        trayRequest++;
        DisposeTrayIcon();
    }

    void DisposeTrayIcon()
    {
        if (trayIcon == null) return;
        try
        {
            trayIcon.IsVisible = false;
            var icons = Application.Current != null ? TrayIcon.GetIcons(Application.Current) : null;
            icons?.Remove(trayIcon);
            trayIcon.Dispose();
        }
        catch { }
        trayIcon = null;
    }

    [DllImport("user32.dll")]
    static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    const int SwRestore = 9;

    internal void RestoreWindow()
    {
        trayRequest++;
        if (!IsVisible)
        {
            Show();
            if (!Options.IsVisible)
            {
                Configure();
                Reload(false);
            }
        }
        var hwnd = OperatingSystem.IsWindows() ? TryGetPlatformHandle()?.Handle ?? IntPtr.Zero : IntPtr.Zero;
        if (WindowState == WindowState.Minimized)
        {
            var target = restoreState == WindowState.Minimized ? WindowState.Normal : restoreState;
            if (hwnd != IntPtr.Zero && target == WindowState.Normal) ShowWindow(hwnd, SwRestore);
            WindowState = target;
        }
        if (hwnd != IntPtr.Zero) SetForegroundWindow(hwnd);
        if (OperatingSystem.IsWindows())
        {
            bool wasTopmost = Topmost;
            Topmost = true;
            Topmost = wasTopmost;
        }
        Activate();
    }
}
