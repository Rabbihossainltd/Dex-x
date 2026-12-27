using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using DexX.Core.Interfaces;
using DexX.Core.Models;
using DexX.Core.State;
using DexX.Input.Models;
using DexX.Input.Transform;
using DexX.Platform;
using DexX.Platform.Services;
using DexX.Streaming.Protocol;

namespace DexX.Desktop.Views;

public partial class StreamView : UserControl
{
    private SharedAppController? _controller;
    private Action? _toggleFullscreen;
    private Action? _openControls;
    private WriteableBitmap? _bitmap;
    private int _frameWidth;
    private int _frameHeight;
    private DisplayRect _activeRect;
    private ControlProfile? _activeProfile;
    private DispatcherTimer? _statsTimer;
    private Point _lastMousePos;
    private bool _hasLastMousePos;
    private bool _activeDirectMousePrimary;
    private bool _activeDirectMouseSecondary;
    private bool _suppressProfileChange;
    private VideoFrameData? _pendingFrame;
    private int _renderScheduled;
    private readonly List<string> _cachedPackages = new();

    public WriteableBitmap? CurrentFrameBitmap => _bitmap;

    public StreamView()
    {
        InitializeComponent();
    }

    public void Initialize(SharedAppController controller, Action toggleFullscreen, Action openControls)
    {
        _controller = controller;
        _toggleFullscreen = toggleFullscreen;
        _openControls = openControls;

        AudioVolumeSlider.Value = controller.Settings.Audio.Volume;
        AudioMuteButton.Content = controller.Settings.Audio.Muted ? "Unmute" : "Mute";

        ScaleModeCombo.SelectedIndex = controller.Settings.Ui.DisplayScaleMode switch
        {
            DisplayScaleMode.NativeOneToOne => 1,
            DisplayScaleMode.Stretch => 2,
            _ => 0
        };

        controller.VideoFrameReady += OnVideoFrameReady;
        controller.ScrcpyClient.VideoSizeChanged += OnVideoSizeChanged;
        controller.SessionManager.StateMachine.StateChanged += OnConnectionStateChanged;

        _statsTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _statsTimer.Tick += (_, _) => UpdateStatsBar();
        _statsTimer.Start();

        ReloadProfiles();
        UpdateConnectionOverlay();
    }

    public void Cleanup()
    {
        if (_statsTimer is not null)
        {
            _statsTimer.Stop();
            _statsTimer = null;
        }

        if (_controller is not null)
        {
            _controller.VideoFrameReady -= OnVideoFrameReady;
            _controller.ScrcpyClient.VideoSizeChanged -= OnVideoSizeChanged;
            _controller.SessionManager.StateMachine.StateChanged -= OnConnectionStateChanged;
        }
    }

    private void OnConnectionStateChanged(object? sender, StateTransitionEventArgs e)
        => Dispatcher.UIThread.Post(UpdateConnectionOverlay);

    private void OnVideoSizeChanged(object? sender, (int Width, int Height) size)
        => Dispatcher.UIThread.Post(() =>
        {
            _frameWidth = size.Width;
            _frameHeight = size.Height;
            UpdateImageLayout();
        });

    public void FocusStreamSurface()
    {
        ReloadProfiles();
        VideoViewport.Focus();
    }

    public void TogglePlayEditMode()
    {
        if (_controller is null) return;
        var next = _controller.InputEngine.Mode == InputMode.Play ? InputMode.Edit : InputMode.Play;
        _controller.InputEngine.Mode = next;
        ModeToggleButton.Content = next == InputMode.Play ? "Mode: PLAY" : "Mode: EDIT (Paused)";
        if (this.TryFindResource(next == InputMode.Play ? "AccentBrush" : "WarningBrush", ActualThemeVariant, out var res) && res is IBrush b)
        {
            ModeToggleButton.Background = b;
        }

        _controller.RaiseToast(next == InputMode.Play
            ? "PLAY mode active — keyboard/mouse events are forwarded to Android."
            : "EDIT mode active — game input paused and all held keys released.");
    }

    public void ReloadProfiles()
    {
        if (_controller is null) return;
        _suppressProfileChange = true;
        try
        {
            var profiles = _controller.ProfileStore.LoadAll(out _);
            ProfileCombo.Items.Clear();
            ProfileCombo.Items.Add(new ComboBoxItem { Content = "(No mapping profile)", Tag = null });
            foreach (var p in profiles)
            {
                ProfileCombo.Items.Add(new ComboBoxItem { Content = p.Name, Tag = p });
            }

            var targetId = _controller.Settings.Input.LastSelectedProfileId;
            var matchIdx = 0;
            for (var i = 1; i < ProfileCombo.Items.Count; i++)
            {
                if (ProfileCombo.Items[i] is ComboBoxItem { Tag: ControlProfile cp } && cp.Id == targetId)
                {
                    matchIdx = i;
                    _activeProfile = cp;
                    break;
                }
            }

            ProfileCombo.SelectedIndex = matchIdx;
            if (matchIdx == 0) _activeProfile = null;
            _controller.InputEngine.SetActiveProfile(_activeProfile);
            RenderKeyOverlay();
        }
        finally
        {
            _suppressProfileChange = false;
        }
    }

    private void OnVideoFrameReady(object? sender, VideoFrameData frame)
    {
        Interlocked.Exchange(ref _pendingFrame, frame);
        if (Interlocked.Exchange(ref _renderScheduled, 1) != 0)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                var latest = Interlocked.Exchange(ref _pendingFrame, null);
                if (latest is null) return;

                if (_bitmap is null || _frameWidth != latest.Width || _frameHeight != latest.Height)
                {
                    _frameWidth = latest.Width;
                    _frameHeight = latest.Height;
                    _bitmap?.Dispose();
                    _bitmap = new WriteableBitmap(
                        new PixelSize(latest.Width, latest.Height),
                        new Vector(96, 96),
                        PixelFormat.Bgra8888,
                        AlphaFormat.Opaque);
                    StreamImage.Source = _bitmap;
                    UpdateImageLayout();
                }

                using (var locked = _bitmap.Lock())
                {
                    var dstStride = locked.RowBytes;
                    if (dstStride == latest.Stride)
                    {
                        Marshal.Copy(latest.BgraPixels, 0, locked.Address, Math.Min(latest.BgraPixels.Length, dstStride * latest.Height));
                    }
                    else
                    {
                        var copyBytes = Math.Min(dstStride, latest.Stride);
                        for (var row = 0; row < latest.Height; row++)
                        {
                            Marshal.Copy(latest.BgraPixels, row * latest.Stride, locked.Address + row * dstStride, copyBytes);
                        }
                    }
                }

                StreamImage.InvalidateVisual();
                if (EmptyStatePanel.IsVisible)
                {
                    EmptyStatePanel.IsVisible = false;
                }
            }
            finally
            {
                Interlocked.Exchange(ref _renderScheduled, 0);
            }
        }, DispatcherPriority.Render);
    }

    private void UpdateConnectionOverlay()
    {
        if (_controller is null) return;
        var streaming = _controller.SessionManager.StateMachine.Current == ConnectionState.Streaming || _controller.ScrcpyClient.IsConnected;
        if (!streaming)
        {
            EmptyStatePanel.IsVisible = true;
            EmptyStateMessage.Text = _controller.SessionManager.StateMachine.Current switch
            {
                ConnectionState.Connecting => "Connecting to Android phone and starting scrcpy-server v3.1...",
                ConnectionState.Recovering => "Stream interrupted — attempting recovery...",
                _ => "Connect an authorized Android phone over USB and click Connect & Stream to display its live screen here."
            };
        }
    }

    private void UpdateImageLayout()
    {
        if (_controller is null || _frameWidth <= 0 || _frameHeight <= 0) return;

        _activeRect = ViewportTransform.ComputeDisplayRect(
            VideoViewport.Bounds.Width,
            VideoViewport.Bounds.Height,
            _frameWidth,
            _frameHeight,
            _controller.Settings.Ui.DisplayScaleMode);

        StreamImage.Width = Math.Max(0, _activeRect.Width);
        StreamImage.Height = Math.Max(0, _activeRect.Height);
        StreamImage.Margin = new Thickness(_activeRect.X, _activeRect.Y, 0, 0);
        StreamImage.Stretch = _controller.Settings.Ui.DisplayScaleMode == DisplayScaleMode.Stretch ? Stretch.Fill : Stretch.Uniform;
        RenderKeyOverlay();
    }

    private void RenderKeyOverlay()
    {
        OverlayCanvas.Children.Clear();
        if (ShowOverlayCheck.IsChecked != true || _activeProfile is null || _activeRect.Width <= 0 || _activeRect.Height <= 0)
        {
            return;
        }

        foreach (var ctrl in _activeProfile.Controls)
        {
            var (vx, vy) = ViewportTransform.NormalizedToViewport(new NormalizedPoint(ctrl.X, ctrl.Y), _activeRect);
            var size = Math.Max(26, ctrl.Radius * Math.Min(_activeRect.Width, _activeRect.Height) * 2.0);
            var badge = new Border
            {
                Width = ctrl.Type == MappingControlType.DirectionalPad ? size * 1.4 : size,
                Height = ctrl.Type == MappingControlType.DirectionalPad ? size * 1.4 : size,
                CornerRadius = new CornerRadius(size),
                Background = new SolidColorBrush(Color.FromArgb(120, 15, 23, 42)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(200, 96, 165, 250)),
                BorderThickness = new Thickness(1.5),
                Child = new TextBlock
                {
                    Text = ctrl.DisplayBadge,
                    Foreground = Brushes.White,
                    FontSize = 10,
                    FontWeight = FontWeight.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextAlignment = TextAlignment.Center
                }
            };
            Canvas.SetLeft(badge, vx - badge.Width / 2.0);
            Canvas.SetTop(badge, vy - badge.Height / 2.0);
            OverlayCanvas.Children.Add(badge);
        }
    }

    private void UpdateStatsBar()
    {
        if (_controller is null) return;
        if (!_controller.ScrcpyClient.IsConnected)
        {
            StatsText.Text = "FPS: Not available · Decoder: Idle · Bitrate: Not available · Release: Ctrl+Alt+R";
            RecordingStatusText.Text = string.Empty;
            return;
        }

        var fps = _controller.VideoDecoder.GetMeasuredFps();
        var br = _controller.VideoDecoder.GetMeasuredBitrateMbps();
        var eff = _controller.ScrcpyClient.EffectiveConfig;
        var modeTag = eff?.EnvironmentMode == DisplayEnvironmentMode.VirtualDisplay ? "VD Desktop" : "Mirror";
        StatsText.Text = $"{modeTag} · {(fps.HasValue ? $"{fps:F1} FPS" : "Not available")} · {eff?.VideoWidth}×{eff?.VideoHeight} · {(br.HasValue ? $"{br:F2} Mbps" : "Not available")} · Drop {_controller.VideoDecoder.FramesDropped} · {eff?.EffectiveDecoder ?? "Unknown"} · {(eff?.AudioActive == true ? "Audio: On" : "Audio: Off/Unsupported")} · Release: Ctrl+Alt+R";
        RecordingStatusText.Text = _controller.Recorder.IsRecording ? $"REC {_controller.Recorder.Elapsed:mm\\:ss}" : string.Empty;
    }

    private void VideoViewport_SizeChanged(object? sender, SizeChangedEventArgs e) => UpdateImageLayout();

    private void ScaleMode_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (_controller is null) return;
        _controller.Settings.Ui.DisplayScaleMode = ScaleModeCombo.SelectedIndex switch
        {
            1 => DisplayScaleMode.NativeOneToOne,
            2 => DisplayScaleMode.Stretch,
            _ => DisplayScaleMode.Fit
        };
        _controller.SaveSettings();
        UpdateImageLayout();
    }

    private void ProfileCombo_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppressProfileChange || _controller is null) return;
        _activeProfile = (ProfileCombo.SelectedItem as ComboBoxItem)?.Tag as ControlProfile;
        _controller.SetActiveProfile(_activeProfile);
        RenderKeyOverlay();
    }

    private void OverlayToggle_Changed(object? sender, RoutedEventArgs e) => RenderKeyOverlay();
    private void ModeToggle_Click(object? sender, RoutedEventArgs e) => TogglePlayEditMode();
    private void Fullscreen_Click(object? sender, RoutedEventArgs e) => _toggleFullscreen?.Invoke();
    private void OpenControls_Click(object? sender, RoutedEventArgs e) => _openControls?.Invoke();

    private bool ShouldCapturePointer()
        => _controller?.DisplayInfo.SessionKind != DisplaySessionKind.LinuxWayland;

    private void Viewport_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_controller is null) return;
        VideoViewport.Cursor = Cursor.Default;
        VideoViewport.Focus();
        var props = e.GetCurrentPoint(VideoViewport).Properties;
        var pos = e.GetPosition(VideoViewport);
        _lastMousePos = pos;
        _hasLastMousePos = true;

        var token = props.PointerUpdateKind switch
        {
            PointerUpdateKind.LeftButtonPressed => "Mouse.Left",
            PointerUpdateKind.RightButtonPressed => "Mouse.Right",
            PointerUpdateKind.MiddleButtonPressed => "Mouse.Middle",
            PointerUpdateKind.XButton1Pressed => "Mouse.X1",
            PointerUpdateKind.XButton2Pressed => "Mouse.X2",
            _ => null
        };

        if (token is not null && _controller.InputEngine.HandleBindingDown(token))
        {
            if (ShouldCapturePointer()) e.Pointer.Capture(VideoViewport);
            e.Handled = true;
            return;
        }

        if (ViewportTransform.TryViewportToNormalized(pos.X, pos.Y, _activeRect, out var norm))
        {
            if (props.PointerUpdateKind == PointerUpdateKind.LeftButtonPressed)
            {
                _activeDirectMousePrimary = true;
                _controller.InputEngine.HandleDirectMouseDown(norm, AndroidMotionButtons.Primary);
                if (ShouldCapturePointer()) e.Pointer.Capture(VideoViewport);
            }
            else if (props.PointerUpdateKind == PointerUpdateKind.RightButtonPressed)
            {
                _activeDirectMouseSecondary = true;
                _controller.InputEngine.HandleDirectMouseDown(norm, AndroidMotionButtons.Secondary);
                if (ShouldCapturePointer()) e.Pointer.Capture(VideoViewport);
            }
        }
    }

    private void Viewport_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_controller is null) return;
        var kind = e.GetCurrentPoint(VideoViewport).Properties.PointerUpdateKind;
        var pos = e.GetPosition(VideoViewport);
        var token = kind switch
        {
            PointerUpdateKind.LeftButtonReleased => "Mouse.Left",
            PointerUpdateKind.RightButtonReleased => "Mouse.Right",
            PointerUpdateKind.MiddleButtonReleased => "Mouse.Middle",
            PointerUpdateKind.XButton1Released => "Mouse.X1",
            PointerUpdateKind.XButton2Released => "Mouse.X2",
            _ => null
        };

        var handled = token is not null && _controller.InputEngine.HandleBindingUp(token);
        if (kind == PointerUpdateKind.LeftButtonReleased && _activeDirectMousePrimary)
        {
            _activeDirectMousePrimary = false;
            var norm = ViewportTransform.TryViewportToNormalized(pos.X, pos.Y, _activeRect, out var n) ? n : new NormalizedPoint(0.5, 0.5);
            _controller.InputEngine.HandleDirectMouseUp(norm, AndroidMotionButtons.Primary);
        }
        else if (kind == PointerUpdateKind.RightButtonReleased && _activeDirectMouseSecondary)
        {
            _activeDirectMouseSecondary = false;
            if (ViewportTransform.TryViewportToNormalized(pos.X, pos.Y, _activeRect, out var norm))
                _controller.InputEngine.HandleDirectMouseUp(norm, AndroidMotionButtons.Secondary);
        }
        else if (handled)
        {
            e.Handled = true;
        }

        e.Pointer.Capture(null);
    }

    private void Viewport_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (_controller is null) return;
        var pos = e.GetPosition(VideoViewport);
        if (_hasLastMousePos && _controller.InputEngine.RelativeLookEnabled)
        {
            _controller.InputEngine.HandleRelativeLookDelta(pos.X - _lastMousePos.X, pos.Y - _lastMousePos.Y);
        }

        _lastMousePos = pos;
        _hasLastMousePos = true;

        if (ViewportTransform.TryViewportToNormalized(pos.X, pos.Y, _activeRect, out var norm))
        {
            _controller.InputEngine.HandleDirectMouseMove(norm);
        }
    }

    private void Viewport_PointerExited(object? sender, PointerEventArgs e)
    {
        _hasLastMousePos = false;
        e.Pointer.Capture(null);
        VideoViewport.Cursor = Cursor.Default;
    }

    private void Viewport_PointerWheel(object? sender, PointerWheelEventArgs e)
    {
        if (_controller is null) return;
        var pos = e.GetPosition(VideoViewport);
        if (ViewportTransform.TryViewportToNormalized(pos.X, pos.Y, _activeRect, out var norm))
        {
            _controller.InputEngine.HandleMouseWheel(norm, Math.Sign(e.Delta.X), Math.Sign(e.Delta.Y));
        }
    }

    private void Viewport_KeyDown(object? sender, KeyEventArgs e)
    {
        if (_controller is null) return;
        if (_controller.InputEngine.HandleBindingDown($"Key.{e.Key}", isRepeat: false))
        {
            e.Handled = true;
        }
    }

    private void Viewport_KeyUp(object? sender, KeyEventArgs e)
    {
        if (_controller is null) return;
        if (_controller.InputEngine.HandleBindingUp($"Key.{e.Key}"))
        {
            e.Handled = true;
        }
    }

    private void Viewport_LostFocus(object? sender, RoutedEventArgs e)
    {
        _hasLastMousePos = false;
        _activeDirectMousePrimary = false;
        _activeDirectMouseSecondary = false;
        _controller?.InputEngine.ReleaseAllActiveInputs();
    }

    private void AudioMute_Click(object? sender, RoutedEventArgs e)
    {
        if (_controller is null) return;
        _controller.Settings.Audio.Muted = !_controller.Settings.Audio.Muted;
        _controller.SaveSettings();
        AudioMuteButton.Content = _controller.Settings.Audio.Muted ? "Unmute" : "Mute";
    }

    private void AudioVolume_Changed(object? sender, Avalonia.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_controller is null) return;
        _controller.Settings.Audio.Volume = AudioVolumeSlider.Value;
        _controller.AudioSink.Volume = AudioVolumeSlider.Value;
    }

    private void AudioVolume_Persist(object? sender, PointerReleasedEventArgs e) => _controller?.SaveSettings();

    private async void Screenshot_Click(object? sender, RoutedEventArgs e)
    {
        if (_controller is null) return;
        try
        {
            var dir = _controller.GetDefaultScreenshotDirectory();
            Directory.CreateDirectory(dir);
            var outPath = Path.Combine(dir, $"DEX-X-{DateTime.Now:yyyyMMdd-HHmmss}.png");
            if (_bitmap is not null)
            {
                _bitmap.Save(outPath);
                _controller.RaiseToast($"Screenshot saved: {outPath}");
                return;
            }

            if (_controller.SessionManager.SelectedDevice is not { State: AdbDeviceState.Device } dev)
            {
                await UiDialogs.ShowMessageAsync(this, "No Active Device", "Connect an authorized Android phone to take a screenshot.");
                return;
            }

            var png = await _controller.AdbClient.CaptureScreenshotPngAsync(dev.Serial);
            await File.WriteAllBytesAsync(outPath, png);
            _controller.RaiseToast($"Screenshot saved via ADB: {outPath}");
        }
        catch (Exception ex)
        {
            await UiDialogs.ShowMessageAsync(this, "Screenshot Failed", ex.Message);
        }
    }

    private async void Record_Click(object? sender, RoutedEventArgs e)
    {
        if (_controller is null) return;
        if (_controller.Recorder.IsRecording)
        {
            var saved = await _controller.Recorder.StopAsync();
            RecordButton.Content = "Record";
            _controller.RaiseToast(saved is not null ? $"Recording saved: {saved}" : "Recording stopped.");
            return;
        }

        if (!_controller.ScrcpyClient.IsConnected || _controller.ScrcpyClient.EffectiveConfig is null)
        {
            await UiDialogs.ShowMessageAsync(this, "Not Streaming", "Start a live screen stream before recording.");
            return;
        }

        try
        {
            var dir = _controller.GetDefaultRecordingDirectory();
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"DEX-X-{DateTime.Now:yyyyMMdd-HHmmss}.mkv");
            var codec = _controller.Settings.Streaming.VideoCodec;
            _controller.Recorder.Start(path, codec);
            RecordButton.Content = "Stop Recording";
            _controller.RaiseToast($"Recording to {Path.GetFileName(path)}...");
        }
        catch (Exception ex)
        {
            await UiDialogs.ShowMessageAsync(this, "Recording Failed", ex.Message);
        }
    }

    private void NavBack_Click(object? sender, RoutedEventArgs e) => _controller?.InputEngine.SendNavigationAction("back");
    private void NavHome_Click(object? sender, RoutedEventArgs e) => _controller?.InputEngine.SendNavigationAction("home");
    private void NavRecents_Click(object? sender, RoutedEventArgs e) => _controller?.InputEngine.SendNavigationAction("recents");
    private void NavRotate_Click(object? sender, RoutedEventArgs e) => _controller?.InputEngine.SendNavigationAction("rotate");
    private async void NavScreenOff_Click(object? sender, RoutedEventArgs e)
    {
        if (_controller is null) return;
        var ok = await UiDialogs.ConfirmAsync(this, "Turn Phone Screen Off", "Turn off the phone's physical display while continuing to stream? Click 'Screen On' anytime to wake it.", "Turn Off");
        if (ok) _controller.InputEngine.SendNavigationAction("screen-off");
    }
    private void NavScreenOn_Click(object? sender, RoutedEventArgs e) => _controller?.InputEngine.SendNavigationAction("screen-on");

    // ---- BlueStacks-Style My Apps Launcher Overlay ----
    private async void AppsDrawerToggle_Click(object? sender, RoutedEventArgs e)
    {
        var show = !AppsLauncherOverlay.IsVisible;
        AppsLauncherOverlay.IsVisible = show;
        if (show && _cachedPackages.Count == 0)
        {
            await LoadLauncherAppsAsync();
        }
    }

    private void AppsDrawerClose_Click(object? sender, RoutedEventArgs e)
    {
        AppsLauncherOverlay.IsVisible = false;
        VideoViewport.Focus();
    }

    private async void RefreshLauncherApps_Click(object? sender, RoutedEventArgs e)
        => await LoadLauncherAppsAsync();

    private async Task LoadLauncherAppsAsync()
    {
        if (_controller?.SessionManager.SelectedDevice is not { State: AdbDeviceState.Device } d)
        {
            LauncherAppsList.Items.Clear();
            LauncherAppsList.Items.Add("(Connect an authorized Android phone)");
            return;
        }

        try
        {
            var apps = await _controller.AdbClient.ListInstalledAppsAsync(d.Serial);
            _cachedPackages.Clear();
            foreach (var app in apps.OrderBy(a => a.PackageName, StringComparer.OrdinalIgnoreCase))
            {
                _cachedPackages.Add(app.PackageName);
            }
            ApplyLauncherFilter();
        }
        catch (Exception ex)
        {
            LauncherAppsList.Items.Clear();
            LauncherAppsList.Items.Add($"(Failed to load apps: {ex.Message})");
        }
    }

    private void AppSearchBox_TextChanged(object? sender, TextChangedEventArgs e) => ApplyLauncherFilter();

    private void ApplyLauncherFilter()
    {
        var q = AppSearchBox.Text?.Trim() ?? string.Empty;
        LauncherAppsList.Items.Clear();
        var filtered = string.IsNullOrEmpty(q)
            ? _cachedPackages
            : _cachedPackages.Where(p => p.Contains(q, StringComparison.OrdinalIgnoreCase));

        var count = 0;
        foreach (var pkg in filtered)
        {
            LauncherAppsList.Items.Add(pkg);
            count++;
        }

        if (count == 0)
        {
            LauncherAppsList.Items.Add("(No matching apps)");
        }
    }

    private async void LauncherAppsList_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (_controller is null) return;
        if (LauncherAppsList.SelectedItem is not string pkg || pkg.StartsWith('(')) return;

        try
        {
            var ok = await _controller.LaunchAppOnActiveDisplayAsync(pkg);
            if (!ok)
            {
                await UiDialogs.ShowMessageAsync(this, "Could Not Launch App", "Connect an authorized Android device first.");
                return;
            }
            AppsLauncherOverlay.IsVisible = false;
            VideoViewport.Focus();
        }
        catch (Exception ex)
        {
            await UiDialogs.ShowMessageAsync(this, "App Launch Failed", ex.Message);
        }
    }
}
