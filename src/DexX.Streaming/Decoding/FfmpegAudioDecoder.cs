using System.Threading.Channels;
using DexX.Core.Interfaces;
using DexX.Core.Models;
using DexX.Device.Discovery;
using DexX.Streaming.Protocol;

namespace DexX.Streaming.Decoding;

/// <summary>
/// Decodes scrcpy audio stream packets (Opus, AAC, FLAC, or RAW s16le PCM) into 48 kHz stereo PCM
/// and forwards to an injected <see cref="IAudioSink"/>. Handles unsupported audio gracefully.
/// </summary>
public sealed class FfmpegAudioDecoder : IDisposable
{
    public const int OutputSampleRate = 48000;
    public const int OutputChannels = 2;
    public const int OutputBitsPerSample = 16;

    private readonly IProcessRunner _processRunner;
    private readonly Func<string?> _customFfmpegPathProvider;
    private readonly IAudioSink? _audioSink;
    private readonly ILoggerService? _logger;

    private IProcessHandle? _ffmpeg;
    private CancellationTokenSource? _cts;
    private Channel<byte[]>? _queue;
    private Task? _writeTask;
    private Task? _readTask;
    private bool _isRawMode;

    public bool IsActive { get; private set; }
    public string StatusText { get; private set; } = "Audio idle.";

    public FfmpegAudioDecoder(
        IProcessRunner processRunner,
        Func<string?> customFfmpegPathProvider,
        IAudioSink? audioSink,
        ILoggerService? logger = null)
    {
        _processRunner = processRunner;
        _customFfmpegPathProvider = customFfmpegPathProvider;
        _audioSink = audioSink;
        _logger = logger;
    }

    public void Start(uint scrcpyAudioCodecId)
    {
        Stop();

        if (_audioSink is null)
        {
            StatusText = "No desktop audio playback sink available on this platform.";
            IsActive = false;
            return;
        }

        if (scrcpyAudioCodecId == ScrcpyConstants.CodecIdDisabled)
        {
            StatusText = "Audio capture disabled or unsupported by the Android device (Android 11+ required).";
            IsActive = false;
            return;
        }

        if (scrcpyAudioCodecId == ScrcpyConstants.CodecIdConfigError)
        {
            StatusText = "Device reported an audio encoder configuration error. Video streaming remains active.";
            IsActive = false;
            return;
        }

        if (scrcpyAudioCodecId == ScrcpyConstants.CodecIdRaw)
        {
            _isRawMode = true;
            _audioSink.Start(OutputSampleRate, OutputChannels, OutputBitsPerSample);
            IsActive = true;
            StatusText = "Streaming raw PCM audio (48 kHz stereo).";
            return;
        }

        var format = scrcpyAudioCodecId switch
        {
            ScrcpyConstants.CodecIdOpus => "opus",
            ScrcpyConstants.CodecIdAac => "aac",
            ScrcpyConstants.CodecIdFlac => "flac",
            _ => null
        };

        if (format is null)
        {
            StatusText = $"Unsupported audio codec 0x{scrcpyAudioCodecId:X8}. Video streaming remains active.";
            IsActive = false;
            return;
        }

        var ffmpegPath = ToolLocator.FindFfmpeg(_customFfmpegPathProvider());
        if (string.IsNullOrEmpty(ffmpegPath))
        {
            StatusText = "FFmpeg not found; audio disabled. Video streaming remains active.";
            IsActive = false;
            return;
        }

        _isRawMode = false;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _queue = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(32)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false
        });

        var args = new[]
        {
            "-hide_banner",
            "-loglevel", "error",
            "-fflags", "nobuffer",
            "-flags", "low_delay",
            "-f", format,
            "-i", "pipe:0",
            "-ar", OutputSampleRate.ToString(),
            "-ac", OutputChannels.ToString(),
            "-f", "s16le",
            "pipe:1"
        };

        _audioSink.Start(OutputSampleRate, OutputChannels, OutputBitsPerSample);
        _ffmpeg = _processRunner.StartLongRunning(ffmpegPath, args, redirectStandardInput: true, redirectStandardOutput: true, redirectStandardError: true);
        _writeTask = Task.Run(() => WriteLoopAsync(_ffmpeg.StandardInput, _queue.Reader, ct), ct);
        _readTask = Task.Run(() => ReadLoopAsync(_ffmpeg.StandardOutput, ct), ct);

        IsActive = true;
        StatusText = $"Audio active ({format.ToUpperInvariant()} -> 48 kHz PCM).";
        _logger?.Log(LogSeverity.Info, "Audio", StatusText);
    }

    public void PushPacket(byte[] packetBytes)
    {
        if (!IsActive || packetBytes.Length == 0)
        {
            return;
        }

        if (_isRawMode)
        {
            _audioSink?.WritePcm(packetBytes);
            return;
        }

        _queue?.Writer.TryWrite(packetBytes);
    }

    public void Stop()
    {
        IsActive = false;
        _cts?.Cancel();
        _queue?.Writer.TryComplete();
        _queue = null;

        if (_ffmpeg is not null)
        {
            try { _ffmpeg.StandardInput.Close(); } catch { }
            _ffmpeg.KillTree();
            _ffmpeg.Dispose();
            _ffmpeg = null;
        }

        var tasks = new[] { _writeTask, _readTask }.Where(t => t is not null).Cast<Task>().ToArray();
        if (tasks.Length > 0)
        {
            try { Task.WhenAny(Task.WhenAll(tasks), Task.Delay(TimeSpan.FromSeconds(1))).GetAwaiter().GetResult(); } catch { }
        }

        _audioSink?.Stop();
        _cts?.Dispose();
        _cts = null;
        _writeTask = null;
        _readTask = null;
        StatusText = "Audio stopped.";
    }

    private static async Task WriteLoopAsync(Stream stdin, ChannelReader<byte[]> reader, CancellationToken ct)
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

    private async Task ReadLoopAsync(Stream stdout, CancellationToken ct)
    {
        var buffer = new byte[4096];
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var read = await stdout.ReadAsync(buffer, ct).ConfigureAwait(false);
                if (read <= 0)
                {
                    break;
                }

                _audioSink?.WritePcm(buffer.AsSpan(0, read));
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException)
        {
        }
    }

    public void Dispose() => Stop();
}
