using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using DexX.Core.Models;
using DexX.Platform.Services;

namespace DexX.Desktop.Views;

public partial class FilesView : UserControl
{
    private SharedAppController? _controller;
    private CancellationTokenSource? _transferCts;

    public FilesView()
    {
        InitializeComponent();
    }

    public void Initialize(SharedAppController controller)
    {
        _controller = controller;
        PullDestBox.Text = controller.GetDefaultDownloadDirectory();
    }

    private async void BrowseSend_Click(object? sender, RoutedEventArgs e)
    {
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose File to Send to Android",
            AllowMultiple = false
        });
        if (files.Count > 0)
        {
            SendSourceBox.Text = files[0].Path.LocalPath;
        }
    }

    private async void BrowsePullDest_Click(object? sender, RoutedEventArgs e)
    {
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return;
        var folders = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Choose PC Destination Folder"
        });
        if (folders.Count > 0)
        {
            PullDestBox.Text = folders[0].Path.LocalPath;
        }
    }

    private async void Send_Click(object? sender, RoutedEventArgs e) => await RunTransferAsync(TransferDirection.PcToPhone);
    private async void Pull_Click(object? sender, RoutedEventArgs e) => await RunTransferAsync(TransferDirection.PhoneToPc);

    private async Task RunTransferAsync(TransferDirection direction)
    {
        if (_controller?.SessionManager.SelectedDevice is not { State: AdbDeviceState.Device } dev)
        {
            await UiDialogs.ShowMessageAsync(this, "No Ready Device", "Connect and authorize an Android phone before transferring files.");
            return;
        }

        var req = direction == TransferDirection.PcToPhone
            ? new TransferRequest
            {
                Id = Guid.NewGuid().ToString("N"),
                Serial = dev.Serial,
                Direction = direction,
                SourcePath = SendSourceBox.Text?.Trim() ?? string.Empty,
                DestinationPath = SendDestBox.Text?.Trim() ?? string.Empty,
                ConflictPolicy = (TransferConflictPolicy)Math.Clamp(SendConflictCombo.SelectedIndex, 0, 3)
            }
            : new TransferRequest
            {
                Id = Guid.NewGuid().ToString("N"),
                Serial = dev.Serial,
                Direction = direction,
                SourcePath = PullSourceBox.Text?.Trim() ?? string.Empty,
                DestinationPath = PullDestBox.Text?.Trim() ?? string.Empty,
                ConflictPolicy = (TransferConflictPolicy)Math.Clamp(PullConflictCombo.SelectedIndex, 0, 3)
            };

        _transferCts = new CancellationTokenSource();
        SetBusy(true);

        var progress = new Progress<TransferProgress>(p =>
        {
            TransferProgressBar.Value = p.PercentComplete ?? 0;
            TransferStatusText.Text = $"{p.Status}: {p.Message}";
            TransferDetailText.Text = p.SpeedBytesPerSecond.HasValue
                ? $"Speed: {p.SpeedBytesPerSecond.Value / (1024 * 1024):F2} MB/s · Destination: {p.DestinationPath}"
                : p.DestinationPath;
        });

        try
        {
            var result = await _controller.FileTransferService.TransferAsync(req, progress, _transferCts.Token);
            if (result.Status == TransferStatus.Failed)
            {
                await UiDialogs.ShowMessageAsync(this, "Transfer Failed", result.Message ?? "Transfer error.");
            }
            else if (result.Status == TransferStatus.Completed)
            {
                _controller.RaiseToast($"Transfer completed: {Path.GetFileName(result.DestinationPath)}");
            }
        }
        finally
        {
            SetBusy(false);
            _transferCts?.Dispose();
            _transferCts = null;
        }
    }

    private void CancelTransfer_Click(object? sender, RoutedEventArgs e) => _transferCts?.Cancel();

    private void SetBusy(bool busy)
    {
        SendButton.IsEnabled = !busy;
        PullButton.IsEnabled = !busy;
        CancelTransferButton.IsEnabled = busy;
    }
}
