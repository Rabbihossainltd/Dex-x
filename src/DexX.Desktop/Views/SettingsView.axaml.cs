using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using DexX.Core.Models;
using DexX.Platform.Services;

namespace DexX.Desktop.Views;

public partial class SettingsView : UserControl
{
    private SharedAppController? _controller;
    private bool _suppressPreset;

    public SettingsView()
    {
        InitializeComponent();
    }

    public void Initialize(SharedAppController controller)
    {
        _controller = controller;
        LoadFromSettings();
    }

    public void LoadFromSettings()
    {
        if (_controller is null) return;
        var s = _controller.Settings;
        _suppressPreset = true;
        try
        {
            PresetCombo.SelectedIndex = (int)s.Streaming.Preset;
            MaxSizeBox.Text = s.Streaming.MaxSize.ToString();
            BitrateKbpsBox.Text = (s.Streaming.VideoBitRateBps / 1000).ToString();
            MaxFpsBox.Text = s.Streaming.MaxFps.ToString();
            VideoCodecCombo.SelectedIndex = s.Streaming.VideoCodec == VideoCodecOption.H265 ? 1 : 0;
            DecoderCombo.SelectedIndex = Math.Clamp((int)s.Streaming.DecoderPreference, 0, 6);
            StayAwakeCheck.IsChecked = s.Streaming.StayAwake;
            ShowTouchesCheck.IsChecked = s.Streaming.ShowTouches;
            PowerOffOnCloseCheck.IsChecked = s.Streaming.PowerOffScreenOnClose;
            VdDesktopModeCheck.IsChecked = s.Streaming.VirtualDisplayDesktopMode;
            VdSystemDecoCheck.IsChecked = s.Streaming.VirtualDisplaySystemDecorations;

            AudioEnabledCheck.IsChecked = s.Audio.Enabled;
            RelativeLookCheck.IsChecked = s.Input.EnableRelativeMouseLook;
            SensitivityBox.Text = s.Input.MouseSensitivity.ToString("F2");
            InvertXCheck.IsChecked = s.Input.InvertMouseX;
            InvertYCheck.IsChecked = s.Input.InvertMouseY;

            ClipboardOptInCheck.IsChecked = s.Clipboard.Enabled;
            ClipboardDirectionCombo.SelectedIndex = (int)s.Clipboard.SyncDirection;

            AdbPathBox.Text = s.Tools.CustomAdbPath ?? string.Empty;
            ScrcpyPathBox.Text = s.Tools.CustomScrcpyServerPath ?? string.Empty;
            FfmpegPathBox.Text = s.Tools.CustomFfmpegPath ?? string.Empty;

            ScreenshotsPathBox.Text = s.Paths.ScreenshotDirectory ?? string.Empty;
            RecordingsPathBox.Text = s.Paths.RecordingDirectory ?? string.Empty;
            DownloadsPathBox.Text = s.Paths.DownloadDirectory ?? string.Empty;

            ThemeCombo.SelectedIndex = string.Equals(s.Ui.Theme, "Dark", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            RedactSerialsCheck.IsChecked = s.Privacy.SanitizeSerialsInExports;
            RedactPathsCheck.IsChecked = s.Privacy.SanitizeUserPathsInExports;
            ValidationBanner.IsVisible = false;
        }
        finally
        {
            _suppressPreset = false;
        }
    }

    private void PresetCombo_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppressPreset || _controller is null) return;
        var preset = (QualityPreset)Math.Clamp(PresetCombo.SelectedIndex, 0, 3);
        if (preset == QualityPreset.Custom) return;
        var temp = new StreamingSettings();
        QualityPresetDefinitions.ApplyPreset(temp, preset);
        MaxSizeBox.Text = temp.MaxSize.ToString();
        BitrateKbpsBox.Text = (temp.VideoBitRateBps / 1000).ToString();
        MaxFpsBox.Text = temp.MaxFps.ToString();
        VideoCodecCombo.SelectedIndex = 0;
    }

    private void Save_Click(object? sender, RoutedEventArgs e)
    {
        if (_controller is null) return;
        var errors = new List<string>();

        if (!int.TryParse(MaxSizeBox.Text?.Trim(), out var maxSize) || maxSize is < 320 or > 4096)
            errors.Add("Max Resolution must be a whole number between 320 and 4096 px.");
        if (!int.TryParse(BitrateKbpsBox.Text?.Trim(), out var kbps) || kbps is < 250 or > 50000)
            errors.Add("Video Bitrate must be a whole number between 250 and 50000 kbps.");
        if (!int.TryParse(MaxFpsBox.Text?.Trim(), out var fps) || fps is < 5 or > 240)
            errors.Add("Max FPS Target must be a whole number between 5 and 240.");
        if (!double.TryParse(SensitivityBox.Text?.Trim(), out var sens) || double.IsNaN(sens) || double.IsInfinity(sens) || sens is < 0.05 or > 10.0)
            errors.Add("Mouse Sensitivity must be a number between 0.05 and 10.00.");

        if (errors.Count > 0)
        {
            ValidationText.Text = string.Join(" ", errors);
            ValidationBanner.IsVisible = true;
            return;
        }

        ValidationBanner.IsVisible = false;
        var s = _controller.Settings;

        s.Streaming.Preset = (QualityPreset)Math.Clamp(PresetCombo.SelectedIndex, 0, 3);
        s.Streaming.MaxSize = maxSize;
        s.Streaming.VideoBitRateBps = kbps * 1000;
        s.Streaming.MaxFps = fps;
        s.Streaming.VideoCodec = VideoCodecCombo.SelectedIndex == 1 ? VideoCodecOption.H265 : VideoCodecOption.H264;
        s.Streaming.DecoderPreference = (DecoderPreference)Math.Clamp(DecoderCombo.SelectedIndex, 0, 6);
        s.Streaming.StayAwake = StayAwakeCheck.IsChecked == true;
        s.Streaming.ShowTouches = ShowTouchesCheck.IsChecked == true;
        s.Streaming.PowerOffScreenOnClose = PowerOffOnCloseCheck.IsChecked == true;
        s.Streaming.VirtualDisplayDesktopMode = VdDesktopModeCheck.IsChecked == true;
        s.Streaming.VirtualDisplaySystemDecorations = VdSystemDecoCheck.IsChecked == true;

        s.Audio.Enabled = AudioEnabledCheck.IsChecked == true;
        s.Input.EnableRelativeMouseLook = RelativeLookCheck.IsChecked == true;
        s.Input.MouseSensitivity = sens;
        s.Input.InvertMouseX = InvertXCheck.IsChecked == true;
        s.Input.InvertMouseY = InvertYCheck.IsChecked == true;

        s.Clipboard.Enabled = ClipboardOptInCheck.IsChecked == true;
        s.Clipboard.SyncDirection = s.Clipboard.Enabled
            ? (ClipboardSyncDirection)Math.Clamp(ClipboardDirectionCombo.SelectedIndex, 0, 3)
            : ClipboardSyncDirection.Disabled;

        s.Tools.CustomAdbPath = string.IsNullOrWhiteSpace(AdbPathBox.Text) ? null : AdbPathBox.Text.Trim();
        s.Tools.CustomScrcpyServerPath = string.IsNullOrWhiteSpace(ScrcpyPathBox.Text) ? null : ScrcpyPathBox.Text.Trim();
        s.Tools.CustomFfmpegPath = string.IsNullOrWhiteSpace(FfmpegPathBox.Text) ? null : FfmpegPathBox.Text.Trim();

        s.Paths.ScreenshotDirectory = ScreenshotsPathBox.Text?.Trim() ?? string.Empty;
        s.Paths.RecordingDirectory = RecordingsPathBox.Text?.Trim() ?? string.Empty;
        s.Paths.DownloadDirectory = DownloadsPathBox.Text?.Trim() ?? string.Empty;

        s.Privacy.SanitizeSerialsInExports = RedactSerialsCheck.IsChecked == true;
        s.Privacy.SanitizeUserPathsInExports = RedactPathsCheck.IsChecked == true;
        s.Ui.Theme = ThemeCombo.SelectedIndex == 1 ? "Dark" : "Light";

        _controller.SaveSettings();
        _controller.RaiseToast("Settings saved.");
    }

    private async void Reset_Click(object? sender, RoutedEventArgs e)
    {
        if (_controller is null) return;
        var ok = await UiDialogs.ConfirmAsync(this, "Reset Settings", "Reset all DEX-X settings to their safe defaults?", "Reset");
        if (!ok) return;
        var defaults = _controller.SettingsStore.ResetToDefaults();
        _controller.Settings.Streaming = defaults.Streaming;
        _controller.Settings.Audio = defaults.Audio;
        _controller.Settings.Input = defaults.Input;
        _controller.Settings.Clipboard = defaults.Clipboard;
        _controller.Settings.Tools = defaults.Tools;
        _controller.Settings.Paths = defaults.Paths;
        _controller.Settings.Privacy = defaults.Privacy;
        _controller.Settings.Ui.Theme = defaults.Ui.Theme;
        _controller.SaveSettings();
        LoadFromSettings();
        _controller.RaiseToast("Settings reset to defaults.");
    }

    private async void Export_Click(object? sender, RoutedEventArgs e)
    {
        if (_controller is null) return;
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return;
        var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export Settings",
            SuggestedFileName = "dex-x-settings.json",
            FileTypeChoices = new[] { new FilePickerFileType("JSON Settings") { Patterns = new[] { "*.json" } } }
        });
        if (file is null) return;
        _controller.SettingsStore.Export(_controller.Settings, file.Path.LocalPath);
        _controller.RaiseToast("Settings exported (device serial excluded).");
    }

    private async void Import_Click(object? sender, RoutedEventArgs e)
    {
        if (_controller is null) return;
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import Settings",
            FileTypeFilter = new[] { new FilePickerFileType("JSON Settings") { Patterns = new[] { "*.json" } } }
        });
        if (files.Count == 0) return;

        try
        {
            var imported = _controller.SettingsStore.Import(files[0].Path.LocalPath);
            _controller.Settings.Streaming = imported.Streaming;
            _controller.Settings.Audio = imported.Audio;
            _controller.Settings.Input = imported.Input;
            _controller.Settings.Clipboard = imported.Clipboard;
            _controller.Settings.Paths = imported.Paths;
            _controller.Settings.Privacy = imported.Privacy;
            _controller.Settings.Ui.Theme = imported.Ui.Theme;
            _controller.SaveSettings();
            LoadFromSettings();
            _controller.RaiseToast("Settings imported.");
        }
        catch (Exception ex)
        {
            await UiDialogs.ShowMessageAsync(this, "Import Failed", ex.Message);
        }
    }

    private void BrowseAdb_Click(object? sender, RoutedEventArgs e) => _ = BrowseFileAsync(AdbPathBox, "Select adb executable");
    private void BrowseScrcpy_Click(object? sender, RoutedEventArgs e) => _ = BrowseFileAsync(ScrcpyPathBox, "Select scrcpy-server (v3.1)");
    private void BrowseFfmpeg_Click(object? sender, RoutedEventArgs e) => _ = BrowseFileAsync(FfmpegPathBox, "Select ffmpeg executable");
    private void BrowseScreenshots_Click(object? sender, RoutedEventArgs e) => _ = BrowseFolderAsync(ScreenshotsPathBox, "Select Screenshots Folder");
    private void BrowseRecordings_Click(object? sender, RoutedEventArgs e) => _ = BrowseFolderAsync(RecordingsPathBox, "Select Recordings Folder");
    private void BrowseDownloads_Click(object? sender, RoutedEventArgs e) => _ = BrowseFolderAsync(DownloadsPathBox, "Select Downloads Folder");

    private async Task BrowseFileAsync(TextBox target, string title)
    {
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title });
        if (files.Count > 0) target.Text = files[0].Path.LocalPath;
    }

    private async Task BrowseFolderAsync(TextBox target, string title)
    {
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return;
        var folders = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title });
        if (folders.Count > 0) target.Text = folders[0].Path.LocalPath;
    }
}
