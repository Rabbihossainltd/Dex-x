using DexX.Core.Interfaces;
using DexX.Core.Models;
using NAudio.Wave;

namespace DexX.App.Audio;

/// <summary>
/// Windows audio playback sink backed by NAudio WaveOutEvent with a bounded buffer
/// (discards oldest samples on overflow to avoid latency drift, FR-100..FR-103).
/// </summary>
public sealed class NAudioAudioSink : IAudioSink
{
    private readonly ILoggerService? _logger;
    private readonly object _lock = new();
    private WaveOutEvent? _waveOut;
    private BufferedWaveProvider? _buffer;
    private double _volume = 0.85;
    private bool _muted;

    public bool IsActive { get; private set; }
    public string StatusText { get; private set; } = "Audio stopped.";

    public double Volume
    {
        get => _volume;
        set
        {
            _volume = Math.Clamp(value, 0.0, 1.0);
            ApplyVolume();
        }
    }

    public bool IsMuted
    {
        get => _muted;
        set
        {
            _muted = value;
            ApplyVolume();
        }
    }

    public NAudioAudioSink(ILoggerService? logger = null)
    {
        _logger = logger;
    }

    public void Start(int sampleRate, int channels, int bitsPerSample)
    {
        lock (_lock)
        {
            StopLocked();
            try
            {
                var format = new WaveFormat(sampleRate, bitsPerSample, channels);
                _buffer = new BufferedWaveProvider(format)
                {
                    BufferDuration = TimeSpan.FromMilliseconds(250),
                    DiscardOnBufferOverflow = true,
                    ReadFully = true
                };

                _waveOut = new WaveOutEvent { DesiredLatency = 80, NumberOfBuffers = 3 };
                _waveOut.Init(_buffer);
                ApplyVolumeLocked();
                _waveOut.Play();
                IsActive = true;
                StatusText = $"Playing ({sampleRate} Hz, {channels}ch)";
            }
            catch (Exception ex)
            {
                IsActive = false;
                StatusText = $"Audio output device error: {ex.Message}";
                _logger?.Log(LogSeverity.Warning, "Audio", StatusText, exception: ex);
                StopLocked();
            }
        }
    }

    public void WritePcm(ReadOnlySpan<byte> pcmBytes)
    {
        if (pcmBytes.IsEmpty)
        {
            return;
        }

        lock (_lock)
        {
            if (_buffer is null || !IsActive)
            {
                return;
            }

            _buffer.AddSamples(pcmBytes.ToArray(), 0, pcmBytes.Length);
        }
    }

    public void Stop()
    {
        lock (_lock)
        {
            StopLocked();
        }
    }

    private void ApplyVolume()
    {
        lock (_lock)
        {
            ApplyVolumeLocked();
        }
    }

    private void ApplyVolumeLocked()
    {
        if (_waveOut is not null)
        {
            _waveOut.Volume = _muted ? 0.0f : (float)_volume;
        }
    }

    private void StopLocked()
    {
        IsActive = false;
        if (_waveOut is not null)
        {
            try { _waveOut.Stop(); } catch { }
            try { _waveOut.Dispose(); } catch { }
            _waveOut = null;
        }

        _buffer = null;
        StatusText = "Audio stopped.";
    }

    public void Dispose() => Stop();
}
