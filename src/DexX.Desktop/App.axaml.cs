using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using Avalonia.Threading;
using DexX.Core.Interfaces;
using DexX.Core.Models;
using DexX.Platform.Services;
#if DEXX_WINDOWS_AUDIO
using DexX.App.Audio;
#endif

namespace DexX.Desktop;

public partial class App : Application
{
    public SharedAppController? Controller { get; private set; }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
#if DEXX_WINDOWS_AUDIO
            Controller = new SharedAppController(windowsAudioSinkFactory: logger => new NAudioAudioSink(logger));
#else
            Controller = new SharedAppController();
#endif
            ApplyTheme(Controller.Settings.Ui.Theme);
            Controller.ThemeRequested += (_, theme) => Dispatcher.UIThread.Post(() => ApplyTheme(theme));

            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            {
                if (e.ExceptionObject is Exception ex)
                {
                    Controller?.Logger.Log(LogSeverity.Critical, "App", "Unhandled AppDomain exception.", exception: ex);
                }
            };

            TaskScheduler.UnobservedTaskException += (_, e) =>
            {
                Controller?.Logger.Log(LogSeverity.Error, "App", "Unobserved task exception.", exception: e.Exception);
                e.SetObserved();
            };

            var mainWindow = new MainWindow(Controller);
            desktop.MainWindow = mainWindow;
            desktop.ShutdownRequested += (_, _) =>
            {
                mainWindow.PrepareShutdown();
                Controller?.Dispose();
            };

            Controller.StartBackgroundDevicePolling();
        }

        base.OnFrameworkInitializationCompleted();
    }

    public void ApplyTheme(string? themeName)
    {
        RequestedThemeVariant = string.Equals(themeName, "Dark", StringComparison.OrdinalIgnoreCase)
            ? ThemeVariant.Dark
            : ThemeVariant.Light;
    }
}
