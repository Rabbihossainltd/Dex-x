using System.Windows;
using System.Windows.Controls;
using DexX.App.Services;
using DexX.Core.Models;
using Microsoft.Win32;

namespace DexX.App.Views;

public partial class DiagnosticsView : UserControl
{
    private AppController? _controller;
    private int _logRefreshScheduled;

    public DiagnosticsView()
    {
        InitializeComponent();
    }

    public void Initialize(AppController controller)
    {
        _controller = controller;
        controller.Logger.EntryLogged += (_, _) =>
        {
            // Never read WPF DependencyObject properties (like Visibility) off the UI thread!
            if (Interlocked.CompareExchange(ref _logRefreshScheduled, 1, 0) == 0)
            {
                Dispatcher.InvokeAsync(() =>
                {
                    try
                    {
                        if (Visibility == Visibility.Visible)
                        {
                            RefreshLogs();
                        }
                    }
                    finally
                    {
                        Interlocked.Exchange(ref _logRefreshScheduled, 0);
                    }
                });
            }
        };
    }

    public void RefreshSnapshot()
    {
        if (_controller is null) return;
        var snap = _controller.BuildDiagnosticsSnapshot();
        var knownSerials = _controller.SessionManager.DiscoveredDevices.Select(d => d.Serial);
        SnapshotTextBox.Text = _controller.BundleExporter.FormatSnapshotText(
            snap,
            _controller.Settings.Privacy.SanitizeUserPathsInExports,
            _controller.Settings.Privacy.SanitizeSerialsInExports,
            knownSerials);
        RefreshLogs();
    }

    private void RefreshLogs()
    {
        if (_controller is null) return;
        var minSev = SeverityFilterCombo.SelectedIndex switch
        {
            1 => LogSeverity.Info,
            2 => LogSeverity.Warning,
            3 => LogSeverity.Error,
            _ => LogSeverity.Debug
        };

        var lines = _controller.Logger.GetRecentEntries(400)
            .Where(e => e.Severity >= minSev)
            .Select(e => e.ToFormattedLine());
        LogTextBox.Text = string.Join(Environment.NewLine, lines);
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => RefreshSnapshot();
    private void Filter_Changed(object sender, SelectionChangedEventArgs e) => RefreshLogs();

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        RefreshSnapshot();
        Clipboard.SetText(SnapshotTextBox.Text);
        _controller?.RaiseToast("Diagnostics report copied to clipboard.");
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        if (_controller is null) return;
        var dialog = new SaveFileDialog
        {
            Title = "Export Sanitized Support Bundle",
            Filter = "ZIP Archive (*.zip)|*.zip",
            FileName = $"DEX-X-diagnostics-{DateTime.UtcNow:yyyyMMdd-HHmmss}.zip"
        };

        if (dialog.ShowDialog() != true) return;
        try
        {
            var snap = _controller.BuildDiagnosticsSnapshot();
            var knownSerials = _controller.SessionManager.DiscoveredDevices.Select(d => d.Serial);
            _controller.BundleExporter.ExportSupportBundle(
                dialog.FileName,
                snap,
                _controller.Settings.Privacy.SanitizeUserPathsInExports,
                _controller.Settings.Privacy.SanitizeSerialsInExports,
                knownSerials);
            _controller.RaiseToast($"Exported support bundle: {System.IO.Path.GetFileName(dialog.FileName)}");
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Export Failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void RestartAdb_Click(object sender, RoutedEventArgs e)
    {
        if (_controller is null) return;
        if (_controller.Settings.Ui.ConfirmBeforeRestartingAdb)
        {
            // FR-016: never restart ADB server silently without explaining impact on other tools.
            var confirm = MessageBox.Show(
                "Restarting the ADB server kills port 5037 and temporarily disconnects ALL ADB tools (Android Studio, other scrcpy windows, etc.) on this PC.\n\nDo you want to continue?",
                "Confirm ADB Server Restart",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (confirm != MessageBoxResult.Yes) return;
        }
        try
        {
            await _controller.AdbClient.RestartServerAsync();
            await _controller.SessionManager.RefreshDevicesAsync();
            RefreshSnapshot();
            _controller.RaiseToast("ADB server restarted.");
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "ADB Restart Failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
