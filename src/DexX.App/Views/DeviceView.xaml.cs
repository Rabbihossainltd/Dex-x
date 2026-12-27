using System.Windows;
using System.Windows.Controls;
using DexX.App.Services;
using DexX.Core.Models;

namespace DexX.App.Views;

public partial class DeviceView : UserControl
{
    private AppController? _controller;

    public DeviceView()
    {
        InitializeComponent();
    }

    public void Initialize(AppController controller)
    {
        _controller = controller;
        controller.SessionManager.SelectedDeviceChanged += (_, _) => Dispatcher.Invoke(RefreshDisplay);
        controller.SessionManager.DevicesChanged += (_, _) => Dispatcher.Invoke(RefreshDisplay);
        RefreshDisplay();
    }

    private void RefreshDisplay()
    {
        var d = _controller?.SessionManager.SelectedDevice;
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
        ResolutionText.Text = d.ScreenWidth.HasValue && d.ScreenHeight.HasValue ? $"{d.ScreenWidth} × {d.ScreenHeight}" : "Unavailable";
        BatteryText.Text = d.BatteryPercent.HasValue ? $"{d.BatteryPercent}%" : "Unavailable";
        SerialText.Text = ShowFullSerialCheck.IsChecked == true ? d.Serial : d.ShortMaskedSerial;
        UsbText.Text = d.UsbDescriptor ?? "Not reported";
        AudioCapabilityText.Text = $"Audio capture: {(d.Capabilities.AudioCaptureSupported ? "Supported" : "Unavailable/Restricted")} — {d.Capabilities.AudioSupportNote}";
        MouseCapabilityText.Text = $"Relative mouse-look: {d.Capabilities.RelativeMouseNote}";
    }

    private void SerialToggle_Changed(object sender, RoutedEventArgs e) => RefreshDisplay();

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        if (_controller is null) return;
        await _controller.SessionManager.RefreshDevicesAsync();
        RefreshDisplay();
    }

    private async void LoadApps_Click(object sender, RoutedEventArgs e)
    {
        if (_controller?.SessionManager.SelectedDevice is not { State: AdbDeviceState.Device } d)
        {
            MessageBox.Show("Connect and authorize an Android device first.", "No Ready Device", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            var apps = await _controller.AdbClient.ListInstalledAppsAsync(d.Serial);
            AppsListBox.Items.Clear();
            if (apps.Count == 0)
            {
                AppsListBox.Items.Add("(No third-party apps reported by device)");
                _controller.RaiseToast("No third-party apps found on device.");
                return;
            }

            foreach (var app in apps)
            {
                AppsListBox.Items.Add(app.PackageName);
            }

            _controller.RaiseToast($"Loaded {apps.Count} third-party packages from device.");
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Failed to List Apps", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void AppsListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AppsListBox.SelectedItem is string pkg && !pkg.StartsWith('('))
        {
            PackageNameBox.Text = pkg;
        }
    }

    private async void LaunchPackage_Click(object sender, RoutedEventArgs e)
    {
        if (_controller?.SessionManager.SelectedDevice is not { State: AdbDeviceState.Device } d)
        {
            MessageBox.Show("Connect and authorize an Android device first.", "No Ready Device", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var pkg = PackageNameBox.Text.Trim();
        try
        {
            await _controller.AdbClient.LaunchAppAsync(d.Serial, pkg);
            _controller.RaiseToast($"Launched {pkg}.");
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "App Launch Failed", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
