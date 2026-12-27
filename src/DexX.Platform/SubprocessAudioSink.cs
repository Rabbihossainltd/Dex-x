using System.Buffers;
using DexX.Core.Interfaces;
using DexX.Core.Models;
using DexX.Device.Discovery;

namespace DexX.Platform;

public sealed record LinuxAudioBackendInfo(string ToolName, string ExecutablePath, string[] Arguments);

/// <summary>
/// Cross-platform Linux audio sink implementing IAudioSink with zero native NuGet dependencies.
/// Runtime probes PipeWire (pw-play), PulseAudio (paplay), then ALSA (aplay).
/// Falls back cleanly without interrupting video if no audio daemon is available.
/// </summary>
public sealed class SubprocessAudioSink : IAudioSink
{
    private readonly IProcessRunner _processRunner;
    private readonly ILoggerService? _logger;
    private readonly object _lock = new();
    private IProcessHandle? _player;
    private LinuxAudioBackendInfo? _backend;
    private double _volume = 0.85;
    private bool _isMuted;
    private bool _disposed;

    public string BackendName => _backend is null ? "Unavailable" : _backend.ToolName;
    public bool IsActive => IsPlaying;
    public string StatusText => IsPlaying
        ? $"Playing via {BackendName}"
        : (DetectBestBackend() is { } b ? $"Ready ({b.ToolName})" : "Unavailable (install PipeWire pw-play, PulseAudio paplay, or ALSA aplay)");

    public double Volume
    {
        get => _volume;
        set => _volume = Math.Clamp(value, 0.0, 1.0);
    }

    public bool IsMuted
    {
        get => _isMuted;
        set => _isMuted = value;
    }

    public bool IsPlaying
    {
        get
        {
            lock (_lock)
            {
                return _player is { HasExited: false };
            }
        }
    }

    public SubprocessAudioSink(IProcessRunner processRunner, ILoggerService? logger = null)
    {
        _processRunner = processRunner;
        _logger = logger;
    }

    public static LinuxAudioBackendInfo? DetectBestBackend(int sampleRate = 48000, int channels = 2)
    {
        if (!OperatingSystem.IsLinux())
        {
            return null;
        }

        // PipeWire native client (preferred on modern Ubuntu/Debian/Fedora/Arch)
        var pwPlay = ToolLocator.FindExecutable(null, "pw-play");
        if (pwPlay is not null)
        {
            return new LinuxAudioBackendInfo("PipeWire (pw-play)", pwPlay, new[]
            {
                "--format", "s16",
                "--rate", sampleRate.ToString(),
                "--channels", channels.ToString(),
                "--latency", "40ms",
                "-"
            });
        }

        // PulseAudio (also works via pipewire-pulse compatibility layer)
        var paPlay = ToolLocator.FindExecutable(null, "paplay");
        if (paPlay is not null)
        {
            return new LinuxAudioBackendInfo("PulseAudio (paplay)", paPlay, new[]
            {
                "--raw",
                "--format=s16le",
                $"--rate={sampleRate}",
                $"--channels={channels}",
                "--latency-msec=60"
            });
        }

        // ALSA direct fallback
        var aPlay = ToolLocator.FindExecutable(null, "aplay");
        if (aPlay is not null)
        {
            return new LinuxAudioBackendInfo("ALSA (aplay)", aPlay, new[]
            {
                "-q",
                "-t", "raw",
                "-f", "S16_LE",
                "-r", sampleRate.ToString(),
                "-c", channels.ToString(),
                "-"
            });
        }

        return null;
    }

    public void Start(int sampleRate, int channels, int bitsPerSample)
    {
        Stop();
        if (bitsPerSample != 16)
        {
            _logger?.Log(LogSeverity.Warning, "Audio", $"Linux subprocess sink expects 16-bit PCM; got {bitsPerSample}-bit.");
            return;
        }

        var backend = DetectBestBackend(sampleRate, channels);
        if (backend is null)
        {
            _logger?.Log(LogSeverity.Warning, "Audio", "No Linux audio playback utility found (pw-play, paplay, or aplay). Video streaming continues without audio.");
            return;
        }

        try
        {
            lock (_lock)
            {
                _backend = backend;
                _player = _processRunner.StartLongRunning(
                    backend.ExecutablePath,
                    backend.Arguments,
                    redirectStandardInput: true,
                    redirectStandardOutput: false,
                    redirectStandardError: true);
            }

            _logger?.Log(LogSeverity.Info, "Audio", $"Linux audio sink started via {backend.ToolName} ({sampleRate} Hz, {channels} ch).");
        }
        catch (Exception ex)
        {
            _logger?.Log(LogSeverity.Warning, "Audio", $"Failed to start Linux audio backend '{backend.ToolName}'. Video continues without audio.", exception: ex);
            Stop();
        }
    }

    public void WritePcm(ReadOnlySpan<byte> pcmBytes)
    {
        if (_disposed || pcmBytes.IsEmpty)
        {
            return;
        }

        IProcessHandle? player;
        lock (_lock)
        {
            player = _player;
        }

        if (player is null || player.HasExited)
        {
            return;
        }

        var gain = _isMuted ? 0.0 : _volume;
        var rented = ArrayPool<byte>.Shared.Rent(pcmBytes.Length);
        try
        {
            pcmBytes.CopyTo(rented.AsSpan(0, pcmBytes.Length));
            if (Math.Abs(gain - 1.0) > 0.005)
            {
                ApplyVolumeS16Le(rented.AsSpan(0, pcmBytes.Length), gain);
            }

            player.StandardInput.Write(rented, 0, pcmBytes.Length);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // Audio daemon disconnected or restarted — stop gracefully without breaking video.
            _logger?.Log(LogSeverity.Warning, "Audio", "Audio playback pipe closed.", exception: ex);
            Stop();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    private static void ApplyVolumeS16Le(Span<byte> buffer, double gain)
    {
        var count = buffer.Length & ~1;
        for (var i = 0; i < count; i += 2)
        {
            var sample = (short)(buffer[i] | (buffer[i + 1] << 8));
            var scaled = Math.Clamp((int)Math.Round(sample * gain), short.MinValue, short.MaxValue);
            buffer[i] = (byte)(scaled & 0xFF);
            buffer[i + 1] = (byte)((scaled >> 8) & 0xFF);
        }
    }

    public void Stop()
    {
        IProcessHandle? player;
        lock (_lock)
        {
            player = _player;
            _player = null;
        }

        if (player is not null)
        {
            try { player.StandardInput.Close(); } catch { }
            try { player.KillTree(); } catch { }
            try { player.Dispose(); } catch { }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Stop();
    }
}
