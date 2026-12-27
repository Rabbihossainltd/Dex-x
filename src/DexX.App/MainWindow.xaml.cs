using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DexX.App.Services;
using DexX.Core.Models;
using DexX.Core.State;

namespace DexX.App;

public partial class MainWindow : Window
{
    private readonly AppController _controller;
    private bool _isFullscreen;
    private WindowStyle _savedWindowStyle;
    private WindowState _savedWindowState;
    private ResizeMode _savedResizeMode;

    public MainWindow(AppController controller)
    {
        _controller = controller;
        InitializeComponent();

        // Restore safe UI geometry (FR-007)
        Width = _controller.Settings.Ui.WindowWidth;
        Height = _controller.Settings.Ui.WindowHeight;
        if (_controller.Settings.Ui.WindowMaximized)
        {
            WindowState = WindowState.Maximized;
        }

        // Wire views
        DashboardPage.Initialize(_controller, NavigateToStream, NavigateToDiagnostics, NavigateToSettings);
        DevicePage.Initialize(_controller);
        StreamPage.Initialize(_controller, ToggleFullscreen, NavigateToControls);
        ControlsPage.Initialize(_controller, () => StreamPage.CurrentFrameBitmap);
        FilesPage.Initialize(_controller);
        DiagnosticsPage.Initialize(_controller);
        SettingsPage.Initialize(_controller);

        _controller.SessionManager.StateMachine.StateChanged += (_, _) => Dispatcher.Invoke(UpdateStatusHeader);
        _controller.SessionManager.SelectedDeviceChanged += (_, _) => Dispatcher.Invoke(UpdateStatusHeader);
        _controller.StatusToast += (_, msg) => Dispatcher.Invoke(() => ShowToast(msg));
        _controller.RemoteClipboardReceived += (_, text) => Dispatcher.Invoke(() =>
        {
            try
            {
                Clipboard.SetText(text);
                ShowToast("Received clipboard text from Android phone.");
            }
            catch (Exception ex)
            {
                _controller.Logger.Log(LogSeverity.Warning, "Clipboard", "Failed to write PC clipboard.", exception: ex);
            }
        });

        UpdateStatusHeader();
    }

    private void NavigateToStream() => NavStream.IsChecked = true;
    private void NavigateToControls() => NavControls.IsChecked = true;
    private void NavigateToDiagnostics() => NavDiagnostics.IsChecked = true;
    private void NavigateToSettings() => NavSettings.IsChecked = true;

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (DashboardPage is null) return;

        DashboardPage.Visibility = Visibility.Collapsed;
        DevicePage.Visibility = Visibility.Collapsed;
        StreamPage.Visibility = Visibility.Collapsed;
        ControlsPage.Visibility = Visibility.Collapsed;
        FilesPage.Visibility = Visibility.Collapsed;
        DiagnosticsPage.Visibility = Visibility.Collapsed;
        SettingsPage.Visibility = Visibility.Collapsed;

        // Release any held game keys when navigating away from Stream view (FR-065).
        if (sender != NavStream)
        {
            _controller.InputEngine.ReleaseAllActiveInputs();
        }

        if (sender == NavDashboard) DashboardPage.Visibility = Visibility.Visible;
        else if (sender == NavDevice) DevicePage.Visibility = Visibility.Visible;
        else if (sender == NavStream)
        {
            StreamPage.Visibility = Visibility.Visible;
            StreamPage.FocusStreamSurface();
        }
        else if (sender == NavControls)
        {
            ControlsPage.Visibility = Visibility.Visible;
            ControlsPage.RefreshPreviewIfNeeded();
        }
        else if (sender == NavFiles) FilesPage.Visibility = Visibility.Visible;
        else if (sender == NavDiagnostics)
        {
            DiagnosticsPage.Visibility = Visibility.Visible;
            DiagnosticsPage.RefreshSnapshot();
        }
        else if (sender == NavSettings)
        {
            SettingsPage.Visibility = Visibility.Visible;
            SettingsPage.LoadFromSettings();
        }
    }

    private void UpdateStatusHeader()
    {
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
            ConnectionState.Streaming or ConnectionState.Connected or ConnectionState.DeviceReady => "SuccessBrush",
            ConnectionState.DeviceUnauthorized or ConnectionState.DeviceOffline or ConnectionState.Recovering or ConnectionState.Connecting => "WarningBrush",
            ConnectionState.AdbUnavailable or ConnectionState.Error => "DangerBrush",
            _ => "TextMutedBrush"
        };
        StatusDot.Fill = (Brush)FindResource(dotKey);

        HeaderDeviceText.Text = device is null
            ? "No Android phone detected"
            : $"{device.DisplayName} · Android {device.AndroidVersion ?? "?"}";

        var busy = _controller.SessionManager.StateMachine.IsBusyTransition;
        var active = _controller.SessionManager.StateMachine.IsSessionActive;

        TopRefreshButton.IsEnabled = !busy;
        TopConnectButton.IsEnabled = !busy && state == ConnectionState.DeviceReady;
        TopConnectButton.Visibility = active ? Visibility.Collapsed : Visibility.Visible;
        TopDisconnectButton.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        TopDisconnectButton.IsEnabled = !busy;
    }

    private async void TopRefresh_Click(object sender, RoutedEventArgs e)
    {
        await _controller.SessionManager.RefreshDevicesAsync();
    }

    private async void TopConnect_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await _controller.ConnectAndStartStreamAsync();
            NavigateToStream();
        }
        catch (DexXException ex)
        {
            MessageBox.Show(this,
                $"{ex.Message}\n\nHow to fix:\n{ex.Guidance.RecoverySteps}",
                ex.Guidance.Title,
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Connection Failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void TopDisconnect_Click(object sender, RoutedEventArgs e)
    {
        await _controller.DisconnectSessionAsync("Disconnected by user.");
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        // Global escape/release shortcut that can never be swallowed by a game (FR-066).
        if (e.Key == Key.R &&
            (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control &&
            (Keyboard.Modifiers & ModifierKeys.Alt) == ModifierKeys.Alt)
        {
            _controller.InputEngine.ReleaseAllActiveInputs();
            ShowToast("Input capture released. All held keys and touches were reset.");
            e.Handled = true;
            return;
        }

        if (e.Key == Key.F11)
        {
            ToggleFullscreen();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.E && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control && StreamPage.Visibility == Visibility.Visible)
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

    public void ToggleFullscreen()
    {
        if (!_isFullscreen)
        {
            _savedWindowStyle = WindowStyle;
            _savedWindowState = WindowState;
            _savedResizeMode = ResizeMode;

            SidebarBorder.Visibility = Visibility.Collapsed;
            SidebarColumn.Width = new GridLength(0);
            TopBarBorder.Visibility = Visibility.Collapsed;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
            _isFullscreen = true;
        }
        else
        {
            SidebarBorder.Visibility = Visibility.Visible;
            SidebarColumn.Width = new GridLength(216);
            TopBarBorder.Visibility = Visibility.Visible;
            WindowStyle = _savedWindowStyle;
            ResizeMode = _savedResizeMode;
            WindowState = _savedWindowState;
            _isFullscreen = false;
        }
    }

    private void Window_Deactivated(object sender, EventArgs e)
    {
        // Release stuck keys immediately when switching to another Windows app (FR-065).
        _controller.InputEngine.ReleaseAllActiveInputs();
    }

    private void Window_Closing(object sender, CancelEventArgs e)
    {
        _controller.InputEngine.ReleaseAllActiveInputs();
        StreamPage.Cleanup();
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
        ToastBanner.Visibility = Visibility.Visible;
    }

    private void DismissToast_Click(object sender, RoutedEventArgs e)
    {
        ToastBanner.Visibility = Visibility.Collapsed;
    }

    private void ShowShortcuts_Click(object sender, RoutedEventArgs e)
    {
        MessageBox.Show(this,
            "Keyboard Shortcuts:\n\n" +
            "Ctrl + Alt + R   Release input capture & unstick all keys/touches\n" +
            "F11              Toggle fullscreen stream view\n" +
            "Esc              Exit fullscreen\n" +
            "Ctrl + E         Toggle Play / Edit controls mode on Stream screen\n",
            "DEX-X Keyboard Shortcuts",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }
}
