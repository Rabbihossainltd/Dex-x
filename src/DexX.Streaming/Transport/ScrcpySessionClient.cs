using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;
using DexX.Core.Interfaces;
using DexX.Core.Models;
using DexX.Device.Discovery;
using DexX.Streaming.Decoding;
using DexX.Streaming.Protocol;
using DexX.Streaming.Recording;

namespace DexX.Streaming.Transport;

/// <summary>
/// Full scrcpy v3.1 client transport over ADB tunnel_forward.
/// Can also connect directly to an already-forwarded TCP endpoint (used by automated loopback tests).
/// </summary>
public sealed class ScrcpySessionClient : IDisposable
{
    private readonly IAdbClient _adbClient;
    private readonly IVideoDecoder _videoDecoder;
    private readonly FfmpegAudioDecoder? _audioDecoder;
    private readonly FfmpegStreamRecorder? _recorder;
    private readonly Func<string?> _customScrcpyServerPathProvider;
    private readonly ILoggerService? _logger;

    private IProcessHandle? _serverProcess;
    private TcpClient? _videoTcp;
    private TcpClient? _audioTcp;
    private TcpClient? _controlTcp;
    private CancellationTokenSource? _sessionCts;
    private Channel<byte[]>? _priorityControlQueue;
    private Channel<byte[]>? _droppableControlQueue;
    private Task? _videoLoopTask;
    private Task? _audioLoopTask;
    private Task? _controlWriteTask;
    private Task? _deviceMsgReadTask;
    private Task? _serverStderrTask;
    private Task? _serverStdoutTask;
    private readonly ConcurrentQueue<string> _recentServerLogs = new();

    private string? _activeSerial;
    private int _activeForwardPort;
    private StreamConfig? _activeConfig;
    private VideoCodecOption _effectiveVideoCodec;
    private bool _disposed;

    public EffectiveStreamConfig? EffectiveConfig { get; private set; }
    public bool IsConnected => _videoTcp?.Connected == true;

    public event EventHandler<EffectiveStreamConfig>? StreamStarted;
    public event EventHandler<(int Width, int Height)>? VideoSizeChanged;
    public event EventHandler<ScrcpyDeviceMessage>? DeviceMessageReceived;
    public event EventHandler<string>? Disconnected;
    public event EventHandler<(DexXErrorCode Code, string Message)>? StreamError;

    public ScrcpySessionClient(
        IAdbClient adbClient,
        IVideoDecoder videoDecoder,
        Func<string?> customScrcpyServerPathProvider,
        FfmpegAudioDecoder? audioDecoder = null,
        FfmpegStreamRecorder? recorder = null,
        ILoggerService? logger = null)
    {
        _adbClient = adbClient;
        _videoDecoder = videoDecoder;
        _customScrcpyServerPathProvider = customScrcpyServerPathProvider;
        _audioDecoder = audioDecoder;
        _recorder = recorder;
        _logger = logger;

        if (_videoDecoder is FfmpegVideoDecoder ffmpegDec)
        {
            ffmpegDec.KeyframeResetRequested += (_, _) =>
                EnqueueControlMessage(ScrcpyControlMessageSerializer.SerializeResetVideo());
            ffmpegDec.DecoderFallbackOccurred += (_, effectiveName) =>
            {
                if (EffectiveConfig is not null)
                {
                    EffectiveConfig = EffectiveConfig with
                    {
                        EffectiveDecoder = effectiveName,
                        IsHardwareDecoding = false
                    };
                }
            };
        }
    }

    public async Task StartUsbSessionAsync(
        string serial,
        StreamConfig config,
        CancellationToken cancellationToken = default)
    {
        await StopAsync().ConfigureAwait(false);

        var serverJar = ToolLocator.FindScrcpyServer(_customScrcpyServerPathProvider());
        if (string.IsNullOrEmpty(serverJar))
        {
            throw new DexXException(DexXErrorCode.ScrcpyServerMissing);
        }

        _activeSerial = serial;
        var scid = ScrcpyOptionsBuilder.GenerateScid();
        var socketName = ScrcpyOptionsBuilder.FormatSocketName(scid);
        var localPort = AllocateFreeTcpPort();
        _activeForwardPort = localPort;

        _logger?.Log(LogSeverity.Info, "Stream", $"Pushing scrcpy-server ({Path.GetFileName(serverJar)}) to device...");
        await _adbClient.PushAsync(serial, serverJar, ScrcpyConstants.RemoteServerJarPath, cancellationToken)
            .ConfigureAwait(false);

        _logger?.Log(LogSeverity.Info, "Stream", $"Forwarding tcp:{localPort} -> localabstract:{socketName}");
        await _adbClient.ForwardPortAsync(serial, localPort, socketName, cancellationToken)
            .ConfigureAwait(false);

        var requestedVersion = string.IsNullOrWhiteSpace(config.ScrcpyVersion)
            ? ScrcpyConstants.ProtocolVersionV52
            : config.ScrcpyVersion;

        for (var attempt = 0; attempt < 2; attempt++)
        {
            while (_recentServerLogs.TryDequeue(out _)) { }
            var modeLabel = config.EnvironmentMode == DisplayEnvironmentMode.VirtualDisplay
                ? $"Virtual Display {config.VirtualDisplayWidth}x{config.VirtualDisplayHeight}/{config.VirtualDisplayDpi}"
                : "Mirror Phone Screen";
            _logger?.Log(LogSeverity.Info, "Stream", $"Starting scrcpy-server v{requestedVersion} ({modeLabel})...");

            var serverArgs = ScrcpyOptionsBuilder.BuildServerArguments(config, scid, requestedVersion);
            _serverProcess = _adbClient.StartScrcpyServerProcess(serial, ScrcpyConstants.RemoteServerJarPath, serverArgs);

            _sessionCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _serverStderrTask = Task.Run(() => MonitorServerOutputAsync(_serverProcess.StandardError, "stderr", _sessionCts.Token), _sessionCts.Token);
            _serverStdoutTask = Task.Run(() => MonitorServerOutputAsync(_serverProcess.StandardOutput, "stdout", _sessionCts.Token), _sessionCts.Token);

            try
            {
                await ConnectToEndpointAsync(IPAddress.Loopback, localPort, config, expectDummyByte: true, _sessionCts.Token)
                    .ConfigureAwait(false);
                return;
            }
            catch (Exception) when (attempt == 0 && !cancellationToken.IsCancellationRequested)
            {
                var detectedVersion = TryExtractServerVersionMismatch(FormatRecentServerError());
                if (detectedVersion is not null && !string.Equals(detectedVersion, requestedVersion, StringComparison.OrdinalIgnoreCase))
                {
                    _logger?.Log(LogSeverity.Warning, "Stream",
                        $"Installed scrcpy-server reported version {detectedVersion} (expected {requestedVersion}). Retrying automatically with v{detectedVersion}...");
                    await StopServerAndStreamsOnlyAsync().ConfigureAwait(false);
                    requestedVersion = detectedVersion;
                    continue;
                }

                await StopAsync().ConfigureAwait(false);
                throw;
            }
            catch
            {
                await StopAsync().ConfigureAwait(false);
                throw;
            }
        }
    }

    private static string? TryExtractServerVersionMismatch(string? serverLog)
    {
        if (string.IsNullOrWhiteSpace(serverLog))
        {
            return null;
        }

        // Matches official Genymobile/scrcpy error: "The server version (3.1) does not match the client (5.2)"
        var match = System.Text.RegularExpressions.Regex.Match(
            serverLog,
            @"server version\s*\(\s*([0-9]+\.[0-9]+(?:\.[0-9]+)?)\s*\)",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return match.Success ? match.Groups[1].Value : null;
    }

    private async Task StopServerAndStreamsOnlyAsync()
    {
        var cts = Interlocked.Exchange(ref _sessionCts, null);
        try { cts?.Cancel(); } catch { }
        CloseTcp(ref _videoTcp);
        CloseTcp(ref _audioTcp);
        CloseTcp(ref _controlTcp);
        try { _serverProcess?.KillTree(); } catch { }
        try { _serverProcess?.Dispose(); } catch { }
        _serverProcess = null;
        await Task.Delay(150).ConfigureAwait(false);
        cts?.Dispose();
    }

    /// <summary>
    /// Connects to a listening scrcpy v3.1 server TCP endpoint (used both after ADB forward and by loopback tests).
    /// </summary>
    public async Task ConnectToEndpointAsync(
        IPAddress host,
        int port,
        StreamConfig config,
        bool expectDummyByte,
        CancellationToken cancellationToken = default)
    {
        _sessionCts ??= CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var ct = _sessionCts.Token;

        // 1) Video socket: with adb forward, TCP connect succeeds immediately on the host daemon even before
        //    scrcpy-server binds the abstract socket on Android, returning EOF on the dummy byte.
        //    Match official Genymobile/scrcpy by retrying connect + dummy-byte read until the server is ready
        //    or the server process exits.
        _videoTcp = await ConnectAndReadDummyByteAsync(host, port, expectDummyByte, TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
        _videoTcp.NoDelay = true;
        var videoStream = _videoTcp.GetStream();

        // 2) Audio socket (optional)
        if (config.EnableAudio)
        {
            _audioTcp = new TcpClient { NoDelay = true };
            await _audioTcp.ConnectAsync(host, port, ct).ConfigureAwait(false);
        }

        // 3) Control socket
        _controlTcp = new TcpClient { NoDelay = true };
        await _controlTcp.ConnectAsync(host, port, ct).ConfigureAwait(false);

        // Device metadata (64-byte UTF-8 name) arrives on the FIRST socket (video).
        var deviceName = await ScrcpyStreamDemuxer.ReadDeviceNameAsync(videoStream, ct).ConfigureAwait(false);

        // Video codec header (12 bytes)
        var videoHeader = await ScrcpyStreamDemuxer.ReadVideoHeaderAsync(videoStream, ct).ConfigureAwait(false);
        if (videoHeader.CodecId is ScrcpyConstants.CodecIdDisabled or ScrcpyConstants.CodecIdConfigError)
        {
            throw new DexXException(DexXErrorCode.StreamStartupFailed, "Android device failed to initialize video encoder.");
        }

        var effectiveVideoCodec = videoHeader.CodecId == ScrcpyConstants.CodecIdH265
            ? VideoCodecOption.H265
            : VideoCodecOption.H264;
        _activeConfig = config;
        _effectiveVideoCodec = effectiveVideoCodec;

        // Audio codec header (4 bytes)
        var audioStatus = "Disabled by user";
        string? audioCodecName = null;
        bool audioActive = false;
        if (_audioTcp is not null)
        {
            var audioCodecId = await ScrcpyStreamDemuxer.ReadAudioCodecIdAsync(_audioTcp.GetStream(), ct).ConfigureAwait(false);
            audioCodecName = ScrcpyConstants.CodecIdToName(audioCodecId);
            if (_audioDecoder is not null)
            {
                _audioDecoder.Start(audioCodecId);
                audioActive = _audioDecoder.IsActive;
                audioStatus = _audioDecoder.StatusText;
            }
            else
            {
                audioStatus = audioCodecId is ScrcpyConstants.CodecIdDisabled or ScrcpyConstants.CodecIdConfigError
                    ? ErrorCatalog.Get(DexXErrorCode.AudioUnsupported).Explanation
                    : $"Audio stream detected ({audioCodecName})";
                audioActive = audioCodecId is not (ScrcpyConstants.CodecIdDisabled or ScrcpyConstants.CodecIdConfigError);
            }

            if (!audioActive)
            {
                CloseTcp(ref _audioTcp);
            }
        }

        ct.ThrowIfCancellationRequested();

        // Start video decoder
        await _videoDecoder.StartAsync(
            effectiveVideoCodec,
            (int)videoHeader.Width,
            (int)videoHeader.Height,
            config.DecoderPreference,
            ct).ConfigureAwait(false);

        ct.ThrowIfCancellationRequested();

        EffectiveConfig = new EffectiveStreamConfig
        {
            DeviceName = string.IsNullOrEmpty(deviceName) ? "Android Device" : deviceName,
            EnvironmentMode = config.EnvironmentMode,
            VideoCodec = ScrcpyConstants.CodecIdToName(videoHeader.CodecId).ToUpperInvariant(),
            VideoWidth = (int)videoHeader.Width,
            VideoHeight = (int)videoHeader.Height,
            RequestedMaxSize = config.MaxSize,
            RequestedBitRateBps = config.VideoBitRateBps,
            RequestedMaxFps = config.MaxFps,
            EffectiveDecoder = _videoDecoder.EffectiveDecoderName,
            IsHardwareDecoding = _videoDecoder.IsHardwareAccelerated,
            AudioStatus = audioStatus,
            AudioCodec = audioCodecName,
            AudioActive = audioActive,
            ControlActive = true
        };

        // Separate queues guarantee non-droppable UP/DOWN/KEY/RESET packets are NEVER evicted by mouse-move bursts.
        _priorityControlQueue = Channel.CreateUnbounded<byte[]>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false
        });
        _droppableControlQueue = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(64)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false
        });

        var isV5 = videoHeader.IsV5SessionProtocol;
        _videoLoopTask = Task.Run(() => RunVideoDemuxLoopAsync(videoStream, isV5, ct), ct);
        if (_audioTcp is not null && audioActive)
        {
            _audioLoopTask = Task.Run(() => RunAudioDemuxLoopAsync(_audioTcp.GetStream(), isV5, ct), ct);
        }

        var controlStream = _controlTcp.GetStream();
        _controlWriteTask = Task.Run(() => RunControlWriterLoopAsync(controlStream, _priorityControlQueue.Reader, _droppableControlQueue.Reader, ct), ct);
        _deviceMsgReadTask = Task.Run(() => RunDeviceMessageReaderLoopAsync(controlStream, ct), ct);

        if (config.TurnScreenOffOnStart)
        {
            EnqueueControlMessage(ScrcpyControlMessageSerializer.SerializeSetDisplayPower(false));
        }

        _logger?.Log(LogSeverity.Info, "Stream", $"Live stream active: {EffectiveConfig.DeviceName} {EffectiveConfig.VideoWidth}x{EffectiveConfig.VideoHeight} {EffectiveConfig.VideoCodec}");
        StreamStarted?.Invoke(this, EffectiveConfig);
    }

    public bool EnqueueControlMessage(byte[] serializedMessage)
    {
        if (serializedMessage.Length == 0)
        {
            return false;
        }

        if (ScrcpyControlMessageSerializer.IsDroppable(serializedMessage))
        {
            var dq = _droppableControlQueue;
            return dq is not null && dq.Writer.TryWrite(serializedMessage);
        }

        var pq = _priorityControlQueue;
        return pq is not null && pq.Writer.TryWrite(serializedMessage);
    }

    public async Task StopAsync()
    {
        var cts = _sessionCts;
        _sessionCts = null;
        if (cts is not null)
        {
            await cts.CancelAsync().ConfigureAwait(false);
        }

        _priorityControlQueue?.Writer.TryComplete();
        _priorityControlQueue = null;
        _droppableControlQueue?.Writer.TryComplete();
        _droppableControlQueue = null;

        CloseTcp(ref _videoTcp);
        CloseTcp(ref _audioTcp);
        CloseTcp(ref _controlTcp);

        _audioDecoder?.Stop();
        await _videoDecoder.StopAsync().ConfigureAwait(false);

        if (_serverProcess is not null)
        {
            _serverProcess.KillTree();
            _serverProcess.Dispose();
            _serverProcess = null;
        }

        if (_activeSerial is not null && _activeForwardPort > 0)
        {
            await _adbClient.RemoveForwardAsync(_activeSerial, _activeForwardPort).ConfigureAwait(false);
        }

        _activeSerial = null;
        _activeForwardPort = 0;

        var tasks = new[] { _videoLoopTask, _audioLoopTask, _controlWriteTask, _deviceMsgReadTask, _serverStderrTask, _serverStdoutTask }
            .Where(t => t is not null)
            .Cast<Task>()
            .ToArray();

        if (tasks.Length > 0)
        {
            try
            {
                await Task.WhenAny(Task.WhenAll(tasks), Task.Delay(TimeSpan.FromSeconds(2))).ConfigureAwait(false);
            }
            catch
            {
            }
        }

        _videoLoopTask = null;
        _audioLoopTask = null;
        _controlWriteTask = null;
        _deviceMsgReadTask = null;
        _serverStderrTask = null;
        _serverStdoutTask = null;
        EffectiveConfig = null;
        cts?.Dispose();
    }

    private async Task RunVideoDemuxLoopAsync(Stream stream, bool isV5Protocol, CancellationToken ct)
    {
        var merger = new ConfigPacketMerger();
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var packet = await ScrcpyStreamDemuxer.ReadPacketAsync(stream, ct, isV5Protocol).ConfigureAwait(false);
                if (packet is null)
                {
                    if (!ct.IsCancellationRequested)
                    {
                        Disconnected?.Invoke(this, "Video stream ended (device disconnected or server exited).");
                    }

                    break;
                }

                // v5.x explicit session resize/rotation notification packet (12 bytes, no payload).
                if (packet.IsSessionResize)
                {
                    if (EffectiveConfig is not null && _activeConfig is not null &&
                        packet.SessionWidth > 0 && packet.SessionHeight > 0 &&
                        (packet.SessionWidth != EffectiveConfig.VideoWidth || packet.SessionHeight != EffectiveConfig.VideoHeight))
                    {
                        _logger?.Log(LogSeverity.Info, "Stream", $"Session resize detected (v5): {EffectiveConfig.VideoWidth}x{EffectiveConfig.VideoHeight} -> {packet.SessionWidth}x{packet.SessionHeight}");
                        await _videoDecoder.StartAsync(_effectiveVideoCodec, packet.SessionWidth, packet.SessionHeight, _activeConfig.DecoderPreference, ct).ConfigureAwait(false);
                        EffectiveConfig = EffectiveConfig with
                        {
                            VideoWidth = packet.SessionWidth,
                            VideoHeight = packet.SessionHeight,
                            EffectiveDecoder = _videoDecoder.EffectiveDecoderName,
                            IsHardwareDecoding = _videoDecoder.IsHardwareAccelerated
                        };
                        VideoSizeChanged?.Invoke(this, (packet.SessionWidth, packet.SessionHeight));
                    }

                    continue;
                }

                // Detect portrait <-> landscape rotation from H.264 SPS config packets and restart decoder seamlessly.
                if (packet.IsConfig &&
                    _effectiveVideoCodec == VideoCodecOption.H264 &&
                    EffectiveConfig is not null &&
                    _activeConfig is not null &&
                    H264SpsParser.TryParseResolution(packet.Payload, out var newW, out var newH) &&
                    (newW != EffectiveConfig.VideoWidth || newH != EffectiveConfig.VideoHeight))
                {
                    _logger?.Log(LogSeverity.Info, "Stream", $"Dynamic orientation/resolution change detected: {EffectiveConfig.VideoWidth}x{EffectiveConfig.VideoHeight} -> {newW}x{newH}");
                    await _videoDecoder.StartAsync(_effectiveVideoCodec, newW, newH, _activeConfig.DecoderPreference, ct).ConfigureAwait(false);
                    EffectiveConfig = EffectiveConfig with
                    {
                        VideoWidth = newW,
                        VideoHeight = newH,
                        EffectiveDecoder = _videoDecoder.EffectiveDecoderName,
                        IsHardwareDecoding = _videoDecoder.IsHardwareAccelerated
                    };
                    VideoSizeChanged?.Invoke(this, (newW, newH));
                }

                var merged = merger.Merge(packet);
                if (merged is null)
                {
                    continue;
                }

                _recorder?.PushEncodedPacket(merged);
                await _videoDecoder.PushEncodedPacketAsync(merged, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException or EndOfStreamException)
        {
            if (!ct.IsCancellationRequested)
            {
                _logger?.Log(LogSeverity.Warning, "Stream", "Video stream interrupted.", exception: ex);
                Disconnected?.Invoke(this, "Video connection lost.");
            }
        }
        catch (Exception ex)
        {
            _logger?.Log(LogSeverity.Error, "Stream", "Video demux loop error.", exception: ex);
            StreamError?.Invoke(this, (DexXErrorCode.StreamDisconnected, ex.Message));
        }
    }

    private async Task RunAudioDemuxLoopAsync(Stream stream, bool isV5Protocol, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var packet = await ScrcpyStreamDemuxer.ReadPacketAsync(stream, ct, isV5Protocol).ConfigureAwait(false);
                if (packet is null)
                {
                    break;
                }

                if (!packet.IsConfig)
                {
                    _audioDecoder?.PushPacket(packet.Payload);
                }
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException or EndOfStreamException)
        {
            _logger?.Log(LogSeverity.Debug, "Audio", "Audio stream closed.", exception: ex);
        }
    }

    private static async Task RunControlWriterLoopAsync(
        Stream controlStream,
        ChannelReader<byte[]> priorityReader,
        ChannelReader<byte[]> droppableReader,
        CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                // Always drain priority (UP/DOWN/KEY/RESET) messages first.
                while (priorityReader.TryRead(out var pMsg))
                {
                    await controlStream.WriteAsync(pMsg, ct).ConfigureAwait(false);
                    await controlStream.FlushAsync(ct).ConfigureAwait(false);
                }

                if (droppableReader.TryRead(out var dMsg))
                {
                    await controlStream.WriteAsync(dMsg, ct).ConfigureAwait(false);
                    await controlStream.FlushAsync(ct).ConfigureAwait(false);
                    continue;
                }

                var pWait = priorityReader.WaitToReadAsync(ct).AsTask();
                var dWait = droppableReader.WaitToReadAsync(ct).AsTask();
                var finished = await Task.WhenAny(pWait, dWait).ConfigureAwait(false);
                if (finished == pWait && !await pWait.ConfigureAwait(false) && !await dWait.ConfigureAwait(false))
                {
                    break;
                }
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException)
        {
        }
    }

    private async Task RunDeviceMessageReaderLoopAsync(Stream controlStream, CancellationToken ct)
    {
        var readBuf = new byte[8192];
        var pending = new List<byte>();

        try
        {
            while (!ct.IsCancellationRequested)
            {
                var read = await controlStream.ReadAsync(readBuf, ct).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                pending.AddRange(readBuf.AsSpan(0, read).ToArray());

                if (!ProcessPendingDeviceMessages(pending))
                {
                    return;
                }
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException)
        {
        }
    }

    private bool ProcessPendingDeviceMessages(List<byte> pending)
    {
        while (pending.Count > 0)
        {
            var span = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(pending);
            var consumed = ScrcpyDeviceMessageDeserializer.TryDeserialize(span, out var msg);
            if (consumed < 0)
            {
                _logger?.Log(LogSeverity.Warning, "Stream", "Unknown device message received; stopping device message reader.");
                return false;
            }

            if (consumed == 0)
            {
                break;
            }

            pending.RemoveRange(0, consumed);
            if (msg is not null)
            {
                DeviceMessageReceived?.Invoke(this, msg);
            }
        }

        return true;
    }

    private async Task MonitorServerOutputAsync(Stream stream, string streamName, CancellationToken ct)
    {
        try
        {
            using var reader = new StreamReader(stream);
            while (!ct.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                if (line is null)
                {
                    break;
                }

                if (!string.IsNullOrWhiteSpace(line))
                {
                    _recentServerLogs.Enqueue(line);
                    while (_recentServerLogs.Count > 25)
                    {
                        _recentServerLogs.TryDequeue(out _);
                    }

                    _logger?.Log(
                        line.Contains("ERROR", StringComparison.OrdinalIgnoreCase) || line.Contains("Exception", StringComparison.Ordinal)
                            ? LogSeverity.Error
                            : LogSeverity.Info,
                        $"scrcpy-server/{streamName}",
                        line);

                    if (line.Contains("does not match the client", StringComparison.OrdinalIgnoreCase))
                    {
                        StreamError?.Invoke(this, (DexXErrorCode.ScrcpyVersionMismatch, line));
                    }
                    else if (line.Contains("ERROR:", StringComparison.Ordinal) && !IsConnected)
                    {
                        StreamError?.Invoke(this, (DexXErrorCode.ScrcpyServerFailedToStart, line));
                    }
                }
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException)
        {
        }
    }

    private string FormatRecentServerError()
    {
        var lines = _recentServerLogs.ToArray();
        if (lines.Length == 0)
        {
            return "No output captured from scrcpy-server.";
        }

        var important = lines
            .Where(l => l.Contains("ERROR", StringComparison.OrdinalIgnoreCase)
                        || l.Contains("Exception", StringComparison.Ordinal)
                        || l.Contains("Error", StringComparison.Ordinal)
                        || l.Contains("does not match", StringComparison.OrdinalIgnoreCase)
                        || l.Contains("Caused by:", StringComparison.Ordinal))
            .TakeLast(4)
            .ToArray();

        return string.Join(" | ", important.Length > 0 ? important : lines.TakeLast(4));
    }

    private async Task<TcpClient> ConnectAndReadDummyByteAsync(
        IPAddress host,
        int port,
        bool expectDummyByte,
        TimeSpan timeout,
        CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + timeout;
        Exception? lastError = null;
        var eofRetries = 0;

        while (DateTime.UtcNow < deadline && !ct.IsCancellationRequested)
        {
            if (_serverProcess is { HasExited: true })
            {
                await Task.Delay(250, ct).ConfigureAwait(false);
                var details = FormatRecentServerError();
                throw new DexXException(
                    DexXErrorCode.ScrcpyServerFailedToStart,
                    $"scrcpy-server exited before streaming started. {details}",
                    lastError);
            }

            var tcp = new TcpClient { NoDelay = true };
            try
            {
                await tcp.ConnectAsync(host, port, ct).ConfigureAwait(false);
                if (!expectDummyByte)
                {
                    return tcp;
                }

                // Wait briefly per attempt for the server dummy byte; adb forward sends EOF immediately
                // if the abstract socket on Android is not listening yet.
                using var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                readCts.CancelAfter(TimeSpan.FromSeconds(2));
                await ScrcpyStreamDemuxer.ReadDummyByteAsync(tcp.GetStream(), readCts.Token).ConfigureAwait(false);
                return tcp;
            }
            catch (Exception ex) when (ex is SocketException or EndOfStreamException or IOException)
            {
                lastError = ex;
                eofRetries++;
                tcp.Dispose();
                if (eofRetries % 10 == 0)
                {
                    _logger?.Log(LogSeverity.Debug, "Stream", $"Waiting for scrcpy-server dummy byte (attempt {eofRetries}): {ex.Message}");
                }

                await Task.Delay(120, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                tcp.Dispose();
                await Task.Delay(120, ct).ConfigureAwait(false);
            }
            catch
            {
                tcp.Dispose();
                throw;
            }
        }

        await Task.Delay(200, CancellationToken.None).ConfigureAwait(false);
        var tail = FormatRecentServerError();
        throw new DexXException(
            DexXErrorCode.ScrcpyServerFailedToStart,
            $"Could not connect to scrcpy server socket on port {port} after {eofRetries} attempt(s): {lastError?.Message}. {tail}",
            lastError);
    }

    private static int AllocateFreeTcpPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static void CloseTcp(ref TcpClient? client)
    {
        if (client is null)
        {
            return;
        }

        try { client.Close(); } catch { }
        try { client.Dispose(); } catch { }
        client = null;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        StopAsync().GetAwaiter().GetResult();
    }
}
