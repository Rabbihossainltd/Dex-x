using System.Windows;
using DexX.App.Audio;
using DexX.Core.Interfaces;
using DexX.Core.Models;
using DexX.Core.Services;
using DexX.Device.Adb;
using DexX.Device.Processes;
using DexX.Device.Sessions;
using DexX.Diagnostics;
using DexX.Input.Models;
using DexX.Input.Profiles;
using DexX.Input.Runtime;
using DexX.Platform.Services;
using DexX.Streaming.Decoding;
using DexX.Streaming.Recording;
using DexX.Streaming.Transport;
using DexX.Transfer;

namespace DexX.App.Services;

/// <summary>
/// Thin WPF adapter delegating all session lifecycle, orchestration, diagnostics,
/// settings persistence, and teardown logic to the shared cross-platform SharedAppController.
/// Preserves existing WPF view contracts with zero duplicated business logic.
/// </summary>
public sealed class AppController : IDisposable
{
    private readonly SharedAppController _shared;

    public SharedAppController Shared => _shared;
    public string DataDirectory => _shared.Paths.DataDirectory;
    public RotatingFileLogger Logger => _shared.Logger;
    public SupportBundleExporter BundleExporter => _shared.BundleExporter;
    public JsonSettingsStore SettingsStore => _shared.SettingsStore;
    public AppSettings Settings => _shared.Settings;
    public string? StartupNotice => _shared.StartupNotice;

    public ProcessTracker ProcessTracker => _shared.ProcessTracker;
    public SafeProcessRunner ProcessRunner => _shared.ProcessRunner;
    public AdbClient AdbClient => _shared.AdbClient;
    public SessionManager SessionManager => _shared.SessionManager;
    public IAudioSink AudioSink => _shared.AudioSink;
    public FfmpegVideoDecoder VideoDecoder => _shared.VideoDecoder;
    public FfmpegAudioDecoder AudioDecoder => _shared.AudioDecoder;
    public FfmpegStreamRecorder Recorder => _shared.Recorder;
    public ScrcpySessionClient ScrcpyClient => _shared.ScrcpyClient;
    public ProfileStore ProfileStore => _shared.ProfileStore;
    public InputRuntimeEngine InputEngine => _shared.InputEngine;
    public FileTransferService FileTransferService => _shared.FileTransferService;

    public event EventHandler<VideoFrameData>? VideoFrameReady
    {
        add => _shared.VideoFrameReady += value;
        remove => _shared.VideoFrameReady -= value;
    }

    public event EventHandler<string>? StatusToast
    {
        add => _shared.StatusToast += value;
        remove => _shared.StatusToast -= value;
    }

    public event EventHandler<string>? RemoteClipboardReceived
    {
        add => _shared.RemoteClipboardReceived += value;
        remove => _shared.RemoteClipboardReceived -= value;
    }

    public AppController()
    {
        _shared = new SharedAppController(windowsAudioSinkFactory: logger => new NAudioAudioSink(logger));
        _shared.ThemeRequested += (_, theme) => ApplyTheme(theme);
    }

    public void StartBackgroundDevicePolling() => _shared.StartBackgroundDevicePolling();
    public Task ConnectAndStartStreamAsync(CancellationToken cancellationToken = default) => _shared.ConnectAndStartStreamAsync(cancellationToken);
    public Task DisconnectSessionAsync(string reason = "Disconnected by user.") => _shared.DisconnectSessionAsync(reason);
    public void SaveSettings() => _shared.SaveSettings();
    public void SetActiveProfile(ControlProfile? profile) => _shared.SetActiveProfile(profile);
    public DiagnosticsSnapshot BuildDiagnosticsSnapshot(bool? redactSerialsOverride = null) => _shared.BuildDiagnosticsSnapshot(redactSerialsOverride);
    public string GetDefaultScreenshotDirectory() => _shared.GetDefaultScreenshotDirectory();
    public string GetDefaultRecordingDirectory() => _shared.GetDefaultRecordingDirectory();
    public string GetDefaultDownloadDirectory() => _shared.GetDefaultDownloadDirectory();
    public void RaiseToast(string message) => _shared.RaiseToast(message);

    public void ApplyTheme(string themeName)
    {
        var normalized = string.Equals(themeName, "Dark", StringComparison.OrdinalIgnoreCase) ? "Dark" : "Light";
        _shared.Settings.Ui.Theme = normalized;
        var dictUri = new Uri($"/DexX.App;component/Themes/{normalized}Theme.xaml", UriKind.Relative);
        var dicts = Application.Current.Resources.MergedDictionaries;
        if (dicts.Count > 0)
        {
            dicts[0] = new ResourceDictionary { Source = dictUri };
        }
        else
        {
            dicts.Insert(0, new ResourceDictionary { Source = dictUri });
        }
    }

    public void Dispose() => _shared.Dispose();
}
