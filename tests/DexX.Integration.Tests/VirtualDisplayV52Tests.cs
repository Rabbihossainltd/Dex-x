using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using DexX.Core.Models;
using DexX.Streaming.Protocol;
using Xunit;

namespace DexX.Integration.Tests;

public sealed class VirtualDisplayV52Tests
{
    [Fact]
    public void ScrcpyOptionsBuilder_VirtualDisplayV52_EmitsDesktopModeAndNewDisplayArgs()
    {
        var cfg = new StreamConfig
        {
            EnvironmentMode = DisplayEnvironmentMode.VirtualDisplay,
            VirtualDisplayWidth = 1280,
            VirtualDisplayHeight = 720,
            VirtualDisplayDpi = 200,
            VirtualDisplayDesktopMode = true,
            VirtualDisplaySystemDecorations = true,
            ScrcpyVersion = ScrcpyConstants.ProtocolVersionV52
        };

        var args = ScrcpyOptionsBuilder.BuildServerArguments(cfg, 0x12345678);

        Assert.Equal("5.2", args[0]);
        Assert.Contains("send_stream_meta=true", args);
        Assert.DoesNotContain("send_codec_meta=true", args);
        Assert.Contains("new_display=1280x720/200", args);
        Assert.Contains("vd_desktop_mode=true", args);
        Assert.Contains("vd_system_decorations=true", args);
        Assert.Contains("vd_destroy_content=true", args);
        Assert.Contains("vd_name=DEX-X", args);
    }

    [Fact]
    public void ScrcpyOptionsBuilder_MirrorModeV31_EmitsLegacyArgsWithoutNewDisplay()
    {
        var cfg = new StreamConfig
        {
            EnvironmentMode = DisplayEnvironmentMode.MirrorPhoneScreen,
            ScrcpyVersion = ScrcpyConstants.ProtocolVersion
        };

        var args = ScrcpyOptionsBuilder.BuildServerArguments(cfg, 0x0000ABCD);

        Assert.Equal("3.1", args[0]);
        Assert.Contains("send_codec_meta=true", args);
        Assert.DoesNotContain("send_stream_meta=true", args);
        Assert.DoesNotContain(args, a => a.StartsWith("new_display=", StringComparison.Ordinal));
        Assert.DoesNotContain(args, a => a.StartsWith("vd_desktop_mode=", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ScrcpyStreamDemuxer_ReadsV52SessionHeaderConfigKeyFrameAndResize()
    {
        using var ms = new MemoryStream();

        // 1) Video header: "h264" + 12-byte session meta [0x80000000][1280][720]
        WriteUInt32Be(ms, ScrcpyConstants.CodecIdH264);
        WriteUInt32Be(ms, 0x80000000u);
        WriteUInt32Be(ms, 1280u);
        WriteUInt32Be(ms, 720u);

        // 2) v5.2 CONFIG packet (flag bit 62)
        var sps = new byte[] { 0x00, 0x00, 0x00, 0x01, 0x67, 0x42 };
        WriteUInt64Be(ms, ScrcpyConstants.V5PacketFlagConfig);
        WriteUInt32Be(ms, (uint)sps.Length);
        ms.Write(sps);

        // 3) v5.2 KEY_FRAME packet (flag bit 61)
        var idr = new byte[] { 0x00, 0x00, 0x00, 0x01, 0x65, 0x88 };
        WriteUInt64Be(ms, ScrcpyConstants.V5PacketFlagKeyFrame | 12345UL);
        WriteUInt32Be(ms, (uint)idr.Length);
        ms.Write(idr);

        // 4) v5.2 inline session resize packet [0x80000001][1920][1080] (no payload)
        WriteUInt32Be(ms, 0x80000001u);
        WriteUInt32Be(ms, 1920u);
        WriteUInt32Be(ms, 1080u);

        ms.Position = 0;

        var header = await ScrcpyStreamDemuxer.ReadVideoHeaderAsync(ms, CancellationToken.None);
        Assert.Equal(ScrcpyConstants.CodecIdH264, header.CodecId);
        Assert.Equal(1280u, header.Width);
        Assert.Equal(720u, header.Height);
        Assert.True(header.IsV5SessionProtocol);

        var p1 = await ScrcpyStreamDemuxer.ReadPacketAsync(ms, CancellationToken.None, header.IsV5SessionProtocol);
        Assert.NotNull(p1);
        Assert.True(p1!.IsConfig);
        Assert.False(p1.IsKeyFrame);
        Assert.False(p1.IsSessionResize);
        Assert.Equal(sps, p1.Payload);

        var p2 = await ScrcpyStreamDemuxer.ReadPacketAsync(ms, CancellationToken.None, header.IsV5SessionProtocol);
        Assert.NotNull(p2);
        Assert.False(p2!.IsConfig);
        Assert.True(p2.IsKeyFrame);
        Assert.Equal(12345UL, p2.PtsMicroseconds);
        Assert.Equal(idr, p2.Payload);

        var p3 = await ScrcpyStreamDemuxer.ReadPacketAsync(ms, CancellationToken.None, header.IsV5SessionProtocol);
        Assert.NotNull(p3);
        Assert.True(p3!.IsSessionResize);
        Assert.Equal(1920, p3.SessionWidth);
        Assert.Equal(1080, p3.SessionHeight);
        Assert.Empty(p3.Payload);
    }

    [Fact]
    public void ScrcpyControlMessage_StartApp_MatchesV52WireFormat()
    {
        const string pkg = "com.tencent.ig";
        var msg = ScrcpyControlMessageSerializer.SerializeStartApp(pkg);
        Assert.Equal((byte)ScrcpyControlMessageType.StartApp, msg[0]);
        Assert.Equal((byte)16, msg[0]);
        Assert.Equal((byte)pkg.Length, msg[1]);
        Assert.Equal(pkg, Encoding.UTF8.GetString(msg, 2, msg[1]));
    }

    [Fact]
    public void Settings_LegacyJsonWithoutVirtualDisplayFields_DefaultsToVirtualDisplay()
    {
        const string legacyJson = """
        {
          "SchemaVersion": 1,
          "Streaming": {
            "MaxSize": 1024,
            "VideoBitRateBps": 4000000,
            "MaxFps": 60
          }
        }
        """;

        var loaded = JsonSerializer.Deserialize<AppSettings>(legacyJson);
        Assert.NotNull(loaded);
        Assert.Equal(DisplayEnvironmentMode.VirtualDisplay, loaded!.Streaming.EnvironmentMode);
        Assert.Equal(1280, loaded.Streaming.VirtualDisplayWidth);
        Assert.Equal(720, loaded.Streaming.VirtualDisplayHeight);
        Assert.Equal(200, loaded.Streaming.VirtualDisplayDpi);
        Assert.True(loaded.Streaming.VirtualDisplayDesktopMode);
        Assert.True(loaded.Streaming.VirtualDisplaySystemDecorations);
    }

    private static void WriteUInt32Be(Stream s, uint v)
    {
        Span<byte> b = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(b, v);
        s.Write(b);
    }

    private static void WriteUInt64Be(Stream s, ulong v)
    {
        Span<byte> b = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64BigEndian(b, v);
        s.Write(b);
    }
}
