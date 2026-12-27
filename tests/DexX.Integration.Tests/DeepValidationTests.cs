using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using DexX.Core.Interfaces;
using DexX.Core.Models;
using DexX.Device.Adb;
using DexX.Device.Processes;
using DexX.Input.Models;
using DexX.Input.Runtime;
using DexX.Platform;
using DexX.Platform.Services;
using DexX.Streaming.Protocol;
using DexX.Streaming.Recording;
using DexX.Streaming.Transport;
using DexX.Transfer;
using Xunit;

namespace DexX.Integration.Tests;

public sealed class DeepValidationTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"dexx-deep-{Guid.NewGuid():N}");

    public DeepValidationTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private string CreateMockAdbScript(string body)
    {
        var path = Path.Combine(_dir, "mock-adb");
        File.WriteAllText(path, "#!/usr/bin/env bash\nset -e\n" + body + "\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        return path;
    }

    [Fact]
    public async Task AdbClient_WithRealLinuxMockExecutable_HandlesDeviceUdevUnauthorizedOfflineAndMetadata()
    {
        if (OperatingSystem.IsWindows()) return;

        var mockAdb = CreateMockAdbScript("""
            if [[ "$1" == "version" ]]; then
              echo "Android Debug Bridge version 1.0.41"
              echo "Version 35.0.2-12147458"
              exit 0
            fi
            if [[ "$1" == "devices" && "$2" == "-l" ]]; then
              echo "List of devices attached"
              echo "DEV_OK01               device usb:1-1 product:panther model:Pixel_7 device:panther transport_id:1"
              echo "DEV_UNAUTH             unauthorized usb:1-2 transport_id:2"
              echo "DEV_OFFLINE            offline usb:1-3 transport_id:3"
              echo "????????????           no permissions usb:1-4 transport_id:4"
              exit 0
            fi
            if [[ "$1" == "-s" && "$3" == "shell" ]]; then
              shift 3
              case "$*" in
                *"ro.product.manufacturer"*) echo "Google" ;;
                *"ro.product.model"*) echo "Pixel 7" ;;
                *"ro.build.version.release"*) echo "14" ;;
                *"ro.build.version.sdk"*) echo "34" ;;
                *"wm size"*) printf "Physical size: 1080x2400\nOverride size: 1080x1920\n" ;;
                *"dumpsys battery"*) printf "  level: 87\n" ;;
                *"pm list packages -3"*) printf "package:com.zeta.game\npackage:com.alpha.app\n" ;;
              esac
              exit 0
            fi
            if [[ "$1" == "-s" && "$3" == "exec-out" && "$4" == "screencap" ]]; then
              printf '\x89PNG\r\n\x1a\nFAKEPNG'
              exit 0
            fi
            exit 1
            """);

        using var tracker = new ProcessTracker();
        var runner = new SafeProcessRunner(tracker);
        var client = new AdbClient(runner, () => mockAdb);

        var avail = await client.CheckAvailabilityAsync();
        Assert.True(avail.IsAvailable);
        Assert.Contains("1.0.41", avail.Version);

        var devices = await client.ListDevicesAsync();
        Assert.Equal(4, devices.Count);
        Assert.Equal(AdbDeviceState.Device, devices[0].State);
        Assert.Equal(AdbDeviceState.Unauthorized, devices[1].State);
        Assert.Equal(AdbDeviceState.Offline, devices[2].State);
        Assert.Equal(AdbDeviceState.NoPermissions, devices[3].State);

        var enriched = await client.PopulateDeviceDetailsAsync(devices[0]);
        Assert.Equal("Google", enriched.Manufacturer);
        Assert.Equal("Pixel 7", enriched.Model);
        Assert.Equal("14", enriched.AndroidVersion);
        Assert.Equal(34, enriched.ApiLevel);
        Assert.Equal(1080, enriched.ScreenWidth);
        Assert.Equal(1920, enriched.ScreenHeight);
        Assert.Equal(87, enriched.BatteryPercent);
        Assert.True(enriched.Capabilities.AudioCaptureSupported);

        var apps = await client.ListInstalledAppsAsync("DEV_OK01");
        Assert.Equal(new[] { "com.alpha.app", "com.zeta.game" }, apps.Select(a => a.PackageName));

        var png = await client.CaptureScreenshotPngAsync("DEV_OK01");
        Assert.True(png.Length > 8);
        Assert.Equal(0x89, png[0]);
        Assert.Equal((byte)'P', png[1]);
        Assert.Equal(0, tracker.ActiveCount);
    }

    [Fact]
    public async Task FileTransferService_SpacesAndUnicode_ReportsRealProgressAndPullsAtomically()
    {
        if (OperatingSystem.IsWindows()) return;

        var srcFile = Path.Combine(_dir, "my save file 日本語.bin");
        var payload = Encoding.UTF8.GetBytes("DEX-X-REAL-TRANSFER-PAYLOAD-1234567890");
        await File.WriteAllBytesAsync(srcFile, payload);
        var pullDir = Path.Combine(_dir, "pulled dir");
        Directory.CreateDirectory(pullDir);

        var mockAdb = CreateMockAdbScript($$"""
            if [[ "$3" == "shell" && "$4" == *"test -e"* ]]; then
              exit 1
            fi
            if [[ "$3" == "push" ]]; then
              echo "[ 50%] $5"
              echo "[100%] $5"
              exit 0
            fi
            if [[ "$3" == "pull" ]]; then
              echo "[ 50%] $5"
              cp "{{srcFile}}" "$6"
              echo "[100%] $5"
              exit 0
            fi
            exit 0
            """);

        using var tracker = new ProcessTracker();
        var runner = new SafeProcessRunner(tracker);
        var client = new AdbClient(runner, () => mockAdb);
        var svc = new FileTransferService(client, () => mockAdb, processRunner: runner);

        var percents = new List<int>();
        var progress = new Progress<TransferProgress>(p => { if (p.PercentComplete.HasValue) percents.Add(p.PercentComplete.Value); });

        var pushRes = await svc.TransferAsync(new TransferRequest
        {
            Id = "tx-push-uni",
            Serial = "DEV_OK01",
            Direction = TransferDirection.PcToPhone,
            SourcePath = srcFile,
            DestinationPath = "/sdcard/Download/my save file 日本語.bin",
            ConflictPolicy = TransferConflictPolicy.Ask
        }, progress);
        Assert.Equal(TransferStatus.Completed, pushRes.Status);

        var pullRes = await svc.TransferAsync(new TransferRequest
        {
            Id = "tx-pull-uni",
            Serial = "DEV_OK01",
            Direction = TransferDirection.PhoneToPc,
            SourcePath = "/sdcard/Download/my save file 日本語.bin",
            DestinationPath = pullDir,
            ConflictPolicy = TransferConflictPolicy.Rename
        });
        Assert.Equal(TransferStatus.Completed, pullRes.Status);
        var pulledFile = Path.Combine(pullDir, "my save file 日本語.bin");
        Assert.True(File.Exists(pulledFile));
        Assert.Equal(payload, await File.ReadAllBytesAsync(pulledFile));
        Assert.Empty(Directory.GetFiles(pullDir, "*.dexx-partial"));
        Assert.Equal(0, tracker.ActiveCount);
    }

    [Fact]
    public async Task FfmpegStreamRecorder_WhenSubprocessFails_RaisesRecordingError()
    {
        if (OperatingSystem.IsWindows()) return;

        var fakeFfmpeg = Path.Combine(_dir, "fake-ffmpeg");
        File.WriteAllText(fakeFfmpeg, "#!/usr/bin/env bash\necho 'fake ffmpeg mux failure' >&2\nexit 1\n");
        File.SetUnixFileMode(fakeFfmpeg, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        using var tracker = new ProcessTracker();
        var runner = new SafeProcessRunner(tracker);
        using var recorder = new FfmpegStreamRecorder(runner, () => fakeFfmpeg);

        var errorTcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        recorder.RecordingError += (_, msg) => errorTcs.TrySetResult(msg);

        recorder.Start(Path.Combine(_dir, "out.mkv"), VideoCodecOption.H264);
        var err = await Task.WhenAny(errorTcs.Task, Task.Delay(TimeSpan.FromSeconds(4)));
        Assert.Equal(errorTcs.Task, err);
        Assert.Contains("mux failure", await errorTcs.Task);
        await recorder.StopAsync();
        Assert.Equal(0, tracker.ActiveCount);
    }

    [Fact]
    public async Task ScrcpyLoopback_PriorityUpSurvivesMoveFlood_AndDynamicRotationFiresVideoSizeChanged()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var receivedControl = new List<byte[]>();
        var controlUpSeen = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var serverTask = Task.Run(async () =>
        {
            using var videoClient = await listener.AcceptTcpClientAsync();
            using var vs = videoClient.GetStream();
            await vs.WriteAsync(new byte[] { 0x00 }); // dummy byte right after video accept
            await vs.FlushAsync();

            using var audioClient = await listener.AcceptTcpClientAsync();
            using var ctrlClient = await listener.AcceptTcpClientAsync();

            // 64-byte device meta + video header (H264, 1080x1920)
            var meta = new byte[64];
            Encoding.UTF8.GetBytes("MockAndroid").CopyTo(meta, 0);
            await vs.WriteAsync(meta);
            var vhdr = new byte[12];
            BinaryPrimitives.WriteUInt32BigEndian(vhdr.AsSpan(0, 4), ScrcpyConstants.CodecIdH264);
            BinaryPrimitives.WriteUInt32BigEndian(vhdr.AsSpan(4, 4), 1080);
            BinaryPrimitives.WriteUInt32BigEndian(vhdr.AsSpan(8, 4), 1920);
            await vs.WriteAsync(vhdr);
            await vs.FlushAsync();

            // Audio disabled (0x00000000)
            var ahdr = new byte[4];
            await audioClient.GetStream().WriteAsync(ahdr);
            await audioClient.GetStream().FlushAsync();

            // Send rotated SPS (1920x1080) as config packet
            var rotatedSps = BuildBaselineSpsAnnexB(1920, 1080);
            var phdr = new byte[12];
            BinaryPrimitives.WriteUInt64BigEndian(phdr.AsSpan(0, 8), 1UL << 63); // config flag
            BinaryPrimitives.WriteUInt32BigEndian(phdr.AsSpan(8, 4), (uint)rotatedSps.Length);
            await vs.WriteAsync(phdr);
            await vs.WriteAsync(rotatedSps);
            await vs.FlushAsync();

            // Read control messages and look for our UP event after the MOVE flood
            var cs = ctrlClient.GetStream();
            var buf = new byte[32];
            while (true)
            {
                try
                {
                    await cs.ReadExactlyAsync(buf);
                    lock (receivedControl) { receivedControl.Add(buf.ToArray()); }
                    if (buf[0] == (byte)ScrcpyControlMessageType.InjectTouchEvent && buf[1] == (byte)AndroidMotionAction.Up)
                    {
                        controlUpSeen.TrySetResult(true);
                        break;
                    }
                }
                catch { break; }
            }
        });

        var decoder = new CountingVideoDecoder();
        using var client = new ScrcpySessionClient(new DummyAdbClient(), decoder, () => _dir);
        var resized = new TaskCompletionSource<(int W, int H)>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.VideoSizeChanged += (_, sz) => resized.TrySetResult(sz);

        try
        {
            await client.ConnectToEndpointAsync(IPAddress.Loopback, port, new StreamConfig { EnableAudio = true, VideoCodec = VideoCodecOption.H264 }, expectDummyByte: true);

            // Wait for dynamic orientation change detection (1080x1920 -> 1920x1080)
            var rTask = await Task.WhenAny(resized.Task, Task.Delay(TimeSpan.FromSeconds(4)));
            Assert.Equal(resized.Task, rTask);
            var newSize = await resized.Task;
            Assert.Equal((1920, 1080), newSize);
            Assert.Equal(1920, client.EffectiveConfig?.VideoWidth);
            Assert.Equal(1080, client.EffectiveConfig?.VideoHeight);

            // Flood 500 droppable MOVE packets followed by 1 critical UP packet
            for (var i = 0; i < 500; i++)
            {
                client.EnqueueControlMessage(ScrcpyControlMessageSerializer.SerializeInjectTouchEvent(
                    AndroidMotionAction.Move, ScrcpyConstants.PointerIdGenericFinger, i % 1920, 500, 1920, 1080, 1.0f));
            }
            client.EnqueueControlMessage(ScrcpyControlMessageSerializer.SerializeInjectTouchEvent(
                AndroidMotionAction.Up, ScrcpyConstants.PointerIdGenericFinger, 500, 500, 1920, 1080, 0.0f));

            var upTask = await Task.WhenAny(controlUpSeen.Task, Task.Delay(TimeSpan.FromSeconds(5)));
            Assert.Equal(controlUpSeen.Task, upTask);
            Assert.True(await controlUpSeen.Task);
        }
        finally
        {
            await client.StopAsync();
            listener.Stop();
            await Task.WhenAny(serverTask, Task.Delay(1000));
        }
    }

    [Fact]
    public async Task ShortStabilitySoak_250InputAndOrchestrationCycles_NoLeaksOrStuckState()
    {
        var paths = new IsolatedPaths(Path.Combine(_dir, "soak"));
        var sink = new NullAudioSink("SoakSink");
        using var ctrl = new SharedAppController(paths, new DisplayServerInfo(DisplaySessionKind.LinuxX11, "Soak X11", true, null), (_, _) => sink);

        ctrl.InputEngine.SetStreamDimensions(1080, 1920);
        ctrl.InputEngine.IsEnabled = true;
        ctrl.InputEngine.Mode = InputMode.Play;

        var startMem = GC.GetTotalMemory(forceFullCollection: true);
        for (var i = 0; i < 250; i++)
        {
            var profile = new ControlProfile
            {
                Name = $"SoakProfile-{i % 5}",
                Controls = new()
                {
                    new MappingControl { Label = "Fire", Type = MappingControlType.PressAndHold, X = 0.8, Y = 0.8, Binding = "Key.F" },
                    new MappingControl { Label = "Move", Type = MappingControlType.DirectionalPad, X = 0.2, Y = 0.7, Radius = 0.1 }
                }
            };
            ctrl.ProfileStore.Save(profile);
            ctrl.SetActiveProfile(profile);
            ctrl.InputEngine.HandleBindingDown("Key.F");
            ctrl.InputEngine.HandleBindingDown("Key.W");
            ctrl.InputEngine.HandleDirectMouseDown(new NormalizedPoint(0.5, 0.5), AndroidMotionButtons.Primary);
            ctrl.InputEngine.ReleaseAllActiveInputs();

            ctrl.Settings.Audio.Volume = (i % 10) / 10.0;
            ctrl.SaveSettings();

            if (i % 50 == 0)
            {
                var snap = ctrl.BuildDiagnosticsSnapshot();
                Assert.NotNull(snap);
            }
        }

        await ctrl.DisconnectSessionAsync("Soak finish");
        Assert.Equal(0, ctrl.InputEngine.HeldKeyCount);
        Assert.Equal(0, ctrl.InputEngine.ActivePointerCount);
        Assert.Equal(0, ctrl.ProcessTracker.ActiveCount);

        var endMem = GC.GetTotalMemory(forceFullCollection: true);
        var growthMb = (endMem - startMem) / (1024.0 * 1024.0);
        Assert.True(growthMb < 32.0, $"Unexpected managed memory growth: {growthMb:F2} MB");
    }

    [Fact]
    public async Task ConcurrentDisconnectAndDispose_NoExceptionsOrStuckInputs()
    {
        for (var round = 0; round < 50; round++)
        {
            var paths = new IsolatedPaths(Path.Combine(_dir, $"race-{round}"));
            var ctrl = new SharedAppController(paths, new DisplayServerInfo(DisplaySessionKind.LinuxX11, "Race X11", true, null), (_, _) => new NullAudioSink("RaceSink"));
            ctrl.InputEngine.SetStreamDimensions(1080, 1920);
            ctrl.InputEngine.IsEnabled = true;
            ctrl.InputEngine.Mode = InputMode.Play;
            ctrl.InputEngine.HandleBindingDown("Key.W");
            ctrl.InputEngine.HandleDirectMouseDown(new NormalizedPoint(0.5, 0.5), AndroidMotionButtons.Primary);

            var t1 = Task.Run(() => ctrl.DisconnectSessionAsync("Concurrent 1"));
            var t2 = Task.Run(() => ctrl.DisconnectSessionAsync("Concurrent 2"));
            var t3 = Task.Run(() => ctrl.InputEngine.ReleaseAllActiveInputs());
            var t4 = Task.Run(() => ctrl.Dispose());

            await Task.WhenAll(t1, t2, t3, t4);
            Assert.Equal(0, ctrl.InputEngine.HeldKeyCount);
            Assert.Equal(0, ctrl.InputEngine.ActivePointerCount);
            Assert.Equal(0, ctrl.ProcessTracker.ActiveCount);
        }
    }

    [Fact]
    public async Task ScrcpyConnect_RetriesImmediateEofLikeAdbForwardUntilDummyByteArrives()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var acceptedCount = 0;

        var serverTask = Task.Run(async () =>
        {
            // Simulate adb forward closing the first 2 TCP connections immediately (EOF)
            // while app_process is still starting up on Android.
            for (var i = 0; i < 2; i++)
            {
                using var drop = await listener.AcceptTcpClientAsync();
                acceptedCount++;
            }

            // On attempt #3, behave like scrcpy-server v3.1
            using var videoClient = await listener.AcceptTcpClientAsync();
            acceptedCount++;
            using var vs = videoClient.GetStream();
            await vs.WriteAsync(new byte[] { 0x00 }); // dummy byte
            await vs.FlushAsync();

            using var ctrlClient = await listener.AcceptTcpClientAsync();
            var meta = new byte[64];
            Encoding.UTF8.GetBytes("XiaomiTest").CopyTo(meta, 0);
            await vs.WriteAsync(meta);
            var vhdr = new byte[12];
            BinaryPrimitives.WriteUInt32BigEndian(vhdr.AsSpan(0, 4), ScrcpyConstants.CodecIdH264);
            BinaryPrimitives.WriteUInt32BigEndian(vhdr.AsSpan(4, 4), 1280);
            BinaryPrimitives.WriteUInt32BigEndian(vhdr.AsSpan(8, 4), 2772);
            await vs.WriteAsync(vhdr);
            await vs.FlushAsync();
            await Task.Delay(500);
        });

        using var client = new ScrcpySessionClient(new DummyAdbClient(), new CountingVideoDecoder(), () => _dir);
        try
        {
            await client.ConnectToEndpointAsync(IPAddress.Loopback, port,
                new StreamConfig { EnableAudio = false, VideoCodec = VideoCodecOption.H264 }, expectDummyByte: true);
            Assert.Equal(3, acceptedCount);
            Assert.Equal(1280, client.EffectiveConfig?.VideoWidth);
            Assert.Equal(2772, client.EffectiveConfig?.VideoHeight);
        }
        finally
        {
            await client.StopAsync();
            listener.Stop();
            await Task.WhenAny(serverTask, Task.Delay(1000));
        }
    }

    [Fact]
    public async Task LoggerSubscriberException_NeverAbortsLoggingOrLeavesSessionStuckConnecting()
    {
        var paths = new IsolatedPaths(Path.Combine(_dir, "log-fault"));
        using var ctrl = new SharedAppController(paths, new DisplayServerInfo(DisplaySessionKind.LinuxWayland, "Linux Wayland", true, null), (_, _) => new NullAudioSink("Null"));

        // Simulate a buggy UI subscriber throwing InvalidOperationException("Call from invalid thread")
        ctrl.Logger.EntryLogged += (_, _) => throw new InvalidOperationException("Call from invalid thread");

        // Background log must not throw
        await Task.Run(() => ctrl.Logger.Log(LogSeverity.Info, "Stream", "Forwarding test"));

        // ReportError must still transition state cleanly to Error even if EntryLogged throws
        ctrl.SessionManager.StateMachine.TryTransition(DexX.Core.State.ConnectionState.DeviceReady, "test ready");
        ctrl.SessionManager.StateMachine.TryTransition(DexX.Core.State.ConnectionState.Connecting, "test connecting");
        ctrl.SessionManager.ReportError(DexXErrorCode.StreamStartupFailed, "Simulated startup failure");
        Assert.Equal(DexX.Core.State.ConnectionState.Error, ctrl.SessionManager.StateMachine.Current);
    }

    private static byte[] BuildBaselineSpsAnnexB(int width, int height)
    {
        var bits = new List<int>();
        void WriteBits(uint val, int count) { for (var i = count - 1; i >= 0; i--) bits.Add((int)((val >> i) & 1)); }
        void WriteUe(uint val)
        {
            var codeNum = val + 1;
            var len = 0; var tmp = codeNum;
            while (tmp > 0) { len++; tmp >>= 1; }
            for (var i = 0; i < len - 1; i++) bits.Add(0);
            WriteBits(codeNum, len);
        }
        WriteBits(66, 8); WriteBits(0, 8); WriteBits(40, 8);
        WriteUe(0); WriteUe(0); WriteUe(0); WriteUe(0); WriteUe(1); WriteBits(0, 1);
        var mbW = (width + 15) / 16; var mbH = (height + 15) / 16;
        WriteUe((uint)(mbW - 1)); WriteUe((uint)(mbH - 1));
        WriteBits(1, 1); WriteBits(0, 1);
        var cropRight = (mbW * 16 - width) / 2; var cropBottom = (mbH * 16 - height) / 2;
        if (cropRight > 0 || cropBottom > 0) { WriteBits(1, 1); WriteUe(0); WriteUe((uint)cropRight); WriteUe(0); WriteUe((uint)cropBottom); }
        else WriteBits(0, 1);
        WriteBits(0, 1);
        var bytes = new List<byte> { 0, 0, 0, 1, 0x67 };
        for (var i = 0; i < bits.Count; i += 8)
        {
            byte b = 0;
            for (var j = 0; j < 8; j++) { b <<= 1; if (i + j < bits.Count) b |= (byte)bits[i + j]; }
            bytes.Add(b);
        }
        return bytes.ToArray();
    }

    private sealed class CountingVideoDecoder : IVideoDecoder
    {
        public string EffectiveDecoderName => "LoopbackTest";
        public bool IsHardwareAccelerated => false;
        public bool IsRunning { get; private set; }
        public int StartCount { get; private set; }
        public event EventHandler<VideoFrameData>? FrameDecoded { add { } remove { } }
        public event EventHandler<string>? DecoderError { add { } remove { } }
        public Task StartAsync(VideoCodecOption codec, int width, int height, DecoderPreference preference, CancellationToken cancellationToken = default)
        {
            IsRunning = true;
            StartCount++;
            return Task.CompletedTask;
        }
        public ValueTask PushEncodedPacketAsync(ReadOnlyMemory<byte> packetData, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public Task StopAsync() { IsRunning = false; return Task.CompletedTask; }
        public void Dispose() => IsRunning = false;
    }

    private sealed class DummyAdbClient : IAdbClient
    {
        public string? ResolvedAdbPath => null;
        public Task<AdbAvailabilityResult> CheckAvailabilityAsync(CancellationToken cancellationToken = default) => Task.FromResult(new AdbAvailabilityResult(true, null, "1.0.41", null, "OK"));
        public Task<IReadOnlyList<AndroidDeviceInfo>> ListDevicesAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<AndroidDeviceInfo>>(Array.Empty<AndroidDeviceInfo>());
        public Task<AndroidDeviceInfo> PopulateDeviceDetailsAsync(AndroidDeviceInfo device, CancellationToken cancellationToken = default) => Task.FromResult(device);
        public Task<IReadOnlyList<InstalledAppInfo>> ListInstalledAppsAsync(string serial, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<InstalledAppInfo>>(Array.Empty<InstalledAppInfo>());
        public Task RestartServerAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<int> ForwardPortAsync(string serial, int localPort, string remoteAbstractSocket, CancellationToken cancellationToken = default) => Task.FromResult(localPort);
        public Task RemoveForwardAsync(string serial, int localPort, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task PushAsync(string serial, string localPath, string remotePath, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<byte[]> CaptureScreenshotPngAsync(string serial, CancellationToken cancellationToken = default) => Task.FromResult(Array.Empty<byte>());
        public Task SendKeyEventAsync(string serial, int androidKeyCode, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task LaunchAppAsync(string serial, string packageName, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<bool> RemotePathExistsAsync(string serial, string remotePath, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task RemoveRemoteFileAsync(string serial, string remotePath, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public IProcessHandle StartScrcpyServerProcess(string serial, string remoteJarPath, IReadOnlyList<string> serverArguments) => throw new NotSupportedException();
    }

    private sealed class IsolatedPaths : IPlatformPaths
    {
        public string ConfigDirectory { get; }
        public string DataDirectory { get; }
        public string LogsDirectory { get; }
        public string ProfilesDirectory { get; }
        public string DefaultScreenshotsDirectory { get; }
        public string DefaultRecordingsDirectory { get; }
        public string DefaultDownloadsDirectory { get; }
        public IsolatedPaths(string root)
        {
            ConfigDirectory = Path.Combine(root, "config");
            DataDirectory = Path.Combine(root, "data");
            LogsDirectory = Path.Combine(root, "logs");
            ProfilesDirectory = Path.Combine(root, "profiles");
            DefaultScreenshotsDirectory = Path.Combine(root, "shots");
            DefaultRecordingsDirectory = Path.Combine(root, "recs");
            DefaultDownloadsDirectory = Path.Combine(root, "dl");
        }
    }
}
