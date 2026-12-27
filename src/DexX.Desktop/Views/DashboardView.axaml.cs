using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using DexX.Core.Models;
using DexX.Core.State;
using DexX.Device.Discovery;
using DexX.Platform;
using DexX.Platform.Services;

namespace DexX.Desktop.Views;

public partial class DashboardView : UserControl
{
    private SharedAppController? _controller;
    private Action? _goStream;
    private Action? _goDiagnostics;
    private Action? _goSettings;
    private bool _suppressSelection;

    public DashboardView()
    {
        InitializeComponent();
    }

    public void Initialize(SharedAppController controller, Action goStream, Action goDiagnostics, Action goSettings)
    {
        _controller = controller;
        _goStream = goStream;
        _goDiagnostics = goDiagnostics;
        _goSettings = goSettings;

        DisplaySessionText.Text = controller.DisplayInfo.Description;
        AudioBackendText.Text = controller.AudioSink.StatusText;

        OsUsbHintText.Text = OperatingSystem.IsLinux()
            ? "5. Linux note: If ADB shows 'no permissions', install android-udev-rules / 51-android.rules and add your user to 'plugdev' (never run as root)."
            : "5. Windows note: If not detected, verify OEM USB/ADB drivers in Device Manager.";

        controller.SessionManager.StateMachine.StateChanged += (_, _) => Dispatcher.UIThread.Post(RefreshUi);
        controller.SessionManager.DevicesChanged += (_, _) => Dispatcher.UIThread.Post(RefreshDeviceList);
        controller.SessionManager.SelectedDeviceChanged += (_, _) => Dispatcher.UIThread.Post(RefreshUi);

        RefreshModeSelectors();
        RefreshDeviceList();
        RefreshUi();
    }

    private void RefreshModeSelectors()
    {
        if (_controller is null) return;
        _suppressSelection = true;
        try
        {
            var isVd = _controller.Settings.Streaming.EnvironmentMode == DisplayEnvironmentMode.VirtualDisplay;
            EnvironmentModeCombo.SelectedIndex = isVd ? 0 : 1;
            VirtualDisplayPresetPanel.IsVisible = isVd;
            ModeBadgeText.Text = isVd ? "Virtual Display (Separate Desktop)" : "Mirror Mode (displayId=0)";
            EnvironmentExplainText.Text = isVd
                ? "Creates a separate Android desktop window powered by your real phone (apps launch on PC without disturbing your phone's main screen). Powered by Android Virtual Display + scrcpy v5.2."
                : "Classic mode: mirrors your phone's physical screen (displayId=0). Use this if a specific game refuses to render on a secondary display.";

            var tag = $"{_controller.Settings.Streaming.VirtualDisplayWidth}x{_controller.Settings.Streaming.VirtualDisplayHeight}x{_controller.Settings.Streaming.VirtualDisplayDpi}";
            var matched = false;
            for (var i = 0; i < VirtualDisplayPresetCombo.Items.Count; i++)
            {
                if (VirtualDisplayPresetCombo.Items[i] is ComboBoxItem item && Equals(item.Tag, tag))
                {
                    VirtualDisplayPresetCombo.SelectedIndex = i;
                    matched = true;
                    break;
                }
            }
            if (!matched) VirtualDisplayPresetCombo.SelectedIndex = 0;
        }
        finally
        {
            _suppressSelection = false;
        }
    }

    private void EnvironmentMode_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelection || _controller is null) return;
        if (EnvironmentModeCombo.SelectedItem is ComboBoxItem { Tag: string tag })
        {
            _controller.Settings.Streaming.EnvironmentMode = tag == "MirrorPhoneScreen"
                ? DisplayEnvironmentMode.MirrorPhoneScreen
                : DisplayEnvironmentMode.VirtualDisplay;
            _controller.SaveSettings();
            RefreshModeSelectors();
            RefreshUi();
        }
    }

    private void VirtualDisplayPreset_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelection || _controller is null) return;
        if (VirtualDisplayPresetCombo.SelectedItem is ComboBoxItem { Tag: string tag })
        {
            var parts = tag.Split('x');
            if (parts.Length == 3 && int.TryParse(parts[0], out var w) && int.TryParse(parts[1], out var h) && int.TryParse(parts[2], out var dpi))
            {
                _controller.Settings.Streaming.VirtualDisplayWidth = w;
                _controller.Settings.Streaming.VirtualDisplayHeight = h;
                _controller.Settings.Streaming.VirtualDisplayDpi = dpi;
                _controller.SaveSettings();
            }
        }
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

        if (device?.State == AdbDeviceState.NoPermissions)
        {
            ConnectionTitleText.Text = "Linux USB permission denied (udev)";
            ConnectionDetailText.Text = ErrorCatalog.Get(DexXErrorCode.LinuxUdevPermissionDenied).RecoverySteps;
            StartSessionButton.IsEnabled = false;
        }
        else
        {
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

            StartSessionButton.IsEnabled = state is ConnectionState.DeviceReady or ConnectionState.Streaming;
            var isVd = _controller.Settings.Streaming.EnvironmentMode == DisplayEnvironmentMode.VirtualDisplay;
            StartSessionButton.Content = state == ConnectionState.Streaming
                ? "Open Desktop"
                : (isVd ? "Launch Virtual Display" : "Connect & Mirror");
        }

        var adbPath = ToolLocator.FindAdb(_controller.Settings.Tools.CustomAdbPath);
        AdbCheckText.Text = adbPath is not null
            ? $"Found: {adbPath} ({_controller.SessionManager.AdbVersion ?? "verified"})"
            : ErrorCatalog.Get(DexXErrorCode.AdbMissing).RecoverySteps;

        var scrcpyPath = ToolLocator.FindScrcpyServer(_controller.Settings.Tools.CustomScrcpyServerPath);
        ScrcpyCheckText.Text = scrcpyPath is not null
            ? $"Found: {scrcpyPath}"
            : "Missing — required for Virtual Display & Android 17 support (v5.2 recommended; v3.1 fallback supported).";

        var ffmpegPath = ToolLocator.FindFfmpeg(_controller.Settings.Tools.CustomFfmpegPath);
        if (ffmpegPath is not null)
        {
            var vaapiNote = OperatingSystem.IsLinux() ? $" · {HardwareAccelProbe.ProbeLinuxVaapi().Summary}" : string.Empty;
            FfmpegCheckText.Text = $"Found: {ffmpegPath}{vaapiNote}";
        }
        else
        {
            FfmpegCheckText.Text = "Missing — required for H.264/H.265/audio decoding and recording.";
        }
    }

    private void DeviceSelector_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelection || _controller is null) return;
        if (DeviceSelectorCombo.SelectedItem is ComboBoxItem { Tag: string serial })
        {
            _controller.SessionManager.SelectDevice(serial);
        }
    }

    private async void Refresh_Click(object? sender, RoutedEventArgs e)
    {
        if (_controller is null) return;
        await _controller.SessionManager.RefreshDevicesAsync();
        RefreshDeviceList();
    }

    private async void StartSession_Click(object? sender, RoutedEventArgs e)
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
        catch (Exception ex)
        {
            await UiDialogs.ShowMessageAsync(this, "Could Not Start Stream", ex.Message);
        }
    }

    private void OpenDiagnostics_Click(object? sender, RoutedEventArgs e) => _goDiagnostics?.Invoke();
    private void OpenSettings_Click(object? sender, RoutedEventArgs e) => _goSettings?.Invoke();
}
