using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using DexX.Core.Models;
using DexX.Core.State;
using DexX.Platform.Services;

namespace DexX.Desktop;

public partial class MainWindow : Window
{
    private readonly SharedAppController? _controller;
    private bool _isFullscreen;
    private WindowState _savedWindowState = WindowState.Normal;

    public MainWindow()
    {
        InitializeComponent();
    }

    public MainWindow(SharedAppController controller)
    {
        _controller = controller;
        InitializeComponent();

        PlatformBadgeText.Text = controller.DisplayInfo.Description;
        Width = Math.Max(920, _controller.Settings.Ui.WindowWidth);
        Height = Math.Max(600, _controller.Settings.Ui.WindowHeight);
        if (_controller.Settings.Ui.WindowMaximized)
        {
            WindowState = WindowState.Maximized;
        }

        DashboardPage.Initialize(_controller, () => NavStream.IsChecked = true, () => NavDiagnostics.IsChecked = true, () => NavSettings.IsChecked = true);
        DevicePage.Initialize(_controller);
        StreamPage.Initialize(_controller, ToggleFullscreen, () => NavControls.IsChecked = true);
        ControlsPage.Initialize(_controller, () => StreamPage.CurrentFrameBitmap);
        FilesPage.Initialize(_controller);
        DiagnosticsPage.Initialize(_controller);
        SettingsPage.Initialize(_controller);

        _controller.SessionManager.StateMachine.StateChanged += (_, _) => Dispatcher.UIThread.Post(UpdateStatusHeader);
        _controller.SessionManager.SelectedDeviceChanged += (_, _) => Dispatcher.UIThread.Post(UpdateStatusHeader);
        _controller.StatusToast += (_, msg) => Dispatcher.UIThread.Post(() => ShowToast(msg));
        _controller.RemoteClipboardReceived += (_, text) => Dispatcher.UIThread.Post(async () =>
        {
            try
            {
                if (Clipboard is not null)
                {
                    await Clipboard.SetTextAsync(text);
                    ShowToast("Received clipboard text from Android phone.");
                }
            }
            catch (Exception ex)
            {
                _controller.Logger.Log(LogSeverity.Warning, "Clipboard", "Failed to write PC clipboard.", exception: ex);
            }
        });

        KeyDown += MainWindow_KeyDown;
        UpdateStatusHeader();

        if (!string.IsNullOrWhiteSpace(_controller.StartupNotice))
        {
            ShowToast(_controller.StartupNotice);
        }
    }

    public void PrepareShutdown()
    {
        _controller?.InputEngine.ReleaseAllActiveInputs();
        StreamPage.Cleanup();
    }

    private void Nav_Checked(object? sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton rb || rb.IsChecked != true || DashboardPage is null)
        {
            return;
        }

        DashboardPage.IsVisible = false;
        DevicePage.IsVisible = false;
        StreamPage.IsVisible = false;
        ControlsPage.IsVisible = false;
        FilesPage.IsVisible = false;
        DiagnosticsPage.IsVisible = false;
        SettingsPage.IsVisible = false;

        if (rb != NavStream)
        {
            _controller?.InputEngine.ReleaseAllActiveInputs();
        }

        if (rb == NavDashboard) DashboardPage.IsVisible = true;
        else if (rb == NavDevice) DevicePage.IsVisible = true;
        else if (rb == NavStream)
        {
            StreamPage.IsVisible = true;
            StreamPage.FocusStreamSurface();
        }
        else if (rb == NavControls)
        {
            ControlsPage.IsVisible = true;
            ControlsPage.RefreshPreviewIfNeeded();
        }
        else if (rb == NavFiles) FilesPage.IsVisible = true;
        else if (rb == NavDiagnostics)
        {
            DiagnosticsPage.IsVisible = true;
            DiagnosticsPage.RefreshSnapshot();
        }
        else if (rb == NavSettings)
        {
            SettingsPage.IsVisible = true;
            SettingsPage.LoadFromSettings();
        }
    }

    private void UpdateStatusHeader()
    {
        if (_controller is null) return;
        var state = _controller.SessionManager.StateMachine.Current;
        var device = _controller.SessionManager.SelectedDevice;

        StatusStateText.Text = state switch
        {
            ConnectionState.AdbUnavailable => "ADB Unavailable",
            ConnectionState.NoDevice => "No Device",
            ConnectionState.DeviceUnauthorized => "Unauthorized",
            ConnectionState.DeviceOffline => "Device Offline",
            ConnectionState.DeviceReady => "Device Ready",
            ConnectionState.Connecting => "Connecting...",
            ConnectionState.Connected => "Connected",
            ConnectionState.Streaming => "Streaming Live",
            ConnectionState.Recovering => "Recovering...",
            ConnectionState.Disconnecting => "Disconnecting...",
            ConnectionState.Error => "Error",
            _ => state.ToString()
        };

        var dotKey = state switch
        {
            ConnectionState.Streaming or ConnectionState.Connected => "SuccessBrush",
            ConnectionState.DeviceReady or ConnectionState.Connecting => "AccentBrush",
            ConnectionState.DeviceUnauthorized or ConnectionState.DeviceOffline or ConnectionState.Recovering => "WarningBrush",
            ConnectionState.AdbUnavailable or ConnectionState.Error => "DangerBrush",
            _ => "TextSecondaryBrush"
        };
        if (this.TryFindResource(dotKey, ActualThemeVariant, out var res) && res is IBrush brush)
        {
            StatusDot.Fill = brush;
        }

        StatusDeviceText.Text = device is null ? string.Empty : $"{device.DisplayName} ({device.ShortMaskedSerial})";
        TopConnectButton.IsEnabled = state == ConnectionState.DeviceReady;
        TopDisconnectButton.IsEnabled = state is ConnectionState.Connecting or ConnectionState.Connected or ConnectionState.Streaming or ConnectionState.Recovering;
    }

    private async void TopRefresh_Click(object? sender, RoutedEventArgs e)
    {
        if (_controller is null) return;
        TopRefreshButton.IsEnabled = false;
        try
        {
            await _controller.SessionManager.RefreshDevicesAsync();
            ShowToast("Refreshed ADB device list.");
        }
        finally
        {
            TopRefreshButton.IsEnabled = true;
        }
    }

    private async void TopConnect_Click(object? sender, RoutedEventArgs e)
    {
        if (_controller is null) return;
        try
        {
            await _controller.ConnectAndStartStreamAsync();
            NavStream.IsChecked = true;
        }
        catch (Exception ex)
        {
            ShowToast(ex.Message);
            await Views.UiDialogs.ShowMessageAsync(this, "Could Not Start Stream", ex.Message);
        }
    }

    private async void TopDisconnect_Click(object? sender, RoutedEventArgs e)
    {
        if (_controller is null) return;
        await _controller.DisconnectSessionAsync();
    }

    private void MainWindow_KeyDown(object? sender, KeyEventArgs e)
    {
        if (_controller is null) return;
        var ctrl = (e.KeyModifiers & KeyModifiers.Control) != 0;
        var alt = (e.KeyModifiers & KeyModifiers.Alt) != 0;

        if (e.Key == Key.R && ctrl && alt)
        {
            _controller.InputEngine.ReleaseAllActiveInputs();
            ShowToast("Released all active keyboard/mouse inputs (Ctrl+Alt+R).");
            e.Handled = true;
            return;
        }

        if (e.Key == Key.F11)
        {
            ToggleFullscreen();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.E && ctrl && StreamPage.IsVisible)
        {
            StreamPage.TogglePlayEditMode();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape && _isFullscreen)
        {
            ToggleFullscreen();
            e.Handled = true;
        }
    }

    private void ToggleFullscreen()
    {
        if (!_isFullscreen)
        {
            _savedWindowState = WindowState;
            SidebarBorder.IsVisible = false;
            TopBarBorder.IsVisible = false;
            RootGrid.ColumnDefinitions[0].Width = new GridLength(0);
            RootGrid.RowDefinitions[0].Height = new GridLength(0);
            WindowState = WindowState.FullScreen;
            _isFullscreen = true;
        }
        else
        {
            SidebarBorder.IsVisible = true;
            TopBarBorder.IsVisible = true;
            RootGrid.ColumnDefinitions[0].Width = new GridLength(216);
            RootGrid.RowDefinitions[0].Height = new GridLength(54);
            WindowState = _savedWindowState;
            _isFullscreen = false;
        }
    }

    private void Window_Deactivated(object? sender, EventArgs e)
    {
        _controller?.InputEngine.ReleaseAllActiveInputs();
    }

    private void Window_Closing(object? sender, WindowClosingEventArgs e)
    {
        PrepareShutdown();
        if (_controller is null) return;
        if (!_isFullscreen)
        {
            _controller.Settings.Ui.WindowMaximized = WindowState == WindowState.Maximized;
            if (WindowState == WindowState.Normal)
            {
                _controller.Settings.Ui.WindowWidth = Width;
                _controller.Settings.Ui.WindowHeight = Height;
            }
        }

        _controller.SaveSettings();
    }

    private void ShowToast(string message)
    {
        ToastText.Text = message;
        ToastBanner.IsVisible = true;
    }

    private void DismissToast_Click(object? sender, RoutedEventArgs e) => ToastBanner.IsVisible = false;

    private async void ShowShortcuts_Click(object? sender, RoutedEventArgs e)
    {
        await Views.UiDialogs.ShowMessageAsync(this,
            "DEX-X Keyboard Shortcuts",
            "Ctrl + Alt + R   Release input capture & unstick all keys/touches\n" +
            "F11              Toggle fullscreen stream view\n" +
            "Esc              Exit fullscreen\n" +
            "Ctrl + E         Toggle Play / Edit controls mode on Stream screen\n\n" +
            $"Display session: {_controller?.DisplayInfo.Description ?? "Design preview"}");
    }
}
