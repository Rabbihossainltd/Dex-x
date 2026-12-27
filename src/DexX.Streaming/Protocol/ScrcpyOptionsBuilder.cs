using DexX.Core.Models;

namespace DexX.Streaming.Protocol;

/// <summary>
/// Builds validated command-line arguments matching Genymobile/scrcpy v3.1 Options.java.
/// </summary>
public static class ScrcpyOptionsBuilder
{
    public static int GenerateScid() => Random.Shared.Next(1, 0x7FFFFFFF);

    public static string FormatSocketName(int scid) => $"scrcpy_{scid:x8}";

    public static IReadOnlyList<string> BuildServerArguments(StreamConfig config, int scid, string? versionOverride = null)
    {
        var version = string.IsNullOrWhiteSpace(versionOverride) ? config.ScrcpyVersion : versionOverride;
        var isV5 = ScrcpyConstants.IsV5OrLater(version);

        var args = new List<string>
        {
            version,
            $"scid={scid:x8}",
            "log_level=info",
            "tunnel_forward=true",
            "send_dummy_byte=true",
            "send_device_meta=true",
            "send_frame_meta=true",
            isV5 ? "send_stream_meta=true" : "send_codec_meta=true",
            "video=true",
            $"audio={(config.EnableAudio ? "true" : "false")}",
            "control=true",
            $"video_codec={(config.VideoCodec == VideoCodecOption.H265 ? "h265" : "h264")}",
            $"video_bit_rate={Math.Clamp(config.VideoBitRateBps, 500_000, 50_000_000)}",
            $"max_size={Math.Max(0, config.MaxSize & ~7)}",
            $"max_fps={Math.Clamp(config.MaxFps, 15, 120)}",
            $"stay_awake={(config.StayAwake ? "true" : "false")}",
            $"power_off_on_close={(config.PowerOffScreenOnClose ? "true" : "false")}",
            $"show_touches={(config.ShowTouches ? "true" : "false")}",
            $"clipboard_autosync={(config.ClipboardAutoSync ? "true" : "false")}",
            $"downsize_on_error={(config.DownsizeOnError ? "true" : "false")}",
            "cleanup=true",
            "power_on=true"
        };

        if (config.EnvironmentMode == DisplayEnvironmentMode.VirtualDisplay)
        {
            var vdW = Math.Clamp(config.VirtualDisplayWidth & ~7, 640, 3840);
            var vdH = Math.Clamp(config.VirtualDisplayHeight & ~7, 480, 2160);
            var vdDpi = Math.Clamp(config.VirtualDisplayDpi, 100, 480);
            args.Add($"new_display={vdW}x{vdH}/{vdDpi}");
            args.Add($"vd_system_decorations={(config.VirtualDisplaySystemDecorations ? "true" : "false")}");
            args.Add("vd_destroy_content=true");
            if (isV5)
            {
                args.Add($"vd_desktop_mode={(config.VirtualDisplayDesktopMode ? "true" : "false")}");
                args.Add("vd_name=DEX-X");
            }
        }

        if (config.EnableAudio)
        {
            var audioCodec = config.AudioCodec switch
            {
                AudioCodecOption.Aac => "aac",
                AudioCodecOption.Flac => "flac",
                AudioCodecOption.Raw => "raw",
                _ => "opus"
            };
            args.Add($"audio_codec={audioCodec}");
            args.Add("audio_source=output");
            if (config.AudioCodec != AudioCodecOption.Raw)
            {
                args.Add($"audio_bit_rate={Math.Clamp(config.AudioBitRateBps, 32_000, 320_000)}");
            }
        }

        if (!string.IsNullOrWhiteSpace(config.CaptureOrientation))
        {
            args.Add($"capture_orientation={config.CaptureOrientation}");
        }

        return args;
    }
}
