using DexX.Core.Models;
using DexX.Core.State;

namespace DexX.Core.Interfaces;

public sealed record ProcessExecutionResult(
    int ExitCode,
    string StandardOutput,
    string StandardError,
    bool TimedOut,
    bool Cancelled,
    TimeSpan Duration)
{
    public bool IsSuccess => ExitCode == 0 && !TimedOut && !Cancelled;
}

public interface IProcessHandle : IDisposable
{
    int ProcessId { get; }
    bool HasExited { get; }
    Stream StandardInput { get; }
    Stream StandardOutput { get; }
    Stream StandardError { get; }
    Task<int> WaitForExitAsync(CancellationToken cancellationToken = default);
    void KillTree();
}

public interface IProcessRunner
{
    Task<ProcessExecutionResult> RunAsync(
        string executablePath,
        IReadOnlyList<string> arguments,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default,
        string? workingDirectory = null);

    Task<byte[]> RunForBytesAsync(
        string executablePath,
        IReadOnlyList<string> arguments,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default);

    IProcessHandle StartLongRunning(
        string executablePath,
        IReadOnlyList<string> arguments,
        bool redirectStandardInput = false,
        bool redirectStandardOutput = true,
        bool redirectStandardError = true,
        string? workingDirectory = null);
}

public interface ILoggerService
{
    void Log(LogSeverity severity, string category, string message, string? details = null, Exception? exception = null);
    IReadOnlyList<LogEntry> GetRecentEntries(int maxCount = 200);
    IReadOnlyList<LogEntry> GetRecentErrors(int maxCount = 50);
    string LogDirectory { get; }
    event EventHandler<LogEntry>? EntryLogged;
}

public interface ISettingsStore
{
    AppSettings Load(out string? recoveryNotice);
    void Save(AppSettings settings);
    AppSettings ResetToDefaults();
    void Export(AppSettings settings, string targetPath);
    AppSettings Import(string sourcePath);
    string SettingsFilePath { get; }
}

public sealed record AdbAvailabilityResult(
    bool IsAvailable,
    string? ExecutablePath,
    string? Version,
    DexXErrorCode? ErrorCode,
    string Message);

public interface IAdbClient
{
    Task<AdbAvailabilityResult> CheckAvailabilityAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AndroidDeviceInfo>> ListDevicesAsync(CancellationToken cancellationToken = default);
    Task<AndroidDeviceInfo> PopulateDeviceDetailsAsync(AndroidDeviceInfo device, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<InstalledAppInfo>> ListInstalledAppsAsync(string serial, CancellationToken cancellationToken = default);
    Task RestartServerAsync(CancellationToken cancellationToken = default);
    Task<int> ForwardPortAsync(string serial, int localPort, string remoteAbstractSocket, CancellationToken cancellationToken = default);
    Task RemoveForwardAsync(string serial, int localPort, CancellationToken cancellationToken = default);
    Task PushAsync(string serial, string localPath, string remotePath, CancellationToken cancellationToken = default);
    Task<byte[]> CaptureScreenshotPngAsync(string serial, CancellationToken cancellationToken = default);
    Task SendKeyEventAsync(string serial, int androidKeyCode, CancellationToken cancellationToken = default);
    Task LaunchAppAsync(string serial, string packageName, CancellationToken cancellationToken = default);
    Task<bool> RemotePathExistsAsync(string serial, string remotePath, CancellationToken cancellationToken = default);
    Task RemoveRemoteFileAsync(string serial, string remotePath, CancellationToken cancellationToken = default);
    IProcessHandle StartScrcpyServerProcess(string serial, string remoteJarPath, IReadOnlyList<string> serverArguments);
    string? ResolvedAdbPath { get; }
}

public interface ISessionManager : IDisposable
{
    SessionStateMachine StateMachine { get; }
    AndroidDeviceInfo? SelectedDevice { get; }
    IReadOnlyList<AndroidDeviceInfo> DiscoveredDevices { get; }
    Task RefreshDevicesAsync(CancellationToken cancellationToken = default);
    void SelectDevice(string serial);
    Task BeginConnectingAsync(string serial, CancellationToken cancellationToken = default);
    Task MarkConnectedAsync(string? reason = null);
    Task MarkStreamingAsync(string? reason = null);
    Task MarkRecoveringAsync(string reason);
    Task DisconnectAsync(string reason, CancellationToken cancellationToken = default);
    void ReportError(DexXErrorCode code, string? details = null, Exception? ex = null);
}

public sealed record VideoFrameData(
    byte[] BgraPixels,
    int Width,
    int Height,
    int Stride,
    long SequenceNumber,
    long TimestampMicroseconds);

public interface IVideoDecoder : IDisposable
{
    string EffectiveDecoderName { get; }
    bool IsHardwareAccelerated { get; }
    bool IsRunning { get; }
    event EventHandler<VideoFrameData>? FrameDecoded;
    event EventHandler<string>? DecoderError;
    Task StartAsync(VideoCodecOption codec, int width, int height, DecoderPreference preference, CancellationToken cancellationToken = default);
    ValueTask PushEncodedPacketAsync(ReadOnlyMemory<byte> packetData, CancellationToken cancellationToken = default);
    Task StopAsync();
}

public interface IAudioSink : IDisposable
{
    bool IsActive { get; }
    double Volume { get; set; }
    bool IsMuted { get; set; }
    string StatusText { get; }
    void Start(int sampleRate, int channels, int bitsPerSample);
    void WritePcm(ReadOnlySpan<byte> pcmBytes);
    void Stop();
}

public interface IFileTransferService
{
    Task<TransferProgress> TransferAsync(
        TransferRequest request,
        IProgress<TransferProgress>? progress = null,
        CancellationToken cancellationToken = default);
}
