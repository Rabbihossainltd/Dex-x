using System.Windows;
using System.Windows.Controls;
using DexX.App.Services;
using DexX.Core.Models;
using Microsoft.Win32;

namespace DexX.App.Views;

public partial class SettingsView : UserControl
{
    private AppController? _controller;
    private bool _suppressPreset;

    public SettingsView()
    {
        InitializeComponent();
    }

    public void Initialize(AppController controller)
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
            DecoderCombo.SelectedIndex = (int)s.Streaming.DecoderPreference;
            StayAwakeCheck.IsChecked = s.Streaming.StayAwake;
            ShowTouchesCheck.IsChecked = s.Streaming.ShowTouches;
            PowerOffOnCloseCheck.IsChecked = s.Streaming.PowerOffScreenOnClose;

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
            ValidationBanner.Visibility = Visibility.Collapsed;
        }
        finally
        {
            _suppressPreset = false;
        }
    }

    private void PresetCombo_Changed(object sender, SelectionChangedEventArgs e)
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

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_controller is null) return;
        var errors = new List<string>();

        if (!int.TryParse(MaxSizeBox.Text.Trim(), out var maxSize) || maxSize is < 320 or > 4096)
            errors.Add("Max Resolution must be a whole number between 320 and 4096 px.");
        if (!int.TryParse(BitrateKbpsBox.Text.Trim(), out var kbps) || kbps is < 250 or > 50000)
            errors.Add("Video Bitrate must be a whole number between 250 and 50000 kbps.");
        if (!int.TryParse(MaxFpsBox.Text.Trim(), out var fps) || fps is < 5 or > 240)
            errors.Add("Max FPS Target must be a whole number between 5 and 240.");
        if (!double.TryParse(SensitivityBox.Text.Trim(), out var sens) || double.IsNaN(sens) || double.IsInfinity(sens) || sens is < 0.05 or > 10.0)
            errors.Add("Mouse Sensitivity must be a number between 0.05 and 10.00.");

        if (errors.Count > 0)
        {
            ValidationText.Text = string.Join(" ", errors);
            ValidationBanner.Visibility = Visibility.Visible;
            return;
        }

        ValidationBanner.Visibility = Visibility.Collapsed;
        var s = _controller.Settings;

        s.Streaming.Preset = (QualityPreset)Math.Clamp(PresetCombo.SelectedIndex, 0, 3);
        s.Streaming.MaxSize = maxSize;
        s.Streaming.VideoBitRateBps = kbps * 1000;
        s.Streaming.MaxFps = fps;
        s.Streaming.VideoCodec = VideoCodecCombo.SelectedIndex == 1 ? VideoCodecOption.H265 : VideoCodecOption.H264;
        s.Streaming.DecoderPreference = (DecoderPreference)Math.Clamp(DecoderCombo.SelectedIndex, 0, 5);
        s.Streaming.StayAwake = StayAwakeCheck.IsChecked == true;
        s.Streaming.ShowTouches = ShowTouchesCheck.IsChecked == true;
        s.Streaming.PowerOffScreenOnClose = PowerOffOnCloseCheck.IsChecked == true;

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

        s.Paths.ScreenshotDirectory = ScreenshotsPathBox.Text.Trim();
        s.Paths.RecordingDirectory = RecordingsPathBox.Text.Trim();
        s.Paths.DownloadDirectory = DownloadsPathBox.Text.Trim();

        s.Privacy.SanitizeSerialsInExports = RedactSerialsCheck.IsChecked == true;
        s.Privacy.SanitizeUserPathsInExports = RedactPathsCheck.IsChecked == true;

        var chosenTheme = ThemeCombo.SelectedIndex == 1 ? "Dark" : "Light";
        s.Ui.Theme = chosenTheme;
        _controller.SaveSettings();
        _controller.RaiseToast("Settings saved.");
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        if (_controller is null) return;
        var ok = MessageBox.Show("Reset all DEX-X settings to their safe defaults?", "Reset Settings", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (ok != MessageBoxResult.Yes) return;
        var defaults = _controller.SettingsStore.ResetToDefaults();
        _controller.ApplyTheme(defaults.Ui.Theme);
        _controller.Settings.Streaming = defaults.Streaming;
        _controller.Settings.Audio = defaults.Audio;
        _controller.Settings.Input = defaults.Input;
        _controller.Settings.Clipboard = defaults.Clipboard;
        _controller.Settings.Tools = defaults.Tools;
        _controller.Settings.Paths = defaults.Paths;
        _controller.Settings.Privacy = defaults.Privacy;
        LoadFromSettings();
        _controller.RaiseToast("Settings reset to defaults.");
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        if (_controller is null) return;
        var dlg = new SaveFileDialog { Filter = "JSON Settings (*.json)|*.json", FileName = "dex-x-settings.json" };
        if (dlg.ShowDialog() != true) return;
        _controller.SettingsStore.Export(_controller.Settings, dlg.FileName);
        _controller.RaiseToast("Settings exported (device serial excluded).");
    }

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        if (_controller is null) return;
        var dlg = new OpenFileDialog { Filter = "JSON Settings (*.json)|*.json" };
        if (dlg.ShowDialog() != true) return;
        try
        {
            var imported = _controller.SettingsStore.Import(dlg.FileName);
            _controller.Settings.Streaming = imported.Streaming;
            _controller.Settings.Audio = imported.Audio;
            _controller.Settings.Input = imported.Input;
            _controller.Settings.Clipboard = imported.Clipboard;
            _controller.Settings.Paths = imported.Paths;
            _controller.Settings.Privacy = imported.Privacy;
            _controller.ApplyTheme(imported.Ui.Theme);
            LoadFromSettings();
            _controller.RaiseToast("Settings imported.");
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Import Failed", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void BrowseAdb_Click(object sender, RoutedEventArgs e) => BrowseFile(AdbPathBox, "adb.exe|adb.exe|All Files|*.*");
    private void BrowseScrcpy_Click(object sender, RoutedEventArgs e) => BrowseFile(ScrcpyPathBox, "scrcpy-server|scrcpy-server;scrcpy-server.jar|All Files|*.*");
    private void BrowseFfmpeg_Click(object sender, RoutedEventArgs e) => BrowseFile(FfmpegPathBox, "ffmpeg.exe|ffmpeg.exe|All Files|*.*");
    private void BrowseScreenshots_Click(object sender, RoutedEventArgs e) => BrowseFolder(ScreenshotsPathBox, "Select Screenshots Folder");
    private void BrowseRecordings_Click(object sender, RoutedEventArgs e) => BrowseFolder(RecordingsPathBox, "Select Recordings Folder");
    private void BrowseDownloads_Click(object sender, RoutedEventArgs e) => BrowseFolder(DownloadsPathBox, "Select Downloads Folder");

    private static void BrowseFolder(TextBox target, string title)
    {
        var dlg = new OpenFolderDialog { Title = title };
        if (dlg.ShowDialog() == true)
        {
            target.Text = dlg.FolderName;
        }
    }

    private static void BrowseFile(TextBox target, string filter)
    {
        var dlg = new OpenFileDialog { Filter = filter };
        if (dlg.ShowDialog() == true)
        {
            target.Text = dlg.FileName;
        }
    }
}
