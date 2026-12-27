using System.Buffers.Binary;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;
using DexX.Core.Interfaces;
using DexX.Core.Models;
using DexX.Device.Adb;
using DexX.Device.Processes;
using DexX.Device.Sessions;
using DexX.Diagnostics;
using DexX.Platform;
using DexX.Platform.Services;
using DexX.Streaming.Protocol;
using DexX.Streaming.Transport;
using DexX.Transfer;
using Xunit;

namespace DexX.Integration.Tests;

public sealed class ScrcpyProtocolTests
{
    [Fact]
    public void ControlMessages_MatchScrcpyV31WireFormatExactly()
    {
        var key = ScrcpyControlMessageSerializer.SerializeInjectKeycode(AndroidKeyAction.Down, 62, 0, AndroidMetaState.ShiftOn);
        Assert.Equal(14, key.Length);
        Assert.Equal(0, key[0]); // INJECT_KEYCODE
        Assert.Equal(0, key[1]); // DOWN
        Assert.Equal(62u, BinaryPrimitives.ReadUInt32BigEndian(key.AsSpan(2, 4)));
        Assert.Equal(1u, BinaryPrimitives.ReadUInt32BigEndian(key.AsSpan(10, 4)));

        var touch = ScrcpyControlMessageSerializer.SerializeInjectTouchEvent(
            AndroidMotionAction.Down,
            ScrcpyConstants.PointerIdMouse,
            540, 960, 1080, 1920,
            1.0f,
            AndroidMotionButtons.Primary,
            AndroidMotionButtons.Primary);
        Assert.Equal(32, touch.Length);
        Assert.Equal(2, touch[0]); // INJECT_TOUCH_EVENT
        Assert.Equal(ScrcpyConstants.PointerIdMouse, BinaryPrimitives.ReadUInt64BigEndian(touch.AsSpan(2, 8)));
        Assert.Equal(540, BinaryPrimitives.ReadInt32BigEndian(touch.AsSpan(10, 4)));
        Assert.Equal(960, BinaryPrimitives.ReadInt32BigEndian(touch.AsSpan(14, 4)));
        Assert.Equal((ushort)1080, BinaryPrimitives.ReadUInt16BigEndian(touch.AsSpan(18, 2)));
        Assert.Equal((ushort)1920, BinaryPrimitives.ReadUInt16BigEndian(touch.AsSpan(20, 2)));
        Assert.Equal((ushort)0xFFFF, BinaryPrimitives.ReadUInt16BigEndian(touch.AsSpan(22, 2)));

        var scroll = ScrcpyControlMessageSerializer.SerializeInjectScrollEvent(100, 200, 1080, 1920, 0f, -1f);
        Assert.Equal(21, scroll.Length);
        Assert.Equal(3, scroll[0]);

        Assert.Equal(new byte[] { 10, 0 }, ScrcpyControlMessageSerializer.SerializeSetDisplayPower(false));
        Assert.Equal(new byte[] { 11 }, ScrcpyControlMessageSerializer.SerializeRotateDevice());
        Assert.Equal(new byte[] { 17 }, ScrcpyControlMessageSerializer.SerializeResetVideo());
    }

    [Fact]
    public void Utf8Truncation_NeverSplitsMultiByteRune()
    {
        var text = "abবাংলা"; // 'ব' is 3 bytes in UTF-8
        var truncated = ScrcpyControlMessageSerializer.EncodeUtf8Truncated(text, 4);
        Assert.Equal("ab", Encoding.UTF8.GetString(truncated));
    }

    [Fact]
    public void DeviceMessageDeserializer_HandlesFragmentedAndCompleteClipboard()
    {
        var textBytes = Encoding.UTF8.GetBytes("hello");
        var frame = new byte[5 + textBytes.Length];
        frame[0] = (byte)ScrcpyDeviceMessageType.Clipboard;
        BinaryPrimitives.WriteUInt32BigEndian(frame.AsSpan(1, 4), (uint)textBytes.Length);
        textBytes.CopyTo(frame.AsSpan(5));

        // Partial frame returns 0
        Assert.Equal(0, ScrcpyDeviceMessageDeserializer.TryDeserialize(frame.AsSpan(0, 4), out _));

        // Full frame decodes cleanly
        var consumed = ScrcpyDeviceMessageDeserializer.TryDeserialize(frame, out var msg);
        Assert.Equal(frame.Length, consumed);
        Assert.Equal("hello", msg!.ClipboardText);
    }

    [Fact]
    public void ConfigPacketMerger_PrependsSpsPpsToNextFrame()
    {
        var merger = new ConfigPacketMerger();
        var sps = new ScrcpyMediaPacket(IsConfig: true, IsKeyFrame: false, 0, new byte[] { 0, 0, 0, 1, 0x67 });
        var pps = new ScrcpyMediaPacket(IsConfig: true, IsKeyFrame: false, 0, new byte[] { 0, 0, 0, 1, 0x68 });
        var idr = new ScrcpyMediaPacket(IsConfig: false, IsKeyFrame: true, 1000, new byte[] { 0, 0, 0, 1, 0x65 });

        Assert.Null(merger.Merge(sps));
        Assert.Null(merger.Merge(pps));
        var merged = merger.Merge(idr);
        Assert.NotNull(merged);
        Assert.Equal(15, merged!.Length);
        Assert.Equal(0x67, merged[4]);
        Assert.Equal(0x68, merged[9]);
        Assert.Equal(0x65, merged[14]);
    }

    [Fact]
    public async Task LoopbackScrcpySession_StreamsMetaPacketsAndControlChannelEndToEnd()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var receivedPackets = new List<byte[]>();
        var fakeDecoder = new RecordingVideoDecoder(receivedPackets);
        using var tracker = new ProcessTracker();
        var runner = new SafeProcessRunner(tracker);
        var adb = new AdbClient(runner, () => null);
        using var client = new ScrcpySessionClient(adb, fakeDecoder, () => null);

        var receivedControlByte = new TaskCompletionSource<byte[]>();
        var serverTask = Task.Run(async () =>
        {
            using var videoSock = await listener.AcceptTcpClientAsync();
            var vs = videoSock.GetStream();
            // Matching real DesktopConnection.java: write dummy byte immediately upon video accept.
            vs.WriteByte(0);
            await vs.FlushAsync();

            using var audioSock = await listener.AcceptTcpClientAsync();
            using var controlSock = await listener.AcceptTcpClientAsync();

            // 64-byte device name
            var nameBuf = new byte[64];
            Encoding.UTF8.GetBytes("Pixel 8 Test").CopyTo(nameBuf, 0);
            await vs.WriteAsync(nameBuf);
            // 12-byte video codec meta (h264, 1080x1920)
            var vmeta = new byte[12];
            BinaryPrimitives.WriteUInt32BigEndian(vmeta.AsSpan(0, 4), ScrcpyConstants.CodecIdH264);
            BinaryPrimitives.WriteUInt32BigEndian(vmeta.AsSpan(4, 4), 1080);
            BinaryPrimitives.WriteUInt32BigEndian(vmeta.AsSpan(8, 4), 1920);
            await vs.WriteAsync(vmeta);

            // Audio codec disabled (Android < 11 simulation)
            var ameta = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(ameta, ScrcpyConstants.CodecIdDisabled);
            await audioSock.GetStream().WriteAsync(ameta);

            // Send one config packet + one keyframe packet
            await SendPacketAsync(vs, ScrcpyConstants.PacketFlagConfig, new byte[] { 0, 0, 0, 1, 0x67 });
            await SendPacketAsync(vs, ScrcpyConstants.PacketFlagKeyFrame | 42UL, new byte[] { 0, 0, 0, 1, 0x65, 0xAA });

            // Read one control message from client
            var ctrlBuf = new byte[14];
            var read = await controlSock.GetStream().ReadAsync(ctrlBuf);
            receivedControlByte.TrySetResult(ctrlBuf[..read]);
            await Task.Delay(150);
        });

        try
        {
            var cfg = new StreamConfig { EnableAudio = true, MaxSize = 1024, VideoBitRateBps = 4_000_000, MaxFps = 60 };
            await client.ConnectToEndpointAsync(IPAddress.Loopback, port, cfg, expectDummyByte: true);

            Assert.NotNull(client.EffectiveConfig);
            Assert.Equal("Pixel 8 Test", client.EffectiveConfig!.DeviceName);
            Assert.Equal(1080, client.EffectiveConfig.VideoWidth);
            Assert.Equal(1920, client.EffectiveConfig.VideoHeight);
            Assert.Equal("H264", client.EffectiveConfig.VideoCodec);
            Assert.False(client.EffectiveConfig.AudioActive);

            // Send real control message
            var msg = ScrcpyControlMessageSerializer.SerializeInjectKeycode(AndroidKeyAction.Down, 3);
            Assert.True(client.EnqueueControlMessage(msg));

            var ctrlRecv = await receivedControlByte.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(msg, ctrlRecv);

            // Allow demux loop to deliver merged packet
            await Task.Delay(100);
            Assert.NotEmpty(receivedPackets);
            Assert.Equal(11, receivedPackets[0].Length); // 5B SPS + 6B IDR merged

            await client.StopAsync();
            await serverTask;
        }
        finally
        {
            listener.Stop();
        }
    }

    private static async Task SendPacketAsync(Stream s, ulong ptsFlags, byte[] payload)
    {
        var hdr = new byte[12];
        BinaryPrimitives.WriteUInt64BigEndian(hdr.AsSpan(0, 8), ptsFlags);
        BinaryPrimitives.WriteUInt32BigEndian(hdr.AsSpan(8, 4), (uint)payload.Length);
        await s.WriteAsync(hdr);
        await s.WriteAsync(payload);
        await s.FlushAsync();
    }

    private sealed class RecordingVideoDecoder : IVideoDecoder
    {
        private readonly List<byte[]> _packets;
        public RecordingVideoDecoder(List<byte[]> packets) => _packets = packets;
        public string EffectiveDecoderName => "LoopbackTestDecoder";
        public bool IsHardwareAccelerated => false;
        public bool IsRunning { get; private set; }
        public event EventHandler<VideoFrameData>? FrameDecoded { add { } remove { } }
        public event EventHandler<string>? DecoderError { add { } remove { } }
        public Task StartAsync(VideoCodecOption codec, int width, int height, DecoderPreference preference, CancellationToken cancellationToken = default)
        {
            IsRunning = true;
            return Task.CompletedTask;
        }
        public ValueTask PushEncodedPacketAsync(ReadOnlyMemory<byte> packetData, CancellationToken cancellationToken = default)
        {
            _packets.Add(packetData.ToArray());
            return ValueTask.CompletedTask;
        }
        public Task StopAsync()
        {
            IsRunning = false;
            return Task.CompletedTask;
        }
        public void Dispose() => IsRunning = false;
    }
}

public sealed class DiagnosticsBundleTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"dexx-diag-tests-{Guid.NewGuid():N}");

    public DiagnosticsBundleTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void RotatingLoggerAndSupportBundle_CreatesSanitizedZip()
    {
        using var logger = new RotatingFileLogger(Path.Combine(_dir, "logs"), maxFileBytes: 64 * 1024);
        logger.Log(LogSeverity.Info, "Test", "Connected to device SECRET999999");
        logger.Log(LogSeverity.Warning, "Audio", "Audio unsupported on API 28");

        var exporter = new SupportBundleExporter(logger);
        var snap = SupportBundleExporter.BuildBaseSnapshot(
            "DeviceReady", "Available", "/usr/bin/adb", "1.0.41", null, null, null,
            new AndroidDeviceInfo { Serial = "SECRET999999", State = AdbDeviceState.Device, Model = "TestPhone", AndroidVersion = "9", ApiLevel = 28 },
            null, null, "Idle", null, logger.GetRecentErrors(), redactSerials: true);

        var zipPath = Path.Combine(_dir, "bundle.zip");
        exporter.ExportSupportBundle(zipPath, snap, redactUserPaths: true, redactSerials: true, new[] { "SECRET999999" });

        Assert.True(File.Exists(zipPath));
        using var archive = ZipFile.OpenRead(zipPath);
        Assert.NotNull(archive.GetEntry("diagnostics.txt"));
        Assert.NotNull(archive.GetEntry("diagnostics.json"));
        Assert.NotNull(archive.GetEntry("logs/recent-session.log"));
        Assert.NotNull(archive.GetEntry("PRIVACY_NOTICE.txt"));

        using var reader = new StreamReader(archive.GetEntry("logs/recent-session.log")!.Open());
        var logText = reader.ReadToEnd();
        Assert.DoesNotContain("SECRET999999", logText);
        Assert.Contains("SE***99", logText);
    }
}

public sealed class StrictReviewRegressionTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"dexx-review-tests-{Guid.NewGuid():N}");

    public StrictReviewRegressionTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void IsDroppable_ProtectsDownUpAndKeyEventsWhileAllowingMoveAndScroll()
    {
        var down = ScrcpyControlMessageSerializer.SerializeInjectTouchEvent(AndroidMotionAction.Down, ScrcpyConstants.PointerIdGenericFinger, 100, 100, 1080, 1920, 1.0f);
        var up = ScrcpyControlMessageSerializer.SerializeInjectTouchEvent(AndroidMotionAction.Up, ScrcpyConstants.PointerIdGenericFinger, 100, 100, 1080, 1920, 0.0f);
        var move = ScrcpyControlMessageSerializer.SerializeInjectTouchEvent(AndroidMotionAction.Move, ScrcpyConstants.PointerIdGenericFinger, 110, 110, 1080, 1920, 1.0f);
        var hover = ScrcpyControlMessageSerializer.SerializeInjectTouchEvent(AndroidMotionAction.HoverMove, ScrcpyConstants.PointerIdMouse, 110, 110, 1080, 1920, 0.0f);
        var scroll = ScrcpyControlMessageSerializer.SerializeInjectScrollEvent(100, 100, 1080, 1920, 0f, 0.5f, AndroidMotionButtons.None);
        var keyUp = ScrcpyControlMessageSerializer.SerializeInjectKeycode(AndroidKeyAction.Up, 62, 0, AndroidMetaState.None);
        var resetVideo = ScrcpyControlMessageSerializer.SerializeResetVideo();

        Assert.False(ScrcpyControlMessageSerializer.IsDroppable(down));
        Assert.False(ScrcpyControlMessageSerializer.IsDroppable(up));
        Assert.False(ScrcpyControlMessageSerializer.IsDroppable(keyUp));
        Assert.False(ScrcpyControlMessageSerializer.IsDroppable(resetVideo));
        Assert.True(ScrcpyControlMessageSerializer.IsDroppable(move));
        Assert.True(ScrcpyControlMessageSerializer.IsDroppable(hover));
        Assert.True(ScrcpyControlMessageSerializer.IsDroppable(scroll));
    }

    [Fact]
    public void H264SpsParser_Parses1920x1080CroppedSpsAndRejectsGarbage()
    {
        // Minimal Annex-B Baseline SPS for 1920x1080 (pic_width_in_mbs=120, pic_height_in_map_units=68, frame_crop_bottom_offset=4 -> 1088-8=1080)
        byte[] sps = BuildBaselineSpsAnnexB(width: 1920, height: 1080);
        Assert.True(H264SpsParser.TryParseResolution(sps, out var w, out var h));
        Assert.Equal(1920, w);
        Assert.Equal(1080, h);

        Assert.False(H264SpsParser.TryParseResolution(new byte[] { 0, 0, 1, 0x65, 1, 2, 3 }, out _, out _));
        Assert.False(H264SpsParser.TryParseResolution(ReadOnlySpan<byte>.Empty, out _, out _));
    }

    [Fact]
    public async Task FileTransferOverwriteFailure_DoesNotDeletePreExistingRemoteFile()
    {
        var fakeLocal = Path.Combine(_dir, "payload.bin");
        await File.WriteAllBytesAsync(fakeLocal, new byte[] { 1, 2, 3, 4 });

        // Use a real exiting-nonzero executable so the transfer runs past validation and hits the failure cleanup path.
        var failingExe = File.Exists("/bin/false") ? "/bin/false" : "cmd.exe";
        var fakeAdb = new FakeAdbClientForTransfer(remoteExists: true);
        var svc = new FileTransferService(fakeAdb, () => failingExe);

        var res = await svc.TransferAsync(new TransferRequest
        {
            Id = "tx-overwrite-fail",
            Serial = "SER1",
            Direction = TransferDirection.PcToPhone,
            SourcePath = fakeLocal,
            DestinationPath = "/sdcard/Download/payload.bin",
            ConflictPolicy = TransferConflictPolicy.Overwrite
        });

        Assert.Equal(TransferStatus.Failed, res.Status);
        Assert.Empty(fakeAdb.RemovedPaths);
    }

    [Fact]
    public async Task SessionManager_PrefersConfiguredLastSelectedDeviceSerial()
    {
        var fakeAdb = new FakeAdbClientForTransfer(remoteExists: false)
        {
            Devices = new[]
            {
                new AndroidDeviceInfo { Serial = "DEV-FIRST", State = AdbDeviceState.Device, Model = "Phone A" },
                new AndroidDeviceInfo { Serial = "DEV-SAVED", State = AdbDeviceState.Device, Model = "Phone B" }
            }
        };

        using var mgr = new SessionManager(fakeAdb, preferredSerialProvider: () => "DEV-SAVED");
        await mgr.RefreshDevicesAsync();
        Assert.Equal("DEV-SAVED", mgr.SelectedDevice?.Serial);
    }

    [Fact]
    public void LinuxUdevError_ClassifiedCorrectlyAndDecoderVaapiAppendedSafely()
    {
        Assert.Equal(
            DexXErrorCode.LinuxUdevPermissionDenied,
            AdbOutputParser.ClassifyAdbError("error: insufficient permissions for device: no permissions", string.Empty));
        Assert.Equal(0, (int)DecoderPreference.AutoHardwareFirst);
        Assert.Equal(5, (int)DecoderPreference.SoftwareOnly);
        Assert.Equal(6, (int)DecoderPreference.Vaapi);
    }

    [Fact]
    public void PlatformPathsAndDisplayServerInfo_ResolveCleanly()
    {
        var paths = new PlatformPaths();
        Assert.False(string.IsNullOrWhiteSpace(paths.ConfigDirectory));
        Assert.False(string.IsNullOrWhiteSpace(paths.DataDirectory));
        Assert.False(string.IsNullOrWhiteSpace(paths.LogsDirectory));
        Assert.False(string.IsNullOrWhiteSpace(paths.ProfilesDirectory));

        var info = DisplayServerInfo.Detect();
        Assert.False(string.IsNullOrWhiteSpace(info.Description));
    }

    [Fact]
    public void SubprocessAudioSink_ClampsVolumeSafely()
    {
        using var tracker = new ProcessTracker();
        var runner = new SafeProcessRunner(tracker);
        using var sink = new SubprocessAudioSink(runner);
        sink.Volume = 2.5;
        Assert.Equal(1.0, sink.Volume);
        sink.Volume = -0.3;
        Assert.Equal(0.0, sink.Volume);
        sink.Stop();
    }

    [Fact]
    public void AudioSinkFactory_SelectsWindowsFactoryAndFallsBackGracefullyOnFailure()
    {
        using var tracker = new ProcessTracker();
        var runner = new SafeProcessRunner(tracker);

        // Windows with working factory returns injected NAudio-style sink
        var injected = new NullAudioSink("FakeNAudio");
        var winSink = AudioSinkFactory.CreateDefault(runner, windowsSinkFactory: _ => injected, isWindowsOverride: true, isLinuxOverride: false);
        Assert.Same(injected, winSink);

        // Windows with throwing factory degrades gracefully to NullAudioSink
        var fallbackWin = AudioSinkFactory.CreateDefault(runner, windowsSinkFactory: _ => throw new InvalidOperationException("No sound card"), isWindowsOverride: true, isLinuxOverride: false);
        Assert.IsType<NullAudioSink>(fallbackWin);
        Assert.False(fallbackWin.IsActive);
        Assert.Contains("No sound card", fallbackWin.StatusText);

        // Windows with missing factory degrades gracefully to NullAudioSink
        var missingWin = AudioSinkFactory.CreateDefault(runner, windowsSinkFactory: null, isWindowsOverride: true, isLinuxOverride: false);
        Assert.IsType<NullAudioSink>(missingWin);

        // Linux selects SubprocessAudioSink
        var linSink = AudioSinkFactory.CreateDefault(runner, isWindowsOverride: false, isLinuxOverride: true);
        Assert.IsType<SubprocessAudioSink>(linSink);
        linSink.Dispose();

        // Unknown OS degrades gracefully
        var otherSink = AudioSinkFactory.CreateDefault(runner, isWindowsOverride: false, isLinuxOverride: false);
        Assert.IsType<NullAudioSink>(otherSink);
    }

    [Fact]
    public async Task SharedAppController_ConnectErrorsDisconnectIdempotencyAndSettingsPropagation()
    {
        var tempRoot = Path.Combine(_dir, "shared-ctrl");
        var paths = new TestPlatformPaths(tempRoot);
        var display = new DisplayServerInfo(DisplaySessionKind.LinuxX11, "Test X11", true, null);
        var fakeSink = new NullAudioSink("TestAudio");
        string? lastTheme = null;

        using var ctrl = new SharedAppController(paths, display, (_, _) => fakeSink);
        ctrl.ThemeRequested += (_, theme) => lastTheme = theme;

        // No device connected throws honest DexXException
        var noDevEx = await Assert.ThrowsAsync<DexXException>(() => ctrl.ConnectAndStartStreamAsync());
        Assert.Equal(DexXErrorCode.NoDeviceConnected, noDevEx.Code);

        // SaveSettings propagates audio, input, and theme immediately
        ctrl.Settings.Audio.Volume = 0.42;
        ctrl.Settings.Audio.Muted = true;
        ctrl.Settings.Input.MouseSensitivity = 1.75;
        ctrl.Settings.Input.EnableRelativeMouseLook = true;
        ctrl.Settings.Ui.Theme = "Dark";
        ctrl.SaveSettings();

        Assert.Equal(0.42, fakeSink.Volume, 2);
        Assert.True(fakeSink.IsMuted);
        Assert.Equal(1.75, ctrl.InputEngine.MouseSensitivity, 2);
        Assert.True(ctrl.InputEngine.RelativeLookEnabled);
        Assert.Equal("Dark", lastTheme);

        // Diagnostics snapshot includes real audio/display status without throwing
        var snap = ctrl.BuildDiagnosticsSnapshot();
        Assert.Contains("TestAudio", snap.InputState);
        Assert.Contains("Test X11", snap.InputState);

        // Disconnect is safe and idempotent even when no stream is active
        await ctrl.DisconnectSessionAsync("Test disconnect 1");
        await ctrl.DisconnectSessionAsync("Test disconnect 2");
        Assert.False(ctrl.InputEngine.IsEnabled);
        Assert.Equal(0, ctrl.InputEngine.HeldKeyCount);
        Assert.Equal(0, ctrl.InputEngine.ActivePointerCount);

        // Double Dispose is idempotent
        ctrl.Dispose();
        Assert.True(ctrl.IsDisposed);
        ctrl.Dispose();
    }

    private sealed class TestPlatformPaths : IPlatformPaths
    {
        public string ConfigDirectory { get; }
        public string DataDirectory { get; }
        public string LogsDirectory { get; }
        public string ProfilesDirectory { get; }
        public string DefaultScreenshotsDirectory { get; }
        public string DefaultRecordingsDirectory { get; }
        public string DefaultDownloadsDirectory { get; }

        public TestPlatformPaths(string root)
        {
            ConfigDirectory = Path.Combine(root, "config");
            DataDirectory = Path.Combine(root, "data");
            LogsDirectory = Path.Combine(root, "logs");
            ProfilesDirectory = Path.Combine(root, "profiles");
            DefaultScreenshotsDirectory = Path.Combine(root, "shots");
            DefaultRecordingsDirectory = Path.Combine(root, "recs");
            DefaultDownloadsDirectory = Path.Combine(root, "downloads");
        }
    }

    private static byte[] BuildBaselineSpsAnnexB(int width, int height)
    {
        var bits = new List<int>();
        void WriteBits(uint val, int count)
        {
            for (var i = count - 1; i >= 0; i--) bits.Add((int)((val >> i) & 1));
        }
        void WriteUe(uint val)
        {
            var codeNum = val + 1;
            var len = 0;
            var tmp = codeNum;
            while (tmp > 0) { len++; tmp >>= 1; }
            for (var i = 0; i < len - 1; i++) bits.Add(0);
            WriteBits(codeNum, len);
        }

        WriteBits(66, 8); // profile_idc = Baseline
        WriteBits(0, 8);  // constraint flags
        WriteBits(40, 8); // level_idc = 4.0
        WriteUe(0);       // seq_parameter_set_id
        WriteUe(0);       // log2_max_frame_num_minus4
        WriteUe(0);       // pic_order_cnt_type
        WriteUe(0);       // log2_max_pic_order_cnt_lsb_minus4
        WriteUe(1);       // max_num_ref_frames
        WriteBits(0, 1);  // gaps_in_frame_num_value_allowed_flag

        var mbW = (width + 15) / 16;
        var mbH = (height + 15) / 16;
        WriteUe((uint)(mbW - 1));
        WriteUe((uint)(mbH - 1));
        WriteBits(1, 1); // frame_mbs_only_flag
        WriteBits(0, 1); // direct_8x8_inference_flag

        var cropRight = (mbW * 16 - width) / 2;
        var cropBottom = (mbH * 16 - height) / 2;
        if (cropRight > 0 || cropBottom > 0)
        {
            WriteBits(1, 1); // frame_cropping_flag
            WriteUe(0);
            WriteUe((uint)cropRight);
            WriteUe(0);
            WriteUe((uint)cropBottom);
        }
        else
        {
            WriteBits(0, 1);
        }

        WriteBits(0, 1); // vui_parameters_present_flag

        var bytes = new List<byte> { 0, 0, 0, 1, 0x67 };
        for (var i = 0; i < bits.Count; i += 8)
        {
            byte b = 0;
            for (var j = 0; j < 8; j++)
            {
                b <<= 1;
                if (i + j < bits.Count) b |= (byte)bits[i + j];
            }
            bytes.Add(b);
        }

        return bytes.ToArray();
    }

    private sealed class FakeAdbClientForTransfer : IAdbClient
    {
        private readonly bool _remoteExists;
        public List<string> RemovedPaths { get; } = new();
        public IReadOnlyList<AndroidDeviceInfo> Devices { get; set; } = Array.Empty<AndroidDeviceInfo>();
        public string? ResolvedAdbPath => null;

        public FakeAdbClientForTransfer(bool remoteExists) => _remoteExists = remoteExists;

        public Task<AdbAvailabilityResult> CheckAvailabilityAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new AdbAvailabilityResult(true, "/fake/adb", "1.0.41", null, "OK"));
        public Task<IReadOnlyList<AndroidDeviceInfo>> ListDevicesAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(Devices);
        public Task<AndroidDeviceInfo> PopulateDeviceDetailsAsync(AndroidDeviceInfo device, CancellationToken cancellationToken = default)
            => Task.FromResult(device);
        public Task<IReadOnlyList<InstalledAppInfo>> ListInstalledAppsAsync(string serial, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<InstalledAppInfo>>(Array.Empty<InstalledAppInfo>());
        public Task RestartServerAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<int> ForwardPortAsync(string serial, int localPort, string remoteAbstractSocket, CancellationToken cancellationToken = default)
            => Task.FromResult(localPort);
        public Task RemoveForwardAsync(string serial, int localPort, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task PushAsync(string serial, string localPath, string remotePath, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<byte[]> CaptureScreenshotPngAsync(string serial, CancellationToken cancellationToken = default)
            => Task.FromResult(Array.Empty<byte>());
        public Task SendKeyEventAsync(string serial, int androidKeyCode, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task LaunchAppAsync(string serial, string packageName, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<bool> RemotePathExistsAsync(string serial, string remotePath, CancellationToken cancellationToken = default)
            => Task.FromResult(_remoteExists);
        public Task RemoveRemoteFileAsync(string serial, string remotePath, CancellationToken cancellationToken = default)
        {
            RemovedPaths.Add(remotePath);
            return Task.CompletedTask;
        }
        public IProcessHandle StartScrcpyServerProcess(string serial, string remoteJarPath, IReadOnlyList<string> serverArguments)
            => throw new NotSupportedException();
    }
}
