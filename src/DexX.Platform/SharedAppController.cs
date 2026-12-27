using DexX.Core.Interfaces;
using DexX.Core.Models;
using DexX.Core.Services;
using DexX.Core.State;
using DexX.Device.Adb;
using DexX.Device.Discovery;
using DexX.Device.Processes;
using DexX.Device.Sessions;
using DexX.Diagnostics;
using DexX.Input.Models;
using DexX.Input.Profiles;
using DexX.Input.Runtime;
using DexX.Streaming.Decoding;
using DexX.Streaming.Protocol;
using DexX.Streaming.Recording;
using DexX.Streaming.Transport;
using DexX.Transfer;

namespace DexX.Platform.Services;

/// <summary>
/// UI-independent composition root and lifecycle coordinator shared across desktop shells
/// (Avalonia on Windows/Linux, and reusable by WPF without duplicating business logic).
/// </summary>
public sealed class SharedAppController : IDisposable
{
    public IPlatformPaths Paths { get; }
    public IDisplayServerInfo DisplayInfo { get; }
    public RotatingFileLogger Logger { get; }
    public SupportBundleExporter BundleExporter { get; }
    public JsonSettingsStore SettingsStore { get; }
    public AppSettings Settings { get; private set; }
    public string? StartupNotice { get; }

    public ProcessTracker ProcessTracker { get; }
    public SafeProcessRunner ProcessRunner { get; }
    public AdbClient AdbClient { get; }
    public SessionManager SessionManager { get; }
    public IAudioSink AudioSink { get; }
    public FfmpegVideoDecoder VideoDecoder { get; }
    public FfmpegAudioDecoder AudioDecoder { get; }
    public FfmpegStreamRecorder Recorder { get; }
    public ScrcpySessionClient ScrcpyClient { get; }
    public ProfileStore ProfileStore { get; }
    public InputRuntimeEngine InputEngine { get; }
    public FileTransferService FileTransferService { get; }

    public event EventHandler<VideoFrameData>? VideoFrameReady;
    public event EventHandler<string>? StatusToast;
    public event EventHandler<string>? RemoteClipboardReceived;
    public event EventHandler<string>? ThemeRequested;

    private readonly SemaphoreSlim _disconnectLock = new(1, 1);
    private CancellationTokenSource? _autoRefreshCts;
    private Task? _autoRefreshTask;
    private string? _lastActiveProfileName;
    private string? _cachedFfmpegVersion;
    private string? _probedFfmpegPath;
    private int _disposed;

    public bool IsDisposed => Volatile.Read(ref _disposed) != 0;

    public SharedAppController(
        IPlatformPaths? paths = null,
        IDisplayServerInfo? displayInfo = null,
        Func<IProcessRunner, ILoggerService, IAudioSink>? audioSinkFactory = null,
        Func<ILoggerService?, IAudioSink>? windowsAudioSinkFactory = null)
    {
        Paths = paths ?? new PlatformPaths();
        DisplayInfo = displayInfo ?? DisplayServerInfo.Detect();
        Directory.CreateDirectory(Paths.ConfigDirectory);
        Directory.CreateDirectory(Paths.DataDirectory);

        Logger = new RotatingFileLogger(Paths.LogsDirectory);
        BundleExporter = new SupportBundleExporter(Logger);
        SettingsStore = new JsonSettingsStore(Paths.ConfigDirectory, Logger);
        Settings = SettingsStore.Load(out var recoveryNotice);
        StartupNotice = recoveryNotice;

        ProcessTracker = new ProcessTracker(Logger);
        ProcessRunner = new SafeProcessRunner(ProcessTracker, Logger);
        AdbClient = new AdbClient(ProcessRunner, () => Settings.Tools.CustomAdbPath, Logger);
        SessionManager = new SessionManager(AdbClient, Logger, () => Settings.Ui.LastSelectedDeviceSerial);

        AudioSink = audioSinkFactory is not null
            ? audioSinkFactory(ProcessRunner, Logger)
            : AudioSinkFactory.CreateDefault(ProcessRunner, Logger, windowsAudioSinkFactory);
        AudioSink.Volume = Settings.Audio.Volume;
        AudioSink.IsMuted = Settings.Audio.Muted;

        VideoDecoder = new FfmpegVideoDecoder(ProcessRunner, () => Settings.Tools.CustomFfmpegPath, Logger);
        AudioDecoder = new FfmpegAudioDecoder(ProcessRunner, () => Settings.Tools.CustomFfmpegPath, AudioSink, Logger);
        Recorder = new FfmpegStreamRecorder(ProcessRunner, () => Settings.Tools.CustomFfmpegPath, Logger);
        ScrcpyClient = new ScrcpySessionClient(
            AdbClient,
            VideoDecoder,
            () => Settings.Tools.CustomScrcpyServerPath,
            AudioDecoder,
            Recorder,
            Logger);

        ProfileStore = new ProfileStore(Paths.ProfilesDirectory, Logger);
        InputEngine = new InputRuntimeEngine(msg => ScrcpyClient.EnqueueControlMessage(msg))
        {
            RelativeLookEnabled = Settings.Input.EnableRelativeMouseLook,
            MouseSensitivity = Settings.Input.MouseSensitivity,
            InvertMouseX = Settings.Input.InvertMouseX,
            InvertMouseY = Settings.Input.InvertMouseY
        };

        FileTransferService = new FileTransferService(AdbClient, () => Settings.Tools.CustomAdbPath, Logger, ProcessRunner);

        VideoDecoder.FrameDecoded += (_, frame) => VideoFrameReady?.Invoke(this, frame);
        VideoDecoder.DecoderError += (_, msg) =>
        {
            Logger.Log(LogSeverity.Error, "Decoder", msg);
            SessionManager.ReportError(DexXErrorCode.DecoderFailed, msg);
        };

        Recorder.RecordingError += (_, msg) =>
        {
            Logger.Log(LogSeverity.Error, "Recording", msg);
            RaiseToast($"Recording error: {msg}");
        };

        ScrcpyClient.StreamStarted += (_, effective) =>
        {
            InputEngine.SetStreamDimensions(effective.VideoWidth, effective.VideoHeight);
            InputEngine.IsEnabled = true;
            _ = SessionManager.MarkStreamingAsync($"Streaming {effective.VideoWidth}x{effective.VideoHeight} ({effective.VideoCodec})");
        };

        ScrcpyClient.VideoSizeChanged += (_, size) =>
        {
            InputEngine.ReleaseAllActiveInputs();
            InputEngine.SetStreamDimensions(size.Width, size.Height);
            RaiseToast($"Video rotated/resized to {size.Width}x{size.Height}.");
        };

        ScrcpyClient.StreamError += (_, err) =>
        {
            Logger.Log(LogSeverity.Error, "Stream", $"[{err.Code}] {err.Message}");
            SessionManager.ReportError(err.Code, err.Message);
            RaiseToast(err.Message);
        };

        ScrcpyClient.Disconnected += async (_, reason) =>
        {
            try
            {
                InputEngine.ReleaseAllActiveInputs();
                InputEngine.IsEnabled = false;
                if (Recorder.IsRecording)
                {
                    await Recorder.StopAsync().ConfigureAwait(false);
                }

                await SessionManager.DisconnectAsync(reason).ConfigureAwait(false);
                RaiseToast(reason);
            }
            catch (Exception ex)
            {
                Logger.Log(LogSeverity.Error, "Session", "Error while handling stream disconnect.", exception: ex);
            }
        };

        ScrcpyClient.DeviceMessageReceived += (_, msg) =>
        {
            if (msg.Type == ScrcpyDeviceMessageType.Clipboard &&
                Settings.Clipboard.Enabled &&
                Settings.Clipboard.SyncDirection is ClipboardSyncDirection.DeviceToPc or ClipboardSyncDirection.Bidirectional &&
                msg.ClipboardText is not null)
            {
                RemoteClipboardReceived?.Invoke(this, msg.ClipboardText);
            }
        };

        Logger.Log(LogSeverity.Info, "App", $"DEX-X initialized ({DisplayInfo.Description}).",
            $"Config={Paths.ConfigDirectory}; Data={Paths.DataDirectory}");
        ProbeFfmpegVersionInBackground();
    }

    public void StartBackgroundDevicePolling()
    {
        if (_autoRefreshCts is not null)
        {
            return;
        }

        _autoRefreshCts = new CancellationTokenSource();
        var ct = _autoRefreshCts.Token;
        _autoRefreshTask = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await SessionManager.RefreshDevicesAsync(ct).ConfigureAwait(false);
                    await Task.Delay(2500, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    Logger.Log(LogSeverity.Warning, "Discovery", "Device polling cycle failed.", exception: ex);
                    await Task.Delay(4000, ct).ConfigureAwait(false);
                }
            }
        }, ct);
    }

    public async Task ConnectAndStartStreamAsync(CancellationToken cancellationToken = default)
    {
        var device = SessionManager.SelectedDevice;
        if (device is null)
        {
            throw new DexXException(DexXErrorCode.NoDeviceConnected);
        }

        if (device.State == AdbDeviceState.NoPermissions)
        {
            throw new DexXException(DexXErrorCode.LinuxUdevPermissionDenied);
        }

        await SessionManager.BeginConnectingAsync(device.Serial, cancellationToken).ConfigureAwait(false);
        try
        {
            var streamConfig = Settings.Streaming.ToStreamConfig(Settings.Audio, Settings.Clipboard);
            await ScrcpyClient.StartUsbSessionAsync(device.Serial, streamConfig, cancellationToken).ConfigureAwait(false);
            Settings.Ui.LastSelectedDeviceSerial = device.Serial;
            SettingsStore.Save(Settings);
        }
        catch (DexXException ex)
        {
            InputEngine.ReleaseAllActiveInputs();
            SessionManager.ReportError(ex.Code, ex.Message, ex);
            throw;
        }
        catch (Exception ex)
        {
            InputEngine.ReleaseAllActiveInputs();
            SessionManager.ReportError(DexXErrorCode.StreamStartupFailed, ex.Message, ex);
            throw;
        }
    }

    public async Task DisconnectSessionAsync(string reason = "Disconnected by user.")
    {
        if (IsDisposed)
        {
            return;
        }

        await _disconnectLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (IsDisposed)
            {
                return;
            }

            InputEngine.ReleaseAllActiveInputs();
            InputEngine.IsEnabled = false;

            if (Recorder.IsRecording)
            {
                await Recorder.StopAsync().ConfigureAwait(false);
            }

            await ScrcpyClient.StopAsync().ConfigureAwait(false);
            await SessionManager.DisconnectAsync(reason).ConfigureAwait(false);
            RaiseToast(reason);
        }
        catch (ObjectDisposedException) when (IsDisposed)
        {
            // Shutdown won the race; resources are already being torn down cleanly.
        }
        catch (OperationCanceledException) when (IsDisposed)
        {
            // Shutdown canceled in-flight teardown.
        }
        finally
        {
            _disconnectLock.Release();
        }
    }

    public void SaveSettings()
    {
        SettingsStore.Save(Settings);
        AudioSink.Volume = Settings.Audio.Volume;
        AudioSink.IsMuted = Settings.Audio.Muted;
        InputEngine.RelativeLookEnabled = Settings.Input.EnableRelativeMouseLook;
        InputEngine.MouseSensitivity = Settings.Input.MouseSensitivity;
        InputEngine.InvertMouseX = Settings.Input.InvertMouseX;
        InputEngine.InvertMouseY = Settings.Input.InvertMouseY;
        ThemeRequested?.Invoke(this, Settings.Ui.Theme);
        ProbeFfmpegVersionInBackground();
    }

    public void SetActiveProfile(ControlProfile? profile)
    {
        _lastActiveProfileName = profile?.Name;
        InputEngine.SetActiveProfile(profile);
        Settings.Input.LastSelectedProfileId = profile?.Id;
        SettingsStore.Save(Settings);
    }

    public void ProbeFfmpegVersionInBackground()
    {
        var ffmpegPath = ToolLocator.FindFfmpeg(Settings.Tools.CustomFfmpegPath);
        if (string.IsNullOrEmpty(ffmpegPath))
        {
            _probedFfmpegPath = null;
            _cachedFfmpegVersion = null;
            return;
        }

        if (string.Equals(_probedFfmpegPath, ffmpegPath, StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrEmpty(_cachedFfmpegVersion))
        {
            return;
        }

        _probedFfmpegPath = ffmpegPath;
        _ = Task.Run(async () =>
        {
            try
            {
                var res = await ProcessRunner.RunAsync(ffmpegPath, new[] { "-version" }, TimeSpan.FromSeconds(5)).ConfigureAwait(false);
                if (res.IsSuccess)
                {
                    var firstLine = res.StandardOutput.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
                    if (!string.IsNullOrWhiteSpace(firstLine))
                    {
                        _cachedFfmpegVersion = firstLine.Trim();
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Log(LogSeverity.Warning, "Diagnostics", "Failed to probe FFmpeg version.", exception: ex);
            }
        });
    }

    public DiagnosticsSnapshot BuildDiagnosticsSnapshot(bool? redactSerialsOverride = null)
    {
        var redactSerials = redactSerialsOverride ?? Settings.Privacy.SanitizeSerialsInExports;
        var adbPath = ToolLocator.FindAdb(Settings.Tools.CustomAdbPath);
        var scrcpyPath = ToolLocator.FindScrcpyServer(Settings.Tools.CustomScrcpyServerPath);
        var ffmpegPath = ToolLocator.FindFfmpeg(Settings.Tools.CustomFfmpegPath);

        var stats = ScrcpyClient.IsConnected
            ? new StreamStats
            {
                MeasuredFps = VideoDecoder.GetMeasuredFps(),
                FramesDecoded = VideoDecoder.FramesDecoded,
                FramesDropped = VideoDecoder.FramesDropped,
                CurrentBitrateMbps = VideoDecoder.GetMeasuredBitrateMbps(),
                QueueDepth = VideoDecoder.QueueDepth
            }
            : null;

        var audioStatus = $"Audio={AudioSink.StatusText}";

        return SupportBundleExporter.BuildBaseSnapshot(
            SessionManager.StateMachine.Current.ToString(),
            SessionManager.IsAdbAvailable ? "Available" : "Unavailable",
            adbPath,
            SessionManager.AdbVersion,
            scrcpyPath,
            ffmpegPath,
            _cachedFfmpegVersion,
            SessionManager.SelectedDevice,
            ScrcpyClient.EffectiveConfig,
            stats,
            $"{InputEngine.Mode} ({DisplayInfo.Description}, {audioStatus}, Enabled={InputEngine.IsEnabled}, HeldKeys={InputEngine.HeldKeyCount}, ActivePointers={InputEngine.ActivePointerCount})",
            _lastActiveProfileName,
            Logger.GetRecentErrors(25),
            redactSerials);
    }

    public string GetDefaultScreenshotDirectory() =>
        !string.IsNullOrWhiteSpace(Settings.Paths.ScreenshotDirectory)
            ? Settings.Paths.ScreenshotDirectory
            : Paths.DefaultScreenshotsDirectory;

    public string GetDefaultRecordingDirectory() =>
        !string.IsNullOrWhiteSpace(Settings.Paths.RecordingDirectory)
            ? Settings.Paths.RecordingDirectory
            : Paths.DefaultRecordingsDirectory;

    public string GetDefaultDownloadDirectory() =>
        !string.IsNullOrWhiteSpace(Settings.Paths.DownloadDirectory)
            ? Settings.Paths.DownloadDirectory
            : Paths.DefaultDownloadsDirectory;

    public async Task<bool> LaunchAppOnActiveDisplayAsync(string packageName, CancellationToken cancellationToken = default)
    {
        var pkg = packageName?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(pkg))
        {
            return false;
        }

        // When streaming (especially in Virtual Display / BlueStacks mode), send scrcpy control msg TYPE_START_APP (16)
        // so the app launches directly INSIDE the separate PC virtual display rather than on the phone's physical screen.
        if (ScrcpyClient.IsConnected)
        {
            var enqueued = ScrcpyClient.EnqueueControlMessage(ScrcpyControlMessageSerializer.SerializeStartApp(pkg));
            if (enqueued)
            {
                var target = ScrcpyClient.EffectiveConfig?.EnvironmentMode == DisplayEnvironmentMode.VirtualDisplay
                    ? "PC Virtual Display"
                    : "active stream";
                RaiseToast($"Launching {pkg} on {target}...");
                Logger.Log(LogSeverity.Info, "Apps", $"Sent scrcpy TYPE_START_APP for '{pkg}' ({target}).");
                return true;
            }
        }

        if (SessionManager.SelectedDevice is not { State: AdbDeviceState.Device } d)
        {
            return false;
        }

        await AdbClient.LaunchAppAsync(d.Serial, pkg, cancellationToken).ConfigureAwait(false);
        RaiseToast($"Launched {pkg} via ADB.");
        return true;
    }

    public void RaiseToast(string message) => StatusToast?.Invoke(this, message);

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try { _autoRefreshCts?.Cancel(); } catch { }
        try { InputEngine.ReleaseAllActiveInputs(); } catch { }
        try { InputEngine.Dispose(); } catch { }
        try { Recorder.Dispose(); } catch { }
        try { ScrcpyClient.Dispose(); } catch { }
        try { AudioDecoder.Dispose(); } catch { }
        try { VideoDecoder.Dispose(); } catch { }
        try { AudioSink.Dispose(); } catch { }
        try { ProcessTracker.KillAllOwned(); } catch { }
        try { ProcessTracker.Dispose(); } catch { }
        try { SessionManager.Dispose(); } catch { }
        try { _autoRefreshCts?.Dispose(); } catch { }
        // Intentionally do not dispose _disconnectLock: without accessing AvailableWaitHandle it owns no OS handle,
        // and keeping it alive prevents ObjectDisposedException if DisconnectSessionAsync races with Dispose().
        Logger.Log(LogSeverity.Info, "App", "DEX-X shutdown cleanup completed.");
        Logger.Dispose();
    }
}
