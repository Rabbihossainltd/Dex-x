namespace DexX.Core.Models;

public sealed class AppSettings
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public UiSettings Ui { get; set; } = new();
    public ToolPathSettings Tools { get; set; } = new();
    public StreamingSettings Streaming { get; set; } = new();
    public AudioSettings Audio { get; set; } = new();
    public InputSettings Input { get; set; } = new();
    public ClipboardSettings Clipboard { get; set; } = new();
    public PathSettings Paths { get; set; } = new();
    public PrivacySettings Privacy { get; set; } = new();

    public static AppSettings CreateDefaults() => new();
}

public sealed class UiSettings
{
    public string Theme { get; set; } = "Light"; // "Light" or "Dark"
    public double WindowWidth { get; set; } = 1280;
    public double WindowHeight { get; set; } = 720;
    public bool WindowMaximized { get; set; }
    public string? LastSelectedDeviceSerial { get; set; }
    public bool ShowOnboardingOnLaunch { get; set; } = true;
    public bool ConfirmBeforeRestartingAdb { get; set; } = true;
    public DisplayScaleMode DisplayScaleMode { get; set; } = DisplayScaleMode.Fit;
}

public sealed class ToolPathSettings
{
    public string? CustomAdbPath { get; set; }
    public string? CustomScrcpyServerPath { get; set; }
    public string? CustomFfmpegPath { get; set; }
}

public sealed class StreamingSettings
{
    public DisplayEnvironmentMode EnvironmentMode { get; set; } = DisplayEnvironmentMode.VirtualDisplay;
    public int VirtualDisplayWidth { get; set; } = 1280;
    public int VirtualDisplayHeight { get; set; } = 720;
    public int VirtualDisplayDpi { get; set; } = 200;
    public bool VirtualDisplayDesktopMode { get; set; } = true;
    public bool VirtualDisplaySystemDecorations { get; set; } = true;
    public QualityPreset Preset { get; set; } = QualityPreset.Balanced;
    public int MaxSize { get; set; } = 1024;
    public int VideoBitRateBps { get; set; } = 4_000_000;
    public int MaxFps { get; set; } = 60;
    public VideoCodecOption VideoCodec { get; set; } = VideoCodecOption.H264;
    public DecoderPreference DecoderPreference { get; set; } = DecoderPreference.AutoHardwareFirst;
    public bool StayAwake { get; set; } = true;
    public bool TurnScreenOffOnStart { get; set; }
    public bool PowerOffScreenOnClose { get; set; }
    public bool ShowTouches { get; set; }
    public bool DownsizeOnError { get; set; } = true;
    public bool AutoReconnectOnDrop { get; set; } = true;

    public StreamConfig ToStreamConfig(AudioSettings audio, ClipboardSettings clipboard) => new()
    {
        EnvironmentMode = EnvironmentMode,
        VirtualDisplayWidth = VirtualDisplayWidth,
        VirtualDisplayHeight = VirtualDisplayHeight,
        VirtualDisplayDpi = VirtualDisplayDpi,
        VirtualDisplayDesktopMode = VirtualDisplayDesktopMode,
        VirtualDisplaySystemDecorations = VirtualDisplaySystemDecorations,
        Preset = Preset,
        MaxSize = MaxSize,
        VideoBitRateBps = VideoBitRateBps,
        MaxFps = MaxFps,
        VideoCodec = VideoCodec,
        DecoderPreference = DecoderPreference,
        StayAwake = StayAwake,
        TurnScreenOffOnStart = TurnScreenOffOnStart,
        PowerOffScreenOnClose = PowerOffScreenOnClose,
        ShowTouches = ShowTouches,
        DownsizeOnError = DownsizeOnError,
        EnableAudio = audio.Enabled,
        AudioCodec = audio.Codec,
        AudioBitRateBps = audio.BitRateBps,
        ClipboardAutoSync = clipboard.Enabled && clipboard.SyncDirection != ClipboardSyncDirection.Disabled
    };
}

public static class QualityPresetDefinitions
{
    public static void ApplyPreset(StreamingSettings settings, QualityPreset preset)
    {
        settings.Preset = preset;
        switch (preset)
        {
            case QualityPreset.LowResource:
                settings.MaxSize = 720;
                settings.VideoBitRateBps = 2_000_000;
                settings.MaxFps = 30;
                settings.VideoCodec = VideoCodecOption.H264;
                settings.DecoderPreference = DecoderPreference.AutoHardwareFirst;
                break;
            case QualityPreset.Balanced:
                settings.MaxSize = 1024;
                settings.VideoBitRateBps = 4_000_000;
                settings.MaxFps = 60;
                settings.VideoCodec = VideoCodecOption.H264;
                settings.DecoderPreference = DecoderPreference.AutoHardwareFirst;
                break;
            case QualityPreset.HighQuality:
                settings.MaxSize = 1600;
                settings.VideoBitRateBps = 8_000_000;
                settings.MaxFps = 60;
                settings.VideoCodec = VideoCodecOption.H264;
                settings.DecoderPreference = DecoderPreference.AutoHardwareFirst;
                break;
            case QualityPreset.Custom:
                break;
        }
    }
}

public sealed class AudioSettings
{
    public bool Enabled { get; set; } = true;
    public AudioCodecOption Codec { get; set; } = AudioCodecOption.Opus;
    public int BitRateBps { get; set; } = 128_000;
    public double Volume { get; set; } = 0.85;
    public bool Muted { get; set; }
}

public sealed class InputSettings
{
    public string ReleaseCaptureShortcut { get; set; } = "Ctrl+Alt+R";
    public string ToggleFullscreenShortcut { get; set; } = "F11";
    public string ToggleEditModeShortcut { get; set; } = "Ctrl+E";
    public bool EnableRelativeMouseLook { get; set; }
    public double MouseSensitivity { get; set; } = 1.0;
    public bool InvertMouseX { get; set; }
    public bool InvertMouseY { get; set; }
    public string? LastSelectedProfileId { get; set; }
}

public enum ClipboardSyncDirection
{
    Disabled,
    DeviceToPc,
    PcToDevice,
    Bidirectional
}

public sealed class ClipboardSettings
{
    /// <summary>Opt-in only (FR-130 / FR-131). Off by default.</summary>
    public bool Enabled { get; set; }
    public ClipboardSyncDirection SyncDirection { get; set; } = ClipboardSyncDirection.Disabled;
}

public sealed class PathSettings
{
    public string ScreenshotDirectory { get; set; } = string.Empty;
    public string RecordingDirectory { get; set; } = string.Empty;
    public string DownloadDirectory { get; set; } = string.Empty;
    public string DefaultPhoneDestination { get; set; } = "/sdcard/Download";
}

public sealed class PrivacySettings
{
    public bool SanitizeSerialsInExports { get; set; } = true;
    public bool SanitizeUserPathsInExports { get; set; } = true;
    public bool PrivacyNoticeAcknowledged { get; set; }
}
