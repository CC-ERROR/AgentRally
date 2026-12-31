using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;

namespace Desktop;

public partial class App : Application
{
    public static Version ReleaseVersion { get; } = typeof(App).Assembly.GetName().Version ?? new Version(0, 9, 0);

    MainWindow? mainWindow;

    public static void NotifyActivate()
    {
        if (Current is not App app) return;
        Dispatcher.UIThread.Post(() => app.mainWindow?.RestoreWindow());
    }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;

            mainWindow = new MainWindow();
            desktop.MainWindow = mainWindow;
            desktop.ShutdownRequested += (_, _) => mainWindow.PrepareShutdown();
            desktop.Exit += (_, _) => mainWindow?.CleanupTray();

            if (TryGetFeature(typeof(IActivatableLifetime)) is IActivatableLifetime activatable)
            {
                activatable.Activated += (_, args) =>
                {
                    if (args.Kind == ActivationKind.Reopen)
                        Dispatcher.UIThread.Post(() => mainWindow?.RestoreWindow());
                };
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    public static void RequestShutdown()
    {
        if (Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            if (desktop.MainWindow is MainWindow mw) mw.PrepareShutdown();
            desktop.Shutdown();
        }
    }
}
