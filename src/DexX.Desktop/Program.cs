using Avalonia;

namespace DexX.Desktop;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp()
    {
        var builder = AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

        // Allow explicit XWayland fallback on Linux via AVALONIA_USE_X11=1
        if (OperatingSystem.IsLinux() && string.Equals(Environment.GetEnvironmentVariable("AVALONIA_USE_X11"), "1", StringComparison.Ordinal))
        {
            builder = builder.With(new X11PlatformOptions { EnableIme = true });
        }

        return builder;
    }
}
