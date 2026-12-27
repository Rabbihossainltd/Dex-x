using System.Windows;
using System.Windows.Controls;
using DexX.App.Services;
using DexX.Core.Models;
using DexX.Core.State;
using DexX.Device.Discovery;

namespace DexX.App.Views;

public partial class DashboardView : UserControl
{
    private AppController? _controller;
    private Action? _goStream;
    private Action? _goDiagnostics;
    private Action? _goSettings;
    private bool _suppressSelection;

    public DashboardView()
    {
        InitializeComponent();
    }

    public void Initialize(AppController controller, Action goStream, Action goDiagnostics, Action goSettings)
    {
        _controller = controller;
        _goStream = goStream;
        _goDiagnostics = goDiagnostics;
        _goSettings = goSettings;

        controller.SessionManager.StateMachine.StateChanged += (_, _) => Dispatcher.Invoke(RefreshUi);
        controller.SessionManager.DevicesChanged += (_, _) => Dispatcher.Invoke(RefreshDeviceList);
        controller.SessionManager.SelectedDeviceChanged += (_, _) => Dispatcher.Invoke(RefreshUi);
        RefreshDeviceList();
        RefreshUi();
    }

    private void RefreshDeviceList()
    {
        if (_controller is null) return;
        _suppressSelection = true;
        try
        {
            var devices = _controller.SessionManager.DiscoveredDevices;
            DeviceSelectorCombo.Items.Clear();
            foreach (var d in devices)
            {
                DeviceSelectorCombo.Items.Add(new ComboBoxItem
                {
                    Content = $"{d.DisplayName} [{d.State}] ({d.ShortMaskedSerial})",
                    Tag = d.Serial
                });
            }

            var selectedSerial = _controller.SessionManager.SelectedDevice?.Serial;
            for (var i = 0; i < DeviceSelectorCombo.Items.Count; i++)
            {
                if (DeviceSelectorCombo.Items[i] is ComboBoxItem item && Equals(item.Tag, selectedSerial))
                {
                    DeviceSelectorCombo.SelectedIndex = i;
                    break;
                }
            }
        }
        finally
        {
            _suppressSelection = false;
        }

        RefreshUi();
    }

    private void RefreshUi()
    {
        if (_controller is null) return;

        var state = _controller.SessionManager.StateMachine.Current;
        var device = _controller.SessionManager.SelectedDevice;

        ConnectionTitleText.Text = state switch
        {
            ConnectionState.AdbUnavailable => "ADB is missing or unavailable",
            ConnectionState.NoDevice => "No Android phone detected",
            ConnectionState.DeviceUnauthorized => "Approve USB debugging on your phone",
            ConnectionState.DeviceOffline => "Phone connection is offline",
            ConnectionState.DeviceReady => $"Ready to stream: {device?.DisplayName ?? "Android Device"}",
            ConnectionState.Connecting => "Starting live stream session...",
            ConnectionState.Connected => "Connected to phone",
            ConnectionState.Streaming => $"Live streaming: {device?.DisplayName ?? "Android Device"}",
            ConnectionState.Recovering => "Recovering USB connection...",
            ConnectionState.Disconnecting => "Disconnecting safely...",
            ConnectionState.Error => "Connection error",
            _ => state.ToString()
        };

        ConnectionDetailText.Text = state switch
        {
            ConnectionState.AdbUnavailable => ErrorCatalog.Get(DexXErrorCode.AdbMissing).RecoverySteps,
            ConnectionState.NoDevice => ErrorCatalog.Get(DexXErrorCode.NoDeviceConnected).RecoverySteps,
            ConnectionState.DeviceUnauthorized => ErrorCatalog.Get(DexXErrorCode.DeviceUnauthorized).RecoverySteps,
            ConnectionState.DeviceOffline => ErrorCatalog.Get(DexXErrorCode.DeviceOffline).RecoverySteps,
            ConnectionState.DeviceReady => $"Android {device?.AndroidVersion ?? "Unknown"} (API {device?.ApiLevel?.ToString() ?? "?"}) · Resolution {(device?.ScreenWidth > 0 && device?.ScreenHeight > 0 ? $"{device.ScreenWidth}×{device.ScreenHeight}" : "Unknown")} · Battery {(device?.BatteryPercent.HasValue == true ? $"{device.BatteryPercent}%" : "Unknown")}",
            ConnectionState.Error => _controller.SessionManager.LastErrorMessage ?? "Open Diagnostics for technical details.",
            _ => _controller.SessionManager.StateMachine.LastReason ?? "Active session managed safely."
        };

        StartSessionButton.IsEnabled = state == ConnectionState.DeviceReady;
        StartSessionButton.Content = state == ConnectionState.Streaming ? "Open Stream" : "Connect & Stream";
        if (state == ConnectionState.Streaming) StartSessionButton.IsEnabled = true;

        var adbPath = ToolLocator.FindAdb(_controller.Settings.Tools.CustomAdbPath);
        AdbCheckText.Text = adbPath is not null
            ? $"Found ({_controller.SessionManager.AdbVersion ?? "verified"})"
            : "Missing — run scripts/fetch-runtime-tools.ps1 or configure in Settings.";

        var scrcpyPath = ToolLocator.FindScrcpyServer(_controller.Settings.Tools.CustomScrcpyServerPath);
        ScrcpyCheckText.Text = scrcpyPath is not null
            ? "Found (protocol v3.1 expected)"
            : "Missing — required for live screen & control.";

        var ffmpegPath = ToolLocator.FindFfmpeg(_controller.Settings.Tools.CustomFfmpegPath);
        FfmpegCheckText.Text = ffmpegPath is not null
            ? "Found (hardware probe enabled)"
            : "Missing — required for video/audio decode & recording.";
    }

    private void DeviceSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelection || _controller is null) return;
        if (DeviceSelectorCombo.SelectedItem is ComboBoxItem item && item.Tag is string serial)
        {
            _controller.SessionManager.SelectDevice(serial);
        }
    }

    private async void StartSession_Click(object sender, RoutedEventArgs e)
    {
        if (_controller is null) return;
        if (_controller.SessionManager.StateMachine.Current == ConnectionState.Streaming)
        {
            _goStream?.Invoke();
            return;
        }

        try
        {
            await _controller.ConnectAndStartStreamAsync();
            _goStream?.Invoke();
        }
        catch (DexXException ex)
        {
            MessageBox.Show($"{ex.Message}\n\n{ex.Guidance.RecoverySteps}", ex.Guidance.Title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Connection Failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OpenDiagnostics_Click(object sender, RoutedEventArgs e) => _goDiagnostics?.Invoke();
    private void OpenSettings_Click(object sender, RoutedEventArgs e) => _goSettings?.Invoke();
}
