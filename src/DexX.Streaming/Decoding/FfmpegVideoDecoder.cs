using System.Diagnostics;
using System.Threading.Channels;
using DexX.Core.Interfaces;
using DexX.Core.Models;
using DexX.Device.Discovery;

namespace DexX.Streaming.Decoding;

/// <summary>
/// Isolated FFmpeg subprocess video decoder supporting hardware acceleration probing
/// (d3d11va, dxva2, qsv, cuda) with startup &amp; runtime software fallback, 3-slot BGRA pool,
/// accurate drop accounting, sliding-window FPS/bitrate, and bounded shutdown.
/// </summary>
public sealed class FfmpegVideoDecoder : IVideoDecoder
{
    private const int BufferPoolCount = 3;
    private const int EncodedQueueCapacity = 24;

    private readonly IProcessRunner _processRunner;
    private readonly Func<string?> _customFfmpegPathProvider;
    private readonly ILoggerService? _logger;

    private IProcessHandle? _ffmpegProcess;
    private CancellationTokenSource? _cts;
    private Task? _readFramesTask;
    private Task? _readStderrTask;
    private Task? _writePacketsTask;
    private Channel<byte[]>? _encodedQueue;

    // 3-slot reusable pool prevents mid-frame tearing while WPF runs WritePixels (FR-052).
    private byte[][] _bufferPool = Array.Empty<byte[]>();
    private int _poolIndex;
    private long _sequenceNumber;
    private long _framesDecoded;
    private long _framesDropped;
    private int _receivedAnyOutputFrame;
    private int _fallbackInProgress;
    private VideoCodecOption _activeCodec;
    private string? _activeFfmpegPath;

    private readonly Stopwatch _statsClock = new();
    private readonly Queue<double> _recentFrameTimesMs = new();
    private readonly Queue<(double TimeMs, int Bytes)> _recentEncodedBytes = new();
    private readonly object _statsLock = new();

    private int _width;
    private int _height;
    private long _lastKeyframeResetRequestMs;

    public string EffectiveDecoderName { get; private set; } = "Not started";
    public bool IsHardwareAccelerated { get; private set; }
    public bool IsRunning => _ffmpegProcess is { HasExited: false };

    public long FramesDecoded => Interlocked.Read(ref _framesDecoded);
    public long FramesDropped => Interlocked.Read(ref _framesDropped);
    public int QueueDepth => _encodedQueue?.Reader.Count ?? 0;

    public event EventHandler<VideoFrameData>? FrameDecoded;
    public event EventHandler<string>? DecoderError;
    public event EventHandler<string>? DecoderFallbackOccurred;
    public event EventHandler? KeyframeResetRequested;

    public FfmpegVideoDecoder(
        IProcessRunner processRunner,
        Func<string?> customFfmpegPathProvider,
        ILoggerService? logger = null)
    {
        _processRunner = processRunner;
        _customFfmpegPathProvider = customFfmpegPathProvider;
        _logger = logger;
    }

    public async Task<IReadOnlyList<string>> ProbeHardwareAcceleratorsAsync(string ffmpegPath, CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await _processRunner.RunAsync(ffmpegPath, new[] { "-hide_banner", "-hwaccels" }, TimeSpan.FromSeconds(5), cancellationToken)
                .ConfigureAwait(false);
            if (!result.IsSuccess)
            {
                return Array.Empty<string>();
            }

            return result.StandardOutput
                .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(l => l.Trim().ToLowerInvariant())
                .Where(l => !l.StartsWith("hardware acceleration", StringComparison.Ordinal) && l.Length > 0)
                .ToArray();
        }
        catch (Exception ex)
        {
            _logger?.Log(LogSeverity.Debug, "Decoder", "Failed to probe FFmpeg hwaccels.", exception: ex);
            return Array.Empty<string>();
        }
    }

    public async Task<string?> GetFfmpegVersionAsync(CancellationToken cancellationToken = default)
    {
        var path = ToolLocator.FindFfmpeg(_customFfmpegPathProvider());
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        try
        {
            var result = await _processRunner.RunAsync(path, new[] { "-version" }, TimeSpan.FromSeconds(5), cancellationToken)
                .ConfigureAwait(false);
            return result.IsSuccess
                ? result.StandardOutput.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim()
                : null;
        }
        catch (Exception ex)
        {
            _logger?.Log(LogSeverity.Debug, "Decoder", "Failed to query FFmpeg version.", exception: ex);
            return null;
        }
    }

    public async Task StartAsync(
        VideoCodecOption codec,
        int width,
        int height,
        DecoderPreference preference,
        CancellationToken cancellationToken = default)
    {
        await StopAsync().ConfigureAwait(false);

        var ffmpegPath = ToolLocator.FindFfmpeg(_customFfmpegPathProvider());
        if (string.IsNullOrEmpty(ffmpegPath))
        {
            throw new DexXException(DexXErrorCode.FfmpegMissing);
        }

        _activeFfmpegPath = ffmpegPath;
        _activeCodec = codec;
        _width = Math.Max(16, width);
        _height = Math.Max(16, height);

        var frameByteCount = checked(_width * _height * 4);
        _bufferPool = new byte[BufferPoolCount][];
        for (var i = 0; i < BufferPoolCount; i++)
        {
            _bufferPool[i] = new byte[frameByteCount];
        }

        _poolIndex = 0;
        Interlocked.Exchange(ref _sequenceNumber, 0);
        Interlocked.Exchange(ref _framesDecoded, 0);
        Interlocked.Exchange(ref _framesDropped, 0);
        Interlocked.Exchange(ref _receivedAnyOutputFrame, 0);
        Interlocked.Exchange(ref _fallbackInProgress, 0);
        _lastKeyframeResetRequestMs = 0;
        lock (_statsLock)
        {
            _recentFrameTimesMs.Clear();
            _recentEncodedBytes.Clear();
        }

        _statsClock.Restart();

        var hwaccel = await ResolveHwAccelAsync(ffmpegPath, preference, cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrEmpty(hwaccel))
        {
            try
            {
                StartFfmpegPipeline(ffmpegPath, codec, hwaccel);
                await Task.Delay(120, cancellationToken).ConfigureAwait(false);
                if (_ffmpegProcess is { HasExited: false })
                {
                    EffectiveDecoderName = $"FFmpeg ({hwaccel})";
                    IsHardwareAccelerated = true;
                    _logger?.Log(LogSeverity.Info, "Decoder", $"Video decoder started: {EffectiveDecoderName} {_width}x{_height}");
                    return;
                }

                _logger?.Log(LogSeverity.Warning, "Decoder", $"Hardware decoder '{hwaccel}' exited immediately; falling back to software.");
                await StopAsync().ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger?.Log(LogSeverity.Warning, "Decoder", $"Hardware decoder '{hwaccel}' failed; falling back to software.", exception: ex);
                await StopAsync().ConfigureAwait(false);
            }
        }

        StartFfmpegPipeline(ffmpegPath, codec, hwaccel: null);
        EffectiveDecoderName = "FFmpeg (software CPU)";
        IsHardwareAccelerated = false;
        _logger?.Log(LogSeverity.Info, "Decoder", $"Video decoder started: {EffectiveDecoderName} {_width}x{_height}");
    }

    public ValueTask PushEncodedPacketAsync(ReadOnlyMemory<byte> packetData, CancellationToken cancellationToken = default)
    {
        var queue = _encodedQueue;
        if (queue is null || packetData.IsEmpty)
        {
            return ValueTask.CompletedTask;
        }

        var nowMs = _statsClock.Elapsed.TotalMilliseconds;
        lock (_statsLock)
        {
            _recentEncodedBytes.Enqueue((nowMs, packetData.Length));
            while (_recentEncodedBytes.Count > 0 && nowMs - _recentEncodedBytes.Peek().TimeMs > 2000.0)
            {
                _recentEncodedBytes.Dequeue();
            }
        }

        // Write with accurate DropOldest accounting via itemDropped callback on the channel.
        queue.Writer.TryWrite(packetData.ToArray());
        return ValueTask.CompletedTask;
    }

    public double? GetMeasuredFps()
    {
        lock (_statsLock)
        {
            var nowMs = _statsClock.Elapsed.TotalMilliseconds;
            while (_recentFrameTimesMs.Count > 0 && nowMs - _recentFrameTimesMs.Peek() > 2000.0)
            {
                _recentFrameTimesMs.Dequeue();
            }

            if (_recentFrameTimesMs.Count < 2)
            {
                return null;
            }

            var spanSec = (nowMs - _recentFrameTimesMs.Peek()) / 1000.0;
            return spanSec > 0.05 ? (_recentFrameTimesMs.Count - 1) / spanSec : null;
        }
    }

    public double? GetMeasuredBitrateMbps()
    {
        lock (_statsLock)
        {
            var nowMs = _statsClock.Elapsed.TotalMilliseconds;
            while (_recentEncodedBytes.Count > 0 && nowMs - _recentEncodedBytes.Peek().TimeMs > 2000.0)
            {
                _recentEncodedBytes.Dequeue();
            }

            if (_recentEncodedBytes.Count == 0)
            {
                return null;
            }

            var totalBytes = 0L;
            foreach (var item in _recentEncodedBytes)
            {
                totalBytes += item.Bytes;
            }

            var spanSec = Math.Max(0.25, (nowMs - _recentEncodedBytes.Peek().TimeMs) / 1000.0);
            return (totalBytes * 8.0) / spanSec / 1_000_000.0;
        }
    }

    public async Task StopAsync()
    {
        var cts = _cts;
        _cts = null;
        if (cts is not null)
        {
            await cts.CancelAsync().ConfigureAwait(false);
        }

        _encodedQueue?.Writer.TryComplete();
        _encodedQueue = null;

        var proc = _ffmpegProcess;
        _ffmpegProcess = null;
        if (proc is not null)
        {
            try { proc.StandardInput.Close(); } catch { }
            proc.KillTree();
            proc.Dispose();
        }

        var tasks = new[] { _writePacketsTask, _readFramesTask, _readStderrTask }
            .Where(t => t is not null)
            .Cast<Task>()
            .ToArray();

        if (tasks.Length > 0)
        {
            try
            {
                // Bounded wait prevents shutdown deadlocks if GPU driver hangs (FR-025).
                await Task.WhenAny(Task.WhenAll(tasks), Task.Delay(TimeSpan.FromSeconds(2))).ConfigureAwait(false);
            }
            catch
            {
            }
        }

        _writePacketsTask = null;
        _readFramesTask = null;
        _readStderrTask = null;
        cts?.Dispose();
    }

    private async Task<string?> ResolveHwAccelAsync(string ffmpegPath, DecoderPreference preference, CancellationToken ct)
    {
        if (preference == DecoderPreference.SoftwareOnly)
        {
            return null;
        }

        var available = await ProbeHardwareAcceleratorsAsync(ffmpegPath, ct).ConfigureAwait(false);
        if (available.Count == 0)
        {
            return null;
        }

        if (preference == DecoderPreference.AutoHardwareFirst)
        {
            var preferredOrder = OperatingSystem.IsWindows()
                ? new[] { "d3d11va", "dxva2", "qsv", "cuda" }
                : new[] { "vaapi", "cuda" };
            return preferredOrder.FirstOrDefault(p =>
                available.Contains(p) && (p != "vaapi" || !OperatingSystem.IsLinux() || HasAccessibleLinuxRenderNode()));
        }

        var requested = preference switch
        {
            DecoderPreference.D3D11Va => "d3d11va",
            DecoderPreference.Dxva2 => "dxva2",
            DecoderPreference.Qsv => "qsv",
            DecoderPreference.Cuda => "cuda",
            DecoderPreference.Vaapi => "vaapi",
            _ => null
        };

        if (requested is not null && available.Contains(requested))
        {
            if (requested == "vaapi" && OperatingSystem.IsLinux() && !HasAccessibleLinuxRenderNode())
            {
                _logger?.Log(LogSeverity.Warning, "Decoder", "VAAPI requested, but no readable /dev/dri/renderD* node is accessible. Falling back to software.");
                return null;
            }

            return requested;
        }

        _logger?.Log(LogSeverity.Warning, "Decoder", $"Requested hwaccel '{requested}' not advertised by FFmpeg ({string.Join(", ", available)}). Falling back to software.");
        return null;
    }

    private static bool HasAccessibleLinuxRenderNode()
    {
        try
        {
            if (!Directory.Exists("/dev/dri")) return false;
            foreach (var node in Directory.GetFiles("/dev/dri", "renderD*"))
            {
                try
                {
                    using var _ = File.Open(node, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    return true;
                }
                catch (UnauthorizedAccessException) { }
                catch (IOException) { }
            }
        }
        catch { }

        return false;
    }

    private void StartFfmpegPipeline(string ffmpegPath, VideoCodecOption codec, string? hwaccel)
    {
        var inputFormat = codec == VideoCodecOption.H265 ? "hevc" : "h264";
        var args = new List<string>
        {
            "-hide_banner",
            "-loglevel", "warning",
            "-fflags", "nobuffer",
            "-flags", "low_delay",
            "-probesize", "32",
            "-analyzeduration", "0"
        };

        if (!string.IsNullOrEmpty(hwaccel))
        {
            args.Add("-hwaccel");
            args.Add(hwaccel);
        }

        args.AddRange(new[]
        {
            "-f", inputFormat,
            "-i", "pipe:0",
            "-an",
            "-s", $"{_width}x{_height}",
            "-pix_fmt", "bgra",
            "-f", "rawvideo",
            "pipe:1"
        });

        _cts = new CancellationTokenSource();
        var ct = _cts.Token;

        _encodedQueue = Channel.CreateBounded<byte[]>(
            new BoundedChannelOptions(EncodedQueueCapacity)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
                SingleWriter = false
            },
            itemDropped: _ =>
            {
                Interlocked.Increment(ref _framesDropped);
                // Throttle RESET_VIDEO requests so we recover cleanly from reference-frame loss without flooding.
                var now = _statsClock.ElapsedMilliseconds;
                var prev = Interlocked.Read(ref _lastKeyframeResetRequestMs);
                if (now - prev > 1500 && Interlocked.CompareExchange(ref _lastKeyframeResetRequestMs, now, prev) == prev)
                {
                    KeyframeResetRequested?.Invoke(this, EventArgs.Empty);
                }
            });

        _ffmpegProcess = _processRunner.StartLongRunning(
            ffmpegPath,
            args,
            redirectStandardInput: true,
            redirectStandardOutput: true,
            redirectStandardError: true);

        _writePacketsTask = Task.Run(() => WritePacketsLoopAsync(_ffmpegProcess.StandardInput, _encodedQueue.Reader, ct), ct);
        _readFramesTask = Task.Run(() => ReadFramesLoopAsync(_ffmpegProcess.StandardOutput, ct), ct);
        _readStderrTask = Task.Run(() => ReadStderrLoopAsync(_ffmpegProcess.StandardError, ct), ct);
    }

    private async Task WritePacketsLoopAsync(Stream stdin, ChannelReader<byte[]> reader, CancellationToken ct)
    {
        try
        {
            await foreach (var packet in reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                await stdin.WriteAsync(packet, ct).ConfigureAwait(false);
                await stdin.FlushAsync(ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException)
        {
        }
    }

    private async Task ReadFramesLoopAsync(Stream stdout, CancellationToken ct)
    {
        var frameSize = _width * _height * 4;
        var stride = _width * 4;

        try
        {
            while (!ct.IsCancellationRequested)
            {
                var buffer = _bufferPool[_poolIndex];
                _poolIndex = (_poolIndex + 1) % BufferPoolCount;

                var offset = 0;
                while (offset < frameSize)
                {
                    var read = await stdout.ReadAsync(buffer.AsMemory(offset, frameSize - offset), ct).ConfigureAwait(false);
                    if (read == 0)
                    {
                        // Runtime HW fallback: if HW accel exited before outputting even 1 frame, retry in SW mode.
                        if (!ct.IsCancellationRequested &&
                            IsHardwareAccelerated &&
                            Volatile.Read(ref _receivedAnyOutputFrame) == 0 &&
                            Interlocked.Exchange(ref _fallbackInProgress, 1) == 0)
                        {
                            _ = Task.Run(FallbackToSoftwareAsync);
                        }

                        return;
                    }

                    offset += read;
                }

                Interlocked.Exchange(ref _receivedAnyOutputFrame, 1);
                var seq = Interlocked.Increment(ref _sequenceNumber);
                Interlocked.Increment(ref _framesDecoded);

                var nowMs = _statsClock.Elapsed.TotalMilliseconds;
                lock (_statsLock)
                {
                    _recentFrameTimesMs.Enqueue(nowMs);
                }

                FrameDecoded?.Invoke(this, new VideoFrameData(
                    buffer,
                    _width,
                    _height,
                    stride,
                    seq,
                    (long)(nowMs * 1000.0)));
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException)
        {
        }
        catch (Exception ex)
        {
            _logger?.Log(LogSeverity.Error, "Decoder", "Video frame read loop failed.", exception: ex);
            DecoderError?.Invoke(this, ex.Message);
        }
    }

    private async Task FallbackToSoftwareAsync()
    {
        try
        {
            var prev = EffectiveDecoderName;
            _logger?.Log(LogSeverity.Warning, "Decoder", $"{prev} failed on first video frame; switching to software CPU decoder.");
            await StopAsync().ConfigureAwait(false);

            if (string.IsNullOrEmpty(_activeFfmpegPath))
            {
                return;
            }

            StartFfmpegPipeline(_activeFfmpegPath, _activeCodec, hwaccel: null);
            EffectiveDecoderName = "FFmpeg (software CPU)";
            IsHardwareAccelerated = false;
            DecoderFallbackOccurred?.Invoke(this, EffectiveDecoderName);
            KeyframeResetRequested?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            _logger?.Log(LogSeverity.Error, "Decoder", "Software fallback decoder failed to start.", exception: ex);
            DecoderError?.Invoke(this, ex.Message);
        }
    }

    private async Task ReadStderrLoopAsync(Stream stderr, CancellationToken ct)
    {
        try
        {
            using var reader = new StreamReader(stderr);
            while (!ct.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                if (line is null)
                {
                    break;
                }

                if (!string.IsNullOrWhiteSpace(line))
                {
                    _logger?.Log(LogSeverity.Debug, "FFmpeg", line);
                }
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException)
        {
        }
    }

    public void Dispose()
    {
        StopAsync().GetAwaiter().GetResult();
    }
}
