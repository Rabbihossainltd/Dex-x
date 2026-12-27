using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using DexX.Core.Models;
using DexX.Platform.Services;

namespace DexX.Desktop.Views;

public partial class DeviceView : UserControl
{
    private SharedAppController? _controller;

    public DeviceView()
    {
        InitializeComponent();
    }

    public void Initialize(SharedAppController controller)
    {
        _controller = controller;
        controller.SessionManager.SelectedDeviceChanged += (_, _) => Dispatcher.UIThread.Post(RefreshDisplay);
        controller.SessionManager.DevicesChanged += (_, _) => Dispatcher.UIThread.Post(RefreshDisplay);
        RefreshDisplay();
    }

    private void RefreshDisplay()
    {
        var d = _controller?.SessionManager.SelectedDevice;
        MouseCapabilityText.Text = $"Host input ({_controller?.DisplayInfo.Description}): {_controller?.DisplayInfo.LimitationNote}";
        if (d is null)
        {
            ModelText.Text = "No device connected";
            ManufacturerText.Text = "—";
            AndroidText.Text = "—";
            StateText.Text = "Disconnected";
            ResolutionText.Text = "—";
            BatteryText.Text = "—";
            SerialText.Text = "—";
            UsbText.Text = "—";
            AudioCapabilityText.Text = "Audio capture: Connect an authorized device to detect capability.";
            return;
        }

        ModelText.Text = d.DisplayName;
        ManufacturerText.Text = d.Manufacturer ?? "Unavailable";
        AndroidText.Text = d.AndroidVersion is not null ? $"{d.AndroidVersion} (API {d.ApiLevel?.ToString() ?? "?"})" : "Unavailable";
        StateText.Text = d.State.ToString();
        ResolutionText.Text = d.ScreenWidth > 0 && d.ScreenHeight > 0 ? $"{d.ScreenWidth} × {d.ScreenHeight}" : "Unknown";
        BatteryText.Text = d.BatteryPercent.HasValue ? $"{d.BatteryPercent}%" : "Unavailable";
        SerialText.Text = ShowFullSerialCheck.IsChecked == true ? d.Serial : d.ShortMaskedSerial;
        UsbText.Text = d.UsbDescriptor ?? "Not reported";
        AudioCapabilityText.Text = $"Audio capture: {(d.Capabilities.AudioCaptureSupported ? "Supported" : "Unavailable/Restricted")} — {d.Capabilities.AudioSupportNote}";
    }

    private void SerialToggle_Changed(object? sender, RoutedEventArgs e) => RefreshDisplay();

    private async void Refresh_Click(object? sender, RoutedEventArgs e)
    {
        if (_controller is null) return;
        await _controller.SessionManager.RefreshDevicesAsync();
        RefreshDisplay();
    }

    private async void LoadApps_Click(object? sender, RoutedEventArgs e)
    {
        if (_controller?.SessionManager.SelectedDevice is not { State: AdbDeviceState.Device } d)
        {
            await UiDialogs.ShowMessageAsync(this, "No Ready Device", "Connect and authorize an Android device first.");
            return;
        }

        try
        {
            var apps = await _controller.AdbClient.ListInstalledAppsAsync(d.Serial);
            AppsListBox.Items.Clear();
            if (apps.Count == 0)
            {
                AppsListBox.Items.Add("(No third-party apps reported by device)");
                return;
            }

            foreach (var app in apps)
            {
                AppsListBox.Items.Add(app.PackageName);
            }

            _controller.RaiseToast($"Loaded {apps.Count} third-party packages.");
        }
        catch (Exception ex)
        {
            await UiDialogs.ShowMessageAsync(this, "Failed to List Apps", ex.Message);
        }
    }

    private void AppsListBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (AppsListBox.SelectedItem is string pkg && !pkg.StartsWith('('))
        {
            PackageNameBox.Text = pkg;
        }
    }

    private async void LaunchPackage_Click(object? sender, RoutedEventArgs e)
    {
        if (_controller?.SessionManager.SelectedDevice is not { State: AdbDeviceState.Device } d)
        {
            await UiDialogs.ShowMessageAsync(this, "No Ready Device", "Connect and authorize an Android device first.");
            return;
        }

        var pkg = PackageNameBox.Text?.Trim() ?? string.Empty;
        try
        {
            await _controller.LaunchAppOnActiveDisplayAsync(pkg);
        }
        catch (Exception ex)
        {
            await UiDialogs.ShowMessageAsync(this, "App Launch Failed", ex.Message);
        }
    }
}
