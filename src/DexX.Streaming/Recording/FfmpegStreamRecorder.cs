using System.Diagnostics;
using System.Threading.Channels;
using DexX.Core.Interfaces;
using DexX.Core.Models;
using DexX.Device.Discovery;

namespace DexX.Streaming.Recording;

/// <summary>
/// Streams encoded H.264/H.265 packets directly to FFmpeg (-c copy) for low-overhead MKV/MP4 recording
/// without accumulating raw video frames in memory (FR-141..FR-144).
/// </summary>
public sealed class FfmpegStreamRecorder : IDisposable
{
    private readonly IProcessRunner _processRunner;
    private readonly Func<string?> _customFfmpegPathProvider;
    private readonly ILoggerService? _logger;

    private IProcessHandle? _ffmpeg;
    private Channel<byte[]>? _channel;
    private Task? _writerTask;
    private Task? _stderrTask;
    private CancellationTokenSource? _cts;
    private readonly Stopwatch _elapsed = new();
    private long _bytesWritten;

    public bool IsRecording => _ffmpeg is { HasExited: false };
    public string? OutputPath { get; private set; }
    public TimeSpan Elapsed => _elapsed.Elapsed;
    public long BytesWritten => Interlocked.Read(ref _bytesWritten);
    public event EventHandler<string>? RecordingError;

    public FfmpegStreamRecorder(
        IProcessRunner processRunner,
        Func<string?> customFfmpegPathProvider,
        ILoggerService? logger = null)
    {
        _processRunner = processRunner;
        _customFfmpegPathProvider = customFfmpegPathProvider;
        _logger = logger;
    }

    public void Start(string outputFilePath, VideoCodecOption codec)
    {
        if (IsRecording)
        {
            throw new DexXException(DexXErrorCode.RecordingFailed, "A recording session is already active.");
        }

        var ffmpegPath = ToolLocator.FindFfmpeg(_customFfmpegPathProvider());
        if (string.IsNullOrEmpty(ffmpegPath))
        {
            throw new DexXException(DexXErrorCode.FfmpegMissing, "FFmpeg is required for screen recording.");
        }

        var dir = Path.GetDirectoryName(outputFilePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var inputFormat = codec == VideoCodecOption.H265 ? "hevc" : "h264";
        var args = new List<string>
        {
            "-hide_banner",
            "-loglevel", "error",
            "-y",
            "-f", inputFormat,
            "-use_wallclock_as_timestamps", "1",
            "-i", "pipe:0",
            "-c:v", "copy"
        };

        if (outputFilePath.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase))
        {
            args.AddRange(new[] { "-movflags", "+faststart" });
        }

        args.Add(outputFilePath);

        OutputPath = outputFilePath;
        Interlocked.Exchange(ref _bytesWritten, 0);
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;

        _channel = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(64)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false
        });

        _ffmpeg = _processRunner.StartLongRunning(ffmpegPath, args, redirectStandardInput: true, redirectStandardOutput: false, redirectStandardError: true);
        _elapsed.Restart();
        _writerTask = Task.Run(() => WriteLoopAsync(_ffmpeg.StandardInput, _channel.Reader, ct), ct);
        _stderrTask = Task.Run(() => ReadStderrLoopAsync(_ffmpeg.StandardError, ct), ct);
        _logger?.Log(LogSeverity.Info, "Recording", $"Screen recording started -> {Path.GetFileName(outputFilePath)}");
    }

    private async Task ReadStderrLoopAsync(Stream stderr, CancellationToken ct)
    {
        try
        {
            using var reader = new StreamReader(stderr);
            while (!ct.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                if (line is null) break;
                if (!string.IsNullOrWhiteSpace(line))
                {
                    _logger?.Log(LogSeverity.Warning, "Recording", line);
                    RecordingError?.Invoke(this, line);
                }
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException)
        {
        }
    }

    public void PushEncodedPacket(ReadOnlyMemory<byte> packetBytes)
    {
        if (!IsRecording || _channel is null || packetBytes.IsEmpty)
        {
            return;
        }

        if (_channel.Writer.TryWrite(packetBytes.ToArray()))
        {
            Interlocked.Add(ref _bytesWritten, packetBytes.Length);
        }
    }

    public async Task<string?> StopAsync()
    {
        var path = OutputPath;
        _elapsed.Stop();

        _channel?.Writer.TryComplete();
        if (_writerTask is not null)
        {
            try
            {
                await _writerTask.ConfigureAwait(false);
            }
            catch (Exception)
            {
            }
        }

        if (_ffmpeg is not null)
        {
            try
            {
                _ffmpeg.StandardInput.Close();
                using var exitCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await _ffmpeg.WaitForExitAsync(exitCts.Token).ConfigureAwait(false);
            }
            catch (Exception)
            {
                _ffmpeg.KillTree();
            }
            finally
            {
                _ffmpeg.Dispose();
                _ffmpeg = null;
            }
        }

        _cts?.Dispose();
        _cts = null;
        _channel = null;
        _writerTask = null;
        _stderrTask = null;

        if (!string.IsNullOrEmpty(path))
        {
            _logger?.Log(LogSeverity.Info, "Recording", $"Screen recording saved: {Path.GetFileName(path)} ({BytesWritten} bytes, {Elapsed:mm\\:ss}).");
        }

        return path;
    }

    private static async Task WriteLoopAsync(Stream stdin, ChannelReader<byte[]> reader, CancellationToken ct)
    {
        try
        {
            await foreach (var packet in reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                await stdin.WriteAsync(packet, ct).ConfigureAwait(false);
            }

            await stdin.FlushAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException)
        {
        }
    }

    public void Dispose()
    {
        if (IsRecording)
        {
            StopAsync().GetAwaiter().GetResult();
        }
    }
}
