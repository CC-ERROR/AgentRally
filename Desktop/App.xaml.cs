using System.Security.Cryptography;
using System.Text;
using System.Threading;
using AgentRally.Core;
using System.Windows;

namespace Desktop;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : Application
{
    public static Version ReleaseVersion { get; } = typeof(App).Assembly.GetName().Version!;

    EventWaitHandle? restore;
    RegisteredWaitHandle? listener;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // Relaunching the same portable copy should reveal its hidden window.
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            $"{Environment.ProcessPath}\n{History.Root}".ToUpperInvariant())));
        restore = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\AgentRally-" + key, out var first);
        if (!first)
        {
            restore.Set();
            Shutdown();
            return;
        }
        var window = new MainWindow();
        MainWindow = window;
        window.Show();
        listener = ThreadPool.RegisterWaitForSingleObject(restore, (_, _) =>
            Dispatcher.InvokeAsync(window.RestoreWindow), null, Timeout.Infinite, false);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        listener?.Unregister(null);
        restore?.Dispose();
        base.OnExit(e);
    }
}

