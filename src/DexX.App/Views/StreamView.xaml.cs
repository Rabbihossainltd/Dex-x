using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DexX.App.Services;
using DexX.Core.Interfaces;
using DexX.Core.Models;
using DexX.Core.State;
using DexX.Input.Models;
using DexX.Input.Transform;
using DexX.Streaming.Protocol;

namespace DexX.App.Views;

public partial class StreamView : UserControl
{
    private AppController? _controller;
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

    public BitmapSource? CurrentFrameBitmap => _bitmap;

    public StreamView()
    {
        InitializeComponent();
    }

    public void Initialize(AppController controller, Action toggleFullscreen, Action openControls)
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
        => Dispatcher.BeginInvoke(UpdateConnectionOverlay);

    private void OnVideoSizeChanged(object? sender, (int Width, int Height) size)
        => Dispatcher.BeginInvoke(() =>
        {
            _frameWidth = size.Width;
            _frameHeight = size.Height;
            UpdateImageLayout();
        });

    public void FocusStreamSurface()
    {
        ReloadProfiles();
        VideoViewport.Focus();
        Keyboard.Focus(VideoViewport);
    }

    public void TogglePlayEditMode()
    {
        if (_controller is null) return;
        var next = _controller.InputEngine.Mode == DexX.Input.Models.InputMode.Play ? DexX.Input.Models.InputMode.Edit : DexX.Input.Models.InputMode.Play;
        _controller.InputEngine.Mode = next;
        ModeToggleButton.Content = next == DexX.Input.Models.InputMode.Play ? "Mode: PLAY" : "Mode: EDIT (Paused)";
        ModeToggleButton.Background = next == DexX.Input.Models.InputMode.Play
            ? (Brush)FindResource("AccentBrush")
            : (Brush)FindResource("WarningBrush");
        _controller.RaiseToast(next == DexX.Input.Models.InputMode.Play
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
                if (ProfileCombo.Items[i] is ComboBoxItem ci && ci.Tag is ControlProfile cp && cp.Id == targetId)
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
        // Coalesce incoming frames so slow PCs never build an unbounded WPF Dispatcher queue (FR-037 / FR-054).
        Interlocked.Exchange(ref _pendingFrame, frame);
        if (Interlocked.Exchange(ref _renderScheduled, 1) != 0)
        {
            return;
        }

        Dispatcher.BeginInvoke(DispatcherPriority.Render, () =>
        {
            try
            {
                var latest = Interlocked.Exchange(ref _pendingFrame, null);
                if (latest is null)
                {
                    return;
                }

                if (_bitmap is null || _frameWidth != latest.Width || _frameHeight != latest.Height)
                {
                    // Allocate WriteableBitmap only when stream dimensions change (FR-052).
                    _frameWidth = latest.Width;
                    _frameHeight = latest.Height;
                    _bitmap = new WriteableBitmap(latest.Width, latest.Height, 96, 96, PixelFormats.Bgra32, null);
                    StreamImage.Source = _bitmap;
                    UpdateImageLayout();
                }

                _bitmap.WritePixels(
                    new Int32Rect(0, 0, latest.Width, latest.Height),
                    latest.BgraPixels,
                    latest.Stride,
                    0);

                if (EmptyStatePanel.Visibility == Visibility.Visible)
                {
                    EmptyStatePanel.Visibility = Visibility.Collapsed;
                }
            }
            finally
            {
                Interlocked.Exchange(ref _renderScheduled, 0);
            }
        });
    }

    private void UpdateConnectionOverlay()
    {
        if (_controller is null) return;
        var streaming = _controller.SessionManager.StateMachine.Current == ConnectionState.Streaming || _controller.ScrcpyClient.IsConnected;
        if (!streaming)
        {
            EmptyStatePanel.Visibility = Visibility.Visible;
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
        if (_controller is null || _frameWidth <= 0 || _frameHeight <= 0)
        {
            return;
        }

        _activeRect = ViewportTransform.ComputeDisplayRect(
            VideoViewport.ActualWidth,
            VideoViewport.ActualHeight,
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
                    FontWeight = FontWeights.SemiBold,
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
        var bitrate = _controller.VideoDecoder.GetMeasuredBitrateMbps();
        var eff = _controller.ScrcpyClient.EffectiveConfig;
        var fpsText = fps.HasValue ? $"{fps.Value:F1} FPS" : "Not available";
        var brText = bitrate.HasValue ? $"{bitrate.Value:F2} Mbps" : "Not available";
        var dropped = _controller.VideoDecoder.FramesDropped;
        var dec = eff?.EffectiveDecoder ?? "Unknown";
        var audio = eff?.AudioActive == true ? "Audio: On" : "Audio: Off/Unsupported";

        StatsText.Text = $"{fpsText} · {eff?.VideoWidth}×{eff?.VideoHeight} · {brText} · Drop {dropped} · {dec} · {audio} · Release: Ctrl+Alt+R";

        if (_controller.Recorder.IsRecording)
        {
            RecordingStatusText.Text = $"REC {_controller.Recorder.Elapsed:mm\\:ss}";
        }
        else
        {
            RecordingStatusText.Text = string.Empty;
        }
    }

    private void VideoViewport_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateImageLayout();

    private void ScaleMode_Changed(object sender, SelectionChangedEventArgs e)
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

    private void ProfileCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressProfileChange || _controller is null) return;
        _activeProfile = (ProfileCombo.SelectedItem as ComboBoxItem)?.Tag as ControlProfile;
        _controller.SetActiveProfile(_activeProfile);
        RenderKeyOverlay();
    }

    private void OverlayToggle_Changed(object sender, RoutedEventArgs e) => RenderKeyOverlay();
    private void ModeToggle_Click(object sender, RoutedEventArgs e) => TogglePlayEditMode();
    private void Fullscreen_Click(object sender, RoutedEventArgs e) => _toggleFullscreen?.Invoke();
    private void OpenControls_Click(object sender, RoutedEventArgs e) => _openControls?.Invoke();

    private void Viewport_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_controller is null) return;
        VideoViewport.Focus();
        Keyboard.Focus(VideoViewport);
        var pos = e.GetPosition(VideoViewport);
        _lastMousePos = pos;
        _hasLastMousePos = true;

        if (_controller.InputEngine.HandleBindingDown("Mouse.Left"))
        {
            VideoViewport.CaptureMouse();
            e.Handled = true;
            return;
        }

        if (ViewportTransform.TryViewportToNormalized(pos.X, pos.Y, _activeRect, out var norm))
        {
            _activeDirectMousePrimary = true;
            _controller.InputEngine.HandleDirectMouseDown(norm, AndroidMotionButtons.Primary);
            VideoViewport.CaptureMouse();
        }
    }

    private void Viewport_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_controller is null) return;
        var pos = e.GetPosition(VideoViewport);
        var handledByMapping = _controller.InputEngine.HandleBindingUp("Mouse.Left");
        if (_activeDirectMousePrimary)
        {
            _activeDirectMousePrimary = false;
            var norm = ViewportTransform.TryViewportToNormalized(pos.X, pos.Y, _activeRect, out var n)
                ? n
                : new NormalizedPoint(0.5, 0.5);
            _controller.InputEngine.HandleDirectMouseUp(norm, AndroidMotionButtons.Primary);
        }
        else if (handledByMapping)
        {
            e.Handled = true;
        }

        if (VideoViewport.IsMouseCaptured) VideoViewport.ReleaseMouseCapture();
    }

    private void Viewport_RightMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_controller is null) return;
        VideoViewport.Focus();
        Keyboard.Focus(VideoViewport);
        var pos = e.GetPosition(VideoViewport);
        if (_controller.InputEngine.HandleBindingDown("Mouse.Right"))
        {
            VideoViewport.CaptureMouse();
            e.Handled = true;
            return;
        }

        if (ViewportTransform.TryViewportToNormalized(pos.X, pos.Y, _activeRect, out var norm))
        {
            _activeDirectMouseSecondary = true;
            _controller.InputEngine.HandleDirectMouseDown(norm, AndroidMotionButtons.Secondary);
        }
    }

    private void Viewport_RightMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_controller is null) return;
        var pos = e.GetPosition(VideoViewport);
        var handledByMapping = _controller.InputEngine.HandleBindingUp("Mouse.Right");
        if (_activeDirectMouseSecondary)
        {
            _activeDirectMouseSecondary = false;
            if (ViewportTransform.TryViewportToNormalized(pos.X, pos.Y, _activeRect, out var norm))
            {
                _controller.InputEngine.HandleDirectMouseUp(norm, AndroidMotionButtons.Secondary);
            }
        }
        else if (handledByMapping)
        {
            e.Handled = true;
        }

        if (VideoViewport.IsMouseCaptured) VideoViewport.ReleaseMouseCapture();
    }

    private void Viewport_AuxMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_controller is null) return;
        var token = e.ChangedButton switch
        {
            MouseButton.Middle => "Mouse.Middle",
            MouseButton.XButton1 => "Mouse.X1",
            MouseButton.XButton2 => "Mouse.X2",
            _ => null
        };
        if (token is not null && _controller.InputEngine.HandleBindingDown(token))
        {
            e.Handled = true;
        }
    }

    private void Viewport_AuxMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_controller is null) return;
        var token = e.ChangedButton switch
        {
            MouseButton.Middle => "Mouse.Middle",
            MouseButton.XButton1 => "Mouse.X1",
            MouseButton.XButton2 => "Mouse.X2",
            _ => null
        };
        if (token is not null && _controller.InputEngine.HandleBindingUp(token))
        {
            e.Handled = true;
        }
    }

    private void Viewport_MouseLeave(object sender, MouseEventArgs e)
    {
        _hasLastMousePos = false;
    }

    private void Viewport_MouseMove(object sender, MouseEventArgs e)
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

    private void Viewport_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_controller is null) return;
        var pos = e.GetPosition(VideoViewport);
        if (ViewportTransform.TryViewportToNormalized(pos.X, pos.Y, _activeRect, out var norm))
        {
            _controller.InputEngine.HandleMouseWheel(norm, 0, Math.Sign(e.Delta));
        }
    }

    private void Viewport_KeyDown(object sender, KeyEventArgs e)
    {
        if (_controller is null) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var token = $"Key.{key}";
        if (_controller.InputEngine.HandleBindingDown(token, e.IsRepeat))
        {
            e.Handled = true;
        }
    }

    private void Viewport_KeyUp(object sender, KeyEventArgs e)
    {
        if (_controller is null) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var token = $"Key.{key}";
        if (_controller.InputEngine.HandleBindingUp(token))
        {
            e.Handled = true;
        }
    }

    private void Viewport_LostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        // Release stuck inputs immediately on focus loss (FR-065).
        _hasLastMousePos = false;
        _activeDirectMousePrimary = false;
        _activeDirectMouseSecondary = false;
        _controller?.InputEngine.ReleaseAllActiveInputs();
    }

    private void AudioMute_Click(object sender, RoutedEventArgs e)
    {
        if (_controller is null) return;
        _controller.Settings.Audio.Muted = !_controller.Settings.Audio.Muted;
        _controller.SaveSettings();
        AudioMuteButton.Content = _controller.Settings.Audio.Muted ? "Unmute" : "Mute";
    }

    private void AudioVolume_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_controller is null) return;
        _controller.Settings.Audio.Volume = AudioVolumeSlider.Value;
        _controller.AudioSink.Volume = AudioVolumeSlider.Value;
    }

    private void AudioVolume_Persist(object sender, MouseEventArgs e)
    {
        _controller?.SaveSettings();
    }

    private async void Screenshot_Click(object sender, RoutedEventArgs e)
    {
        if (_controller is null) return;
        try
        {
            var dir = _controller.GetDefaultScreenshotDirectory();
            System.IO.Directory.CreateDirectory(dir);
            var outPath = System.IO.Path.Combine(dir, $"DEX-X-{DateTime.Now:yyyyMMdd-HHmmss}.png");

            if (_bitmap is not null)
            {
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(_bitmap));
                using var fs = new System.IO.FileStream(outPath, System.IO.FileMode.Create);
                encoder.Save(fs);
                _controller.RaiseToast($"Screenshot saved: {outPath}");
                return;
            }

            if (_controller.SessionManager.SelectedDevice is { State: AdbDeviceState.Device } dev)
            {
                var png = await _controller.AdbClient.CaptureScreenshotPngAsync(dev.Serial);
                await System.IO.File.WriteAllBytesAsync(outPath, png);
                _controller.RaiseToast($"Screenshot saved: {outPath}");
                return;
            }

            MessageBox.Show("No active stream frame or connected device to capture.", "Screenshot Unavailable", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Screenshot Failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void Record_Click(object sender, RoutedEventArgs e)
    {
        if (_controller is null) return;
        if (_controller.Recorder.IsRecording)
        {
            var saved = await _controller.Recorder.StopAsync();
            RecordButton.Content = "Record";
            _controller.RaiseToast($"Recording saved: {saved}");
            return;
        }

        if (!_controller.ScrcpyClient.IsConnected)
        {
            MessageBox.Show("Start live screen streaming before recording.", "Not Streaming", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            var dir = _controller.GetDefaultRecordingDirectory();
            System.IO.Directory.CreateDirectory(dir);
            var path = System.IO.Path.Combine(dir, $"DEX-X-recording-{DateTime.Now:yyyyMMdd-HHmmss}.mkv");
            _controller.Recorder.Start(path, _controller.Settings.Streaming.VideoCodec);
            RecordButton.Content = "Stop Rec";
            _controller.RaiseToast($"Recording to: {path}");
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Recording Failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void NavBack_Click(object sender, RoutedEventArgs e) => _controller?.InputEngine.SendNavigationAction("back");
    private void NavHome_Click(object sender, RoutedEventArgs e) => _controller?.InputEngine.SendNavigationAction("home");
    private void NavRecents_Click(object sender, RoutedEventArgs e) => _controller?.InputEngine.SendNavigationAction("recents");
    private void NavRotate_Click(object sender, RoutedEventArgs e) => _controller?.InputEngine.SendNavigationAction("rotate");

    private void NavScreenOff_Click(object sender, RoutedEventArgs e)
    {
        var ok = MessageBox.Show(
            "This turns off the physical phone display while keeping USB streaming active (saves battery/heat).\n\nNot all Android OEMs support this identically. Press 'Screen On' or the phone power button to restore.\n\nContinue?",
            "Turn Phone Screen Off",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (ok == MessageBoxResult.Yes)
        {
            _controller?.InputEngine.SendNavigationAction("screen-off");
        }
    }

    private void NavScreenOn_Click(object sender, RoutedEventArgs e) => _controller?.InputEngine.SendNavigationAction("screen-on");
}
