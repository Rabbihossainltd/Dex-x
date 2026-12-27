using DexX.Core.Interfaces;
using DexX.Core.Models;

namespace DexX.Platform;

/// <summary>
/// Safe inert audio sink used when no platform backend is available or backend startup fails.
/// Video streaming and controls continue unaffected.
/// </summary>
public sealed class NullAudioSink : IAudioSink
{
    public bool IsActive => false;
    public string StatusText { get; }
    public double Volume { get; set; } = 0.85;
    public bool IsMuted { get; set; }

    public NullAudioSink(string statusText = "Audio unavailable on this system (video continues normally).")
    {
        StatusText = statusText;
    }

    public void Start(int sampleRate, int channels, int bitsPerSample) { }
    public void WritePcm(ReadOnlySpan<byte> pcmBytes) { }
    public void Stop() { }
    public void Dispose() { }
}

/// <summary>
/// Platform-aware IAudioSink factory.
/// - Windows: invokes the injected NAudio backend factory (gracefully falling back to NullAudioSink on error).
/// - Linux: probes PipeWire (pw-play) -> PulseAudio (paplay) -> ALSA (aplay) via SubprocessAudioSink.
/// - Other/unavailable: returns NullAudioSink with an honest status explanation.
/// </summary>
public static class AudioSinkFactory
{
    public static IAudioSink CreateDefault(
        IProcessRunner processRunner,
        ILoggerService? logger = null,
        Func<ILoggerService?, IAudioSink>? windowsSinkFactory = null,
        bool? isWindowsOverride = null,
        bool? isLinuxOverride = null)
    {
        var isWindows = isWindowsOverride ?? OperatingSystem.IsWindows();
        var isLinux = isLinuxOverride ?? OperatingSystem.IsLinux();

        if (isWindows)
        {
            if (windowsSinkFactory is null)
            {
                logger?.Log(LogSeverity.Warning, "Audio", "No Windows audio backend factory configured; audio playback disabled.");
                return new NullAudioSink("Windows audio backend not registered (video continues normally).");
            }

            try
            {
                return windowsSinkFactory(logger);
            }
            catch (Exception ex)
            {
                logger?.Log(LogSeverity.Warning, "Audio", "Windows NAudio backend initialization failed; falling back to silent sink.", exception: ex);
                return new NullAudioSink($"Windows audio unavailable: {ex.Message}");
            }
        }

        if (isLinux)
        {
            try
            {
                return new SubprocessAudioSink(processRunner, logger);
            }
            catch (Exception ex)
            {
                logger?.Log(LogSeverity.Warning, "Audio", "Linux audio sink initialization failed; falling back to silent sink.", exception: ex);
                return new NullAudioSink($"Linux audio unavailable: {ex.Message}");
            }
        }

        return new NullAudioSink("Audio playback is not implemented for this operating system (video continues normally).");
    }
}
