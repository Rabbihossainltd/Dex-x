using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using DexX.Core.Models;
using DexX.Platform.Services;

namespace DexX.Desktop.Views;

public partial class DiagnosticsView : UserControl
{
    private SharedAppController? _controller;
    private int _logRefreshScheduled;

    public DiagnosticsView()
    {
        InitializeComponent();
    }

    public void Initialize(SharedAppController controller)
    {
        _controller = controller;
        controller.Logger.EntryLogged += (_, _) =>
        {
            // Never read Avalonia visual/control properties (like IsVisible) off the UI thread!
            if (Interlocked.CompareExchange(ref _logRefreshScheduled, 1, 0) == 0)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    try
                    {
                        if (IsVisible)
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

    private void Refresh_Click(object? sender, RoutedEventArgs e) => RefreshSnapshot();
    private void Filter_Changed(object? sender, SelectionChangedEventArgs e) => RefreshLogs();

    private async void Copy_Click(object? sender, RoutedEventArgs e)
    {
        RefreshSnapshot();
        var top = TopLevel.GetTopLevel(this);
        if (top?.Clipboard is not null)
        {
            await top.Clipboard.SetTextAsync(SnapshotTextBox.Text ?? string.Empty);
            _controller?.RaiseToast("Diagnostics report copied to clipboard.");
        }
    }

    private async void Export_Click(object? sender, RoutedEventArgs e)
    {
        if (_controller is null) return;
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return;

        var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export Sanitized Support Bundle",
            SuggestedFileName = $"DEX-X-diagnostics-{DateTime.UtcNow:yyyyMMdd-HHmmss}.zip",
            FileTypeChoices = new[] { new FilePickerFileType("ZIP Archive") { Patterns = new[] { "*.zip" } } }
        });
        if (file is null) return;

        try
        {
            var snap = _controller.BuildDiagnosticsSnapshot();
            var knownSerials = _controller.SessionManager.DiscoveredDevices.Select(d => d.Serial);
            _controller.BundleExporter.ExportSupportBundle(
                file.Path.LocalPath,
                snap,
                _controller.Settings.Privacy.SanitizeUserPathsInExports,
                _controller.Settings.Privacy.SanitizeSerialsInExports,
                knownSerials);
            _controller.RaiseToast($"Exported support bundle: {Path.GetFileName(file.Path.LocalPath)}");
        }
        catch (Exception ex)
        {
            await UiDialogs.ShowMessageAsync(this, "Export Failed", ex.Message);
        }
    }

    private async void RestartAdb_Click(object? sender, RoutedEventArgs e)
    {
        if (_controller is null) return;
        if (_controller.Settings.Ui.ConfirmBeforeRestartingAdb)
        {
            var ok = await UiDialogs.ConfirmAsync(
                this,
                "Confirm ADB Server Restart",
                "Restarting the ADB server kills port 5037 and temporarily disconnects ALL ADB tools on this machine.\n\nDo you want to continue?",
                "Restart ADB");
            if (!ok) return;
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
            await UiDialogs.ShowMessageAsync(this, "ADB Restart Failed", ex.Message);
        }
    }
}
