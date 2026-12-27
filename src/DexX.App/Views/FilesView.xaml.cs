using System.Windows;
using System.Windows.Controls;
using DexX.App.Services;
using DexX.Core.Models;
using Microsoft.Win32;

namespace DexX.App.Views;

public partial class FilesView : UserControl
{
    private AppController? _controller;
    private CancellationTokenSource? _transferCts;

    public FilesView()
    {
        InitializeComponent();
    }

    public void Initialize(AppController controller)
    {
        _controller = controller;
        PhoneDestBox.Text = controller.Settings.Paths.DefaultPhoneDestination.TrimEnd('/') + "/";
        PcDestBox.Text = controller.GetDefaultDownloadDirectory();
    }

    private void BrowsePcSource_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Title = "Select file to send to Android phone" };
        if (dlg.ShowDialog() == true)
        {
            PcSourceBox.Text = dlg.FileName;
        }
    }

    private void BrowsePcDest_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Select PC destination folder" };
        if (dlg.ShowDialog() == true)
        {
            PcDestBox.Text = dlg.FolderName;
        }
    }

    private async void SendToPhone_Click(object sender, RoutedEventArgs e)
    {
        await RunTransferAsync(TransferDirection.PcToPhone, PcSourceBox.Text.Trim(), PhoneDestBox.Text.Trim());
    }

    private async void CopyToPc_Click(object sender, RoutedEventArgs e)
    {
        await RunTransferAsync(TransferDirection.PhoneToPc, PhoneSourceBox.Text.Trim(), PcDestBox.Text.Trim());
    }

    private async Task RunTransferAsync(TransferDirection direction, string source, string dest)
    {
        if (_controller?.SessionManager.SelectedDevice is not { State: AdbDeviceState.Device } dev)
        {
            MessageBox.Show("Connect and authorize an Android phone first.", "No Ready Device", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (_transferCts is not null)
        {
            MessageBox.Show("Wait for the active transfer to finish or cancel it first.", "Transfer Busy", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var policy = ConflictCombo.SelectedIndex switch
        {
            1 => TransferConflictPolicy.Rename,
            2 => TransferConflictPolicy.Skip,
            3 => TransferConflictPolicy.Overwrite,
            _ => TransferConflictPolicy.Ask
        };

        var request = new TransferRequest
        {
            Id = Guid.NewGuid().ToString("N"),
            Serial = dev.Serial,
            Direction = direction,
            SourcePath = source,
            DestinationPath = dest,
            ConflictPolicy = policy
        };

        _transferCts = new CancellationTokenSource();
        CancelTransferButton.IsEnabled = true;

        var progress = new Progress<TransferProgress>(p =>
        {
            TransferProgressBar.Value = p.PercentComplete ?? 0;
            var speed = p.SpeedBytesPerSecond.HasValue ? $" ({p.SpeedBytesPerSecond.Value / (1024 * 1024):F2} MB/s)" : string.Empty;
            TransferStatusText.Text = $"{p.Status}: {p.Message}{speed}";
        });

        try
        {
            var final = await _controller.FileTransferService.TransferAsync(request, progress, _transferCts.Token);
            if (final.Status == TransferStatus.Failed)
            {
                MessageBox.Show(final.Message ?? "Transfer failed.", "Transfer Error", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            else if (final.Status == TransferStatus.Completed)
            {
                _controller.RaiseToast($"File transfer completed: {final.DestinationPath}");
            }
        }
        finally
        {
            CancelTransferButton.IsEnabled = false;
            _transferCts.Dispose();
            _transferCts = null;
        }
    }

    private void CancelTransfer_Click(object sender, RoutedEventArgs e)
    {
        _transferCts?.Cancel();
    }
}
