namespace DexX.Core.Models;

public enum AdbDeviceState
{
    Unknown,
    Device,
    Unauthorized,
    Offline,
    Recovery,
    Sideload,
    Bootloader,
    NoPermissions
}

public sealed record AndroidDeviceInfo
{
    public required string Serial { get; init; }
    public required AdbDeviceState State { get; init; }
    public string? TransportId { get; init; }
    public string? Product { get; init; }
    public string? Model { get; init; }
    public string? Manufacturer { get; init; }
    public string? DeviceCodeName { get; init; }
    public string? AndroidVersion { get; init; }
    public int? ApiLevel { get; init; }
    public int? ScreenWidth { get; init; }
    public int? ScreenHeight { get; init; }
    public int? BatteryPercent { get; init; }
    public string? UsbDescriptor { get; init; }
    public DeviceCapabilities Capabilities { get; init; } = DeviceCapabilities.Unknown;

    public string DisplayName
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Manufacturer) && !string.IsNullOrWhiteSpace(Model))
            {
                return Model.StartsWith(Manufacturer, StringComparison.OrdinalIgnoreCase)
                    ? Model
                    : $"{Manufacturer} {Model}";
            }

            if (!string.IsNullOrWhiteSpace(Model))
            {
                return Model;
            }

            return "Android Device";
        }
    }

    public string ShortMaskedSerial => MaskSerial(Serial);

    public static string MaskSerial(string serial)
    {
        if (string.IsNullOrWhiteSpace(serial))
        {
            return "unknown";
        }

        if (serial.Length <= 4)
        {
            return new string('*', serial.Length);
        }

        return $"{serial[..2]}***{serial[^2..]}";
    }
}

public sealed record DeviceCapabilities
{
    public static DeviceCapabilities Unknown { get; } = new();

    public bool AudioCaptureSupported { get; init; }
    public string AudioSupportNote { get; init; } = "Not checked yet.";
    public bool ScreenOffSupported { get; init; } = true;
    public bool RotationControlSupported { get; init; } = true;
    public bool ClipboardSyncSupported { get; init; } = true;
    public bool AppLaunchSupported { get; init; } = true;
    public bool RelativeMouseSupported { get; init; }
    public string RelativeMouseNote { get; init; } =
        "Touch-pan look emulation is best-effort and depends on the target Android game.";
}

public sealed record InstalledAppInfo(string PackageName, string Label);

public enum DisplayScaleMode
{
    Fit,
    NativeOneToOne,
    Stretch
}

public enum VideoCodecOption
{
    H264,
    H265
}

public enum AudioCodecOption
{
    Opus,
    Aac,
    Flac,
    Raw
}

public enum DecoderPreference
{
    AutoHardwareFirst,
    D3D11Va,
    Dxva2,
    Qsv,
    Cuda,
    SoftwareOnly,
    Vaapi
}

public enum QualityPreset
{
    LowResource,
    Balanced,
    HighQuality,
    Custom
}

public enum DisplayEnvironmentMode
{
    VirtualDisplay,
    MirrorPhoneScreen
}

public sealed record StreamConfig
{
    public DisplayEnvironmentMode EnvironmentMode { get; init; } = DisplayEnvironmentMode.VirtualDisplay;
    public int VirtualDisplayWidth { get; init; } = 1280;
    public int VirtualDisplayHeight { get; init; } = 720;
    public int VirtualDisplayDpi { get; init; } = 200;
    public bool VirtualDisplayDesktopMode { get; init; } = true;
    public bool VirtualDisplaySystemDecorations { get; init; } = true;
    public int MaxSize { get; init; } = 1024;
    public int VideoBitRateBps { get; init; } = 4_000_000;
    public int MaxFps { get; init; } = 60;
    public VideoCodecOption VideoCodec { get; init; } = VideoCodecOption.H264;
    public bool EnableAudio { get; init; } = true;
    public AudioCodecOption AudioCodec { get; init; } = AudioCodecOption.Opus;
    public int AudioBitRateBps { get; init; } = 128_000;
    public DecoderPreference DecoderPreference { get; init; } = DecoderPreference.AutoHardwareFirst;
    public bool StayAwake { get; init; } = true;
    public bool PowerOffScreenOnClose { get; init; }
    public bool TurnScreenOffOnStart { get; init; }
    public bool ShowTouches { get; init; }
    public bool ClipboardAutoSync { get; init; }
    public bool DownsizeOnError { get; init; } = true;
    public string CaptureOrientation { get; init; } = string.Empty;
    public string ScrcpyVersion { get; init; } = "5.2";
    public QualityPreset Preset { get; init; } = QualityPreset.Balanced;
}

public sealed record EffectiveStreamConfig
{
    public string DeviceName { get; init; } = "Unknown";
    public DisplayEnvironmentMode EnvironmentMode { get; init; } = DisplayEnvironmentMode.VirtualDisplay;
    public string VideoCodec { get; init; } = "Unavailable";
    public int VideoWidth { get; init; }
    public int VideoHeight { get; init; }
    public int RequestedMaxSize { get; init; }
    public int RequestedBitRateBps { get; init; }
    public int RequestedMaxFps { get; init; }
    public string EffectiveDecoder { get; init; } = "Not started";
    public bool IsHardwareDecoding { get; init; }
    public string AudioStatus { get; init; } = "Not started";
    public string? AudioCodec { get; init; }
    public bool AudioActive { get; init; }
    public bool ControlActive { get; init; }
}

public sealed record StreamStats
{
    public double? MeasuredFps { get; init; }
    public long FramesReceived { get; init; }
    public long FramesDecoded { get; init; }
    public long FramesDropped { get; init; }
    public long CorruptPackets { get; init; }
    public double? CurrentBitrateMbps { get; init; }
    public double? PipelineLatencyMs { get; init; }
    public int QueueDepth { get; init; }
    public TimeSpan Elapsed { get; init; }
    public DateTimeOffset UpdatedAt { get; init; } = DateTimeOffset.UtcNow;

    public string FormattedFps => MeasuredFps.HasValue ? $"{MeasuredFps.Value:F1} FPS" : "Not available";
    public string FormattedBitrate => CurrentBitrateMbps.HasValue ? $"{CurrentBitrateMbps.Value:F2} Mbps" : "Not available";
    public string FormattedLatency => PipelineLatencyMs.HasValue ? $"{PipelineLatencyMs.Value:F1} ms" : "Not available";
}
