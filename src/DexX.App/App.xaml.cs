using System.Windows;
using DexX.App.Services;
using DexX.Core.Models;

namespace DexX.App;

public partial class App : Application
{
    public AppController Controller { get; private set; } = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
        DispatcherUnhandledException += OnDispatcherUnhandledException;

        Controller = new AppController();
        Controller.ApplyTheme(Controller.Settings.Ui.Theme);

        var mainWindow = new MainWindow(Controller);
        MainWindow = mainWindow;
        mainWindow.Show();

        if (!string.IsNullOrEmpty(Controller.StartupNotice))
        {
            MessageBox.Show(mainWindow, Controller.StartupNotice, "DEX-X Settings Notice",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }

        Controller.StartBackgroundDevicePolling();
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        Controller?.Dispose();
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Controller?.Dispose();
        base.OnExit(e);
    }

    private void OnDispatcherUnhandledException(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
    {
        Controller?.Logger.Log(LogSeverity.Critical, "App", "Unhandled UI exception.", exception: e.Exception);
        MessageBox.Show(
            $"DEX-X encountered an unexpected error:\n\n{e.Exception.Message}\n\nDetails were written to the Diagnostics log.",
            "DEX-X Error",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }

    private void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
        {
            Controller?.Logger.Log(LogSeverity.Critical, "App", "Fatal unhandled exception.", exception: ex);
        }

        Controller?.Dispose();
    }
}
