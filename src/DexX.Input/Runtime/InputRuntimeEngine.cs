using DexX.Input.Mapping;
using DexX.Input.Models;
using DexX.Input.Transform;
using DexX.Streaming.Protocol;

namespace DexX.Input.Runtime;

/// <summary>
/// Executes real keyboard/mouse/mapping input into scrcpy v3.1 control messages with strict
/// anti-stuck key &amp; pointer lifecycle tracking.
/// Call <see cref="ReleaseAllActiveInputs"/> on focus loss, escape shortcut, Edit mode switch, or disconnect.
/// </summary>
public sealed class InputRuntimeEngine : IDisposable
{
    private readonly Action<byte[]> _sendControlMessage;
    private readonly object _lock = new();

    private ControlProfile? _activeProfile;
    private InputMode _mode = InputMode.Play;
    private ushort _deviceWidth;
    private ushort _deviceHeight;
    private bool _isEnabled;

    // Active pointer tracking (pointerId -> last device coordinate)
    private readonly Dictionary<ulong, (int X, int Y)> _activePointers = new();
    private readonly Dictionary<string, ulong> _bindingToPointerId = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, CancellationTokenSource> _activeRepeaters = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, string> _heldAndroidKeyCodes = new(); // keycode -> binding token

    // Directional pad virtual touch state
    private readonly HashSet<string> _heldDpadBindings = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ulong> _dpadPointerIds = new();

    // Direct mouse pointer tracking
    private bool _mousePrimaryDown;
    private AndroidMotionButtons _mouseButtons;

    // Optional relative mouse-look (best-effort touch pan)
    private bool _relativeLookActive;
    private double _lookAnchorX = 0.72;
    private double _lookAnchorY = 0.50;
    private double _lookCursorX;
    private double _lookCursorY;
    private const ulong RelativeLookPointerId = 9999UL;

    private ulong _nextPointerId = 100;

    public InputMode Mode
    {
        get { lock (_lock) { return _mode; } }
        set
        {
            lock (_lock)
            {
                if (_mode == value) return;
                _mode = value;
                if (_mode == InputMode.Edit)
                {
                    ReleaseAllLocked();
                }
            }
        }
    }

    public bool IsEnabled
    {
        get { lock (_lock) { return _isEnabled; } }
        set
        {
            lock (_lock)
            {
                if (_isEnabled == value) return;
                _isEnabled = value;
                if (!_isEnabled)
                {
                    ReleaseAllLocked();
                }
            }
        }
    }

    public bool RelativeLookEnabled { get; set; }
    public double MouseSensitivity { get; set; } = 1.0;
    public bool InvertMouseX { get; set; }
    public bool InvertMouseY { get; set; }

    public int ActivePointerCount { get { lock (_lock) { return _activePointers.Count; } } }
    public int HeldKeyCount { get { lock (_lock) { return _heldAndroidKeyCodes.Count; } } }

    public InputRuntimeEngine(Action<byte[]> sendControlMessage)
    {
        _sendControlMessage = sendControlMessage;
    }

    public void SetStreamDimensions(int width, int height)
    {
        lock (_lock)
        {
            _deviceWidth = (ushort)Math.Clamp(width, 0, ushort.MaxValue);
            _deviceHeight = (ushort)Math.Clamp(height, 0, ushort.MaxValue);
        }
    }

    public void SetActiveProfile(ControlProfile? profile)
    {
        lock (_lock)
        {
            ReleaseAllLocked();
            _activeProfile = profile;
        }
    }

    public bool HandleBindingDown(string bindingToken, bool isRepeat = false)
    {
        if (isRepeat)
        {
            return false;
        }

        lock (_lock)
        {
            if (!_isEnabled || _mode != InputMode.Play || _deviceWidth == 0 || _deviceHeight == 0)
            {
                return false;
            }

            if (_activeProfile is not null)
            {
                // 1) Check D-pad directional bindings
                var dpad = _activeProfile.Controls.FirstOrDefault(c =>
                    c.Type == MappingControlType.DirectionalPad &&
                    c.GetActiveBindings().Any(b => string.Equals(b, bindingToken, StringComparison.OrdinalIgnoreCase)));
                if (dpad is not null)
                {
                    _heldDpadBindings.Add(bindingToken);
                    UpdateDpadTouchLocked(dpad);
                    return true;
                }

                // 2) Check tap/hold/repeat controls
                var mapped = _activeProfile.Controls.FirstOrDefault(c =>
                    c.Type != MappingControlType.DirectionalPad &&
                    string.Equals(c.Binding, bindingToken, StringComparison.OrdinalIgnoreCase));
                if (mapped is not null)
                {
                    var (dx, dy) = ViewportTransform.NormalizedToDevice(new NormalizedPoint(mapped.X, mapped.Y), _deviceWidth, _deviceHeight);
                    if (mapped.Type == MappingControlType.RepeatedTap)
                    {
                        StartRepeaterLocked(mapped, bindingToken, dx, dy);
                        return true;
                    }

                    if (_bindingToPointerId.ContainsKey(bindingToken))
                    {
                        return true;
                    }

                    var pid = AllocatePointerIdLocked();
                    _bindingToPointerId[bindingToken] = pid;
                    SendTouchLocked(AndroidMotionAction.Down, pid, dx, dy, 1.0f);
                    return true;
                }
            }

            // 3) Fallback: forward raw physical Android keycode if not mapped
            if (AndroidKeyCodes.TryMapBindingToKeyCode(bindingToken, out var keycode) && !_heldAndroidKeyCodes.ContainsKey(keycode))
            {
                _heldAndroidKeyCodes[keycode] = bindingToken;
                _sendControlMessage(ScrcpyControlMessageSerializer.SerializeInjectKeycode(AndroidKeyAction.Down, keycode));
                return true;
            }

            return false;
        }
    }

    public bool HandleBindingUp(string bindingToken)
    {
        lock (_lock)
        {
            var handled = false;

            // Stop active repeater if any
            if (_activeRepeaters.Remove(bindingToken, out var repCts))
            {
                repCts.Cancel();
                repCts.Dispose();
                handled = true;
            }

            // Release D-pad direction
            if (_heldDpadBindings.Remove(bindingToken) && _activeProfile is not null)
            {
                var dpad = _activeProfile.Controls.FirstOrDefault(c =>
                    c.Type == MappingControlType.DirectionalPad &&
                    c.GetActiveBindings().Any(b => string.Equals(b, bindingToken, StringComparison.OrdinalIgnoreCase)));
                if (dpad is not null)
                {
                    UpdateDpadTouchLocked(dpad);
                    handled = true;
                }
            }

            // Release mapped pointer
            if (_bindingToPointerId.Remove(bindingToken, out var pid))
            {
                if (_activePointers.TryGetValue(pid, out var pos))
                {
                    SendTouchLocked(AndroidMotionAction.Up, pid, pos.X, pos.Y, 0.0f);
                }

                handled = true;
            }

            // Release raw Android keycode
            var heldKey = _heldAndroidKeyCodes.FirstOrDefault(kv => string.Equals(kv.Value, bindingToken, StringComparison.OrdinalIgnoreCase));
            if (heldKey.Value is not null)
            {
                _heldAndroidKeyCodes.Remove(heldKey.Key);
                _sendControlMessage(ScrcpyControlMessageSerializer.SerializeInjectKeycode(AndroidKeyAction.Up, heldKey.Key));
                handled = true;
            }

            return handled;
        }
    }

    public void HandleDirectMouseDown(NormalizedPoint point, AndroidMotionButtons button)
    {
        lock (_lock)
        {
            if (!_isEnabled || _mode != InputMode.Play || _deviceWidth == 0 || _deviceHeight == 0)
            {
                return;
            }

            _mouseButtons |= button;
            if (button == AndroidMotionButtons.Primary) _mousePrimaryDown = true;

            var (dx, dy) = ViewportTransform.NormalizedToDevice(point, _deviceWidth, _deviceHeight);
            _activePointers[ScrcpyConstants.PointerIdMouse] = (dx, dy);
            _sendControlMessage(ScrcpyControlMessageSerializer.SerializeInjectTouchEvent(
                AndroidMotionAction.Down,
                ScrcpyConstants.PointerIdMouse,
                dx,
                dy,
                _deviceWidth,
                _deviceHeight,
                1.0f,
                button,
                _mouseButtons));
        }
    }

    public void HandleDirectMouseMove(NormalizedPoint point)
    {
        lock (_lock)
        {
            if (!_isEnabled || _mode != InputMode.Play || _deviceWidth == 0 || _deviceHeight == 0)
            {
                return;
            }

            if (!_mousePrimaryDown && _mouseButtons == AndroidMotionButtons.None)
            {
                return;
            }

            var (dx, dy) = ViewportTransform.NormalizedToDevice(point, _deviceWidth, _deviceHeight);
            _activePointers[ScrcpyConstants.PointerIdMouse] = (dx, dy);
            _sendControlMessage(ScrcpyControlMessageSerializer.SerializeInjectTouchEvent(
                AndroidMotionAction.Move,
                ScrcpyConstants.PointerIdMouse,
                dx,
                dy,
                _deviceWidth,
                _deviceHeight,
                1.0f,
                AndroidMotionButtons.None,
                _mouseButtons));
        }
    }

    public void HandleDirectMouseUp(NormalizedPoint point, AndroidMotionButtons button)
    {
        lock (_lock)
        {
            if (_deviceWidth == 0 || _deviceHeight == 0)
            {
                return;
            }

            if ((_mouseButtons & button) == 0)
            {
                return;
            }

            _mouseButtons &= ~button;
            if (button == AndroidMotionButtons.Primary) _mousePrimaryDown = false;

            var (dx, dy) = ViewportTransform.NormalizedToDevice(point, _deviceWidth, _deviceHeight);
            if (_mouseButtons == AndroidMotionButtons.None)
            {
                _activePointers.Remove(ScrcpyConstants.PointerIdMouse);
            }

            _sendControlMessage(ScrcpyControlMessageSerializer.SerializeInjectTouchEvent(
                AndroidMotionAction.Up,
                ScrcpyConstants.PointerIdMouse,
                dx,
                dy,
                _deviceWidth,
                _deviceHeight,
                0.0f,
                button,
                _mouseButtons));
        }
    }

    public void HandleMouseWheel(NormalizedPoint point, float hScroll, float vScroll)
    {
        lock (_lock)
        {
            if (!_isEnabled || _mode != InputMode.Play || _deviceWidth == 0 || _deviceHeight == 0)
            {
                return;
            }

            var (dx, dy) = ViewportTransform.NormalizedToDevice(point, _deviceWidth, _deviceHeight);
            _sendControlMessage(ScrcpyControlMessageSerializer.SerializeInjectScrollEvent(
                dx, dy, _deviceWidth, _deviceHeight, hScroll, vScroll, _mouseButtons));
        }
    }

    /// <summary>
    /// Best-effort relative look movement via touch drag anchored in the right look zone.
    /// </summary>
    public void HandleRelativeLookDelta(double deltaX, double deltaY)
    {
        lock (_lock)
        {
            if (!RelativeLookEnabled || !_isEnabled || _mode != InputMode.Play || _deviceWidth == 0 || _deviceHeight == 0)
            {
                return;
            }

            var sx = deltaX * MouseSensitivity * (InvertMouseX ? -1.0 : 1.0) / Math.Max(1.0, _deviceWidth);
            var sy = deltaY * MouseSensitivity * (InvertMouseY ? -1.0 : 1.0) / Math.Max(1.0, _deviceHeight);

            if (!_relativeLookActive)
            {
                _relativeLookActive = true;
                _lookCursorX = _lookAnchorX;
                _lookCursorY = _lookAnchorY;
                var (ax, ay) = ViewportTransform.NormalizedToDevice(new NormalizedPoint(_lookCursorX, _lookCursorY), _deviceWidth, _deviceHeight);
                SendTouchLocked(AndroidMotionAction.Down, RelativeLookPointerId, ax, ay, 1.0f);
            }

            _lookCursorX += sx;
            _lookCursorY += sy;

            // Recenter touch drag near screen bounds so camera pan stays continuous.
            if (_lookCursorX is < 0.25 or > 0.95 || _lookCursorY is < 0.10 or > 0.90)
            {
                var (ux, uy) = ViewportTransform.NormalizedToDevice(new NormalizedPoint(_lookCursorX, _lookCursorY), _deviceWidth, _deviceHeight);
                SendTouchLocked(AndroidMotionAction.Up, RelativeLookPointerId, ux, uy, 0.0f);
                _lookCursorX = _lookAnchorX;
                _lookCursorY = _lookAnchorY;
                var (ax, ay) = ViewportTransform.NormalizedToDevice(new NormalizedPoint(_lookCursorX, _lookCursorY), _deviceWidth, _deviceHeight);
                SendTouchLocked(AndroidMotionAction.Down, RelativeLookPointerId, ax, ay, 1.0f);
                return;
            }

            var (nx, ny) = ViewportTransform.NormalizedToDevice(new NormalizedPoint(_lookCursorX, _lookCursorY), _deviceWidth, _deviceHeight);
            SendTouchLocked(AndroidMotionAction.Move, RelativeLookPointerId, nx, ny, 1.0f);
        }
    }

    public void SendText(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        _sendControlMessage(ScrcpyControlMessageSerializer.SerializeInjectText(text));
    }

    public void SendNavigationAction(string action)
    {
        switch (action.ToLowerInvariant())
        {
            case "back":
                _sendControlMessage(ScrcpyControlMessageSerializer.SerializeBackOrScreenOn(AndroidKeyAction.Down));
                _sendControlMessage(ScrcpyControlMessageSerializer.SerializeBackOrScreenOn(AndroidKeyAction.Up));
                break;
            case "home":
                _sendControlMessage(ScrcpyControlMessageSerializer.SerializeInjectKeycode(AndroidKeyAction.Down, AndroidKeyCodes.Home));
                _sendControlMessage(ScrcpyControlMessageSerializer.SerializeInjectKeycode(AndroidKeyAction.Up, AndroidKeyCodes.Home));
                break;
            case "recents":
                _sendControlMessage(ScrcpyControlMessageSerializer.SerializeInjectKeycode(AndroidKeyAction.Down, AndroidKeyCodes.AppSwitch));
                _sendControlMessage(ScrcpyControlMessageSerializer.SerializeInjectKeycode(AndroidKeyAction.Up, AndroidKeyCodes.AppSwitch));
                break;
            case "rotate":
                _sendControlMessage(ScrcpyControlMessageSerializer.SerializeRotateDevice());
                break;
            case "screen-off":
                _sendControlMessage(ScrcpyControlMessageSerializer.SerializeSetDisplayPower(false));
                break;
            case "screen-on":
                _sendControlMessage(ScrcpyControlMessageSerializer.SerializeSetDisplayPower(true));
                break;
        }
    }

    /// <summary>
    /// Immediately releases every held key, mouse button, directional stick, and active repeater (FR-024 / FR-065).
    /// </summary>
    public void ReleaseAllActiveInputs()
    {
        lock (_lock)
        {
            ReleaseAllLocked();
        }
    }

    private void ReleaseAllLocked()
    {
        foreach (var rep in _activeRepeaters.Values)
        {
            rep.Cancel();
            rep.Dispose();
        }

        _activeRepeaters.Clear();
        _heldDpadBindings.Clear();
        _dpadPointerIds.Clear();
        _bindingToPointerId.Clear();
        _mousePrimaryDown = false;
        _mouseButtons = AndroidMotionButtons.None;
        _relativeLookActive = false;

        foreach (var kv in _activePointers.ToArray())
        {
            _sendControlMessage(ScrcpyControlMessageSerializer.SerializeInjectTouchEvent(
                AndroidMotionAction.Up,
                kv.Key,
                kv.Value.X,
                kv.Value.Y,
                Math.Max((ushort)1, _deviceWidth),
                Math.Max((ushort)1, _deviceHeight),
                0.0f));
        }

        _activePointers.Clear();

        foreach (var keycode in _heldAndroidKeyCodes.Keys.ToArray())
        {
            _sendControlMessage(ScrcpyControlMessageSerializer.SerializeInjectKeycode(AndroidKeyAction.Up, keycode));
        }

        _heldAndroidKeyCodes.Clear();
    }

    private void UpdateDpadTouchLocked(MappingControl dpad)
    {
        double vx = 0, vy = 0;
        if (_heldDpadBindings.Contains(dpad.LeftBinding)) vx -= 1;
        if (_heldDpadBindings.Contains(dpad.RightBinding)) vx += 1;
        if (_heldDpadBindings.Contains(dpad.UpBinding)) vy -= 1;
        if (_heldDpadBindings.Contains(dpad.DownBinding)) vy += 1;

        if (vx == 0 && vy == 0)
        {
            if (_dpadPointerIds.Remove(dpad.Id, out var existingPid) && _activePointers.TryGetValue(existingPid, out var lastPos))
            {
                SendTouchLocked(AndroidMotionAction.Up, existingPid, lastPos.X, lastPos.Y, 0.0f);
            }

            return;
        }

        var len = Math.Sqrt(vx * vx + vy * vy);
        vx /= len;
        vy /= len;

        var targetNorm = new NormalizedPoint(dpad.X + vx * dpad.Radius, dpad.Y + vy * dpad.Radius);
        var (tx, ty) = ViewportTransform.NormalizedToDevice(targetNorm, _deviceWidth, _deviceHeight);

        if (!_dpadPointerIds.TryGetValue(dpad.Id, out var pid))
        {
            pid = AllocatePointerIdLocked();
            _dpadPointerIds[dpad.Id] = pid;
            var (cx, cy) = ViewportTransform.NormalizedToDevice(new NormalizedPoint(dpad.X, dpad.Y), _deviceWidth, _deviceHeight);
            SendTouchLocked(AndroidMotionAction.Down, pid, cx, cy, 1.0f);
        }

        SendTouchLocked(AndroidMotionAction.Move, pid, tx, ty, 1.0f);
    }

    private void StartRepeaterLocked(MappingControl control, string bindingToken, int dx, int dy)
    {
        if (_activeRepeaters.ContainsKey(bindingToken))
        {
            return;
        }

        var cts = new CancellationTokenSource();
        _activeRepeaters[bindingToken] = cts;
        var interval = Math.Clamp(control.RepeatIntervalMs, 40, 5000);
        var pid = AllocatePointerIdLocked();
        var w = _deviceWidth;
        var h = _deviceHeight;

        _ = Task.Run(async () =>
        {
            var isDown = false;
            try
            {
                while (!cts.Token.IsCancellationRequested)
                {
                    _sendControlMessage(ScrcpyControlMessageSerializer.SerializeInjectTouchEvent(
                        AndroidMotionAction.Down, pid, dx, dy, w, h, 1.0f));
                    isDown = true;
                    await Task.Delay(Math.Min(35, interval / 2), cts.Token).ConfigureAwait(false);
                    _sendControlMessage(ScrcpyControlMessageSerializer.SerializeInjectTouchEvent(
                        AndroidMotionAction.Up, pid, dx, dy, w, h, 0.0f));
                    isDown = false;
                    await Task.Delay(Math.Max(15, interval - 35), cts.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                if (isDown)
                {
                    _sendControlMessage(ScrcpyControlMessageSerializer.SerializeInjectTouchEvent(
                        AndroidMotionAction.Up, pid, dx, dy, w, h, 0.0f));
                }
            }
        }, cts.Token);
    }

    private void SendTouchLocked(AndroidMotionAction action, ulong pointerId, int x, int y, float pressure)
    {
        if (action == AndroidMotionAction.Up)
        {
            _activePointers.Remove(pointerId);
        }
        else
        {
            _activePointers[pointerId] = (x, y);
        }

        _sendControlMessage(ScrcpyControlMessageSerializer.SerializeInjectTouchEvent(
            action, pointerId, x, y, _deviceWidth, _deviceHeight, pressure));
    }

    private ulong AllocatePointerIdLocked() => _nextPointerId++;

    public void Dispose() => ReleaseAllActiveInputs();
}
