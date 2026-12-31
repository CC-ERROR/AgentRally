using Avalonia;

namespace Desktop;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        using var instanceGuard = SingleInstanceGuard.Acquire(App.NotifyActivate);
        if (!instanceGuard.IsPrimary) return;

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
