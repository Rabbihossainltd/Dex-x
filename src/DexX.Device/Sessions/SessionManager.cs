using DexX.Core.Interfaces;
using DexX.Core.Models;
using DexX.Core.State;

namespace DexX.Device.Sessions;

public sealed class SessionManager : ISessionManager
{
    private readonly IAdbClient _adbClient;
    private readonly ILoggerService? _logger;
    private readonly Func<string?>? _preferredSerialProvider;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private readonly object _devicesLock = new();

    private IReadOnlyList<AndroidDeviceInfo> _discoveredDevices = Array.Empty<AndroidDeviceInfo>();
    private string? _selectedSerial;
    private string? _adbVersion;
    private bool _adbAvailable;

    public SessionStateMachine StateMachine { get; } = new(ConnectionState.AdbUnavailable);
    public string? AdbVersion => _adbVersion;
    public bool IsAdbAvailable => _adbAvailable;
    public string? LastErrorMessage { get; private set; }
    public DexXErrorCode? LastErrorCode { get; private set; }

    public event EventHandler<IReadOnlyList<AndroidDeviceInfo>>? DevicesChanged;
    public event EventHandler<AndroidDeviceInfo?>? SelectedDeviceChanged;
    public event EventHandler<(DexXErrorCode Code, string Message)>? ErrorOccurred;

    public IReadOnlyList<AndroidDeviceInfo> DiscoveredDevices
    {
        get { lock (_devicesLock) { return _discoveredDevices; } }
    }

    public AndroidDeviceInfo? SelectedDevice
    {
        get
        {
            lock (_devicesLock)
            {
                if (_selectedSerial is null)
                {
                    return null;
                }

                return _discoveredDevices.FirstOrDefault(d => d.Serial == _selectedSerial);
            }
        }
    }

    public SessionManager(IAdbClient adbClient, ILoggerService? logger = null, Func<string?>? preferredSerialProvider = null)
    {
        _adbClient = adbClient;
        _logger = logger;
        _preferredSerialProvider = preferredSerialProvider;
    }

    public async Task RefreshDevicesAsync(CancellationToken cancellationToken = default)
    {
        if (!await _refreshLock.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        try
        {
            var availability = await _adbClient.CheckAvailabilityAsync(cancellationToken).ConfigureAwait(false);
            _adbAvailable = availability.IsAvailable;
            _adbVersion = availability.Version;

            if (!availability.IsAvailable)
            {
                UpdateDevices(Array.Empty<AndroidDeviceInfo>());
                LastErrorCode = availability.ErrorCode ?? DexXErrorCode.AdbMissing;
                LastErrorMessage = availability.Message;
                StateMachine.TryTransition(ConnectionState.AdbUnavailable, availability.Message);
                return;
            }

            var rawDevices = await _adbClient.ListDevicesAsync(cancellationToken).ConfigureAwait(false);
            var detailed = new List<AndroidDeviceInfo>(rawDevices.Count);
            foreach (var d in rawDevices)
            {
                if (d.State == AdbDeviceState.Device)
                {
                    try
                    {
                        detailed.Add(await _adbClient.PopulateDeviceDetailsAsync(d, cancellationToken).ConfigureAwait(false));
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        _logger?.Log(LogSeverity.Warning, "Session", "Could not fetch full device properties; keeping basic entry.", exception: ex);
                        detailed.Add(d);
                    }
                }
                else
                {
                    detailed.Add(d);
                }
            }

            UpdateDevices(detailed);

            // Never override Connecting/Disconnecting states during a background refresh.
            if (StateMachine.IsBusyTransition)
            {
                return;
            }

            var active = SelectedDevice;
            if (StateMachine.IsSessionActive)
            {
                if (active is null)
                {
                    StateMachine.TryTransition(ConnectionState.NoDevice, "USB device disconnected.");
                }
                else if (active.State == AdbDeviceState.Offline)
                {
                    StateMachine.TryTransition(ConnectionState.DeviceOffline, "Device went offline.");
                }
                else if (active.State == AdbDeviceState.Unauthorized)
                {
                    StateMachine.TryTransition(ConnectionState.DeviceUnauthorized, "Device authorization revoked.");
                }

                return;
            }

            if (active is null)
            {
                StateMachine.TryTransition(ConnectionState.NoDevice, "No Android devices detected.");
            }
            else
            {
                switch (active.State)
                {
                    case AdbDeviceState.Device:
                        LastErrorCode = null;
                        LastErrorMessage = null;
                        StateMachine.TryTransition(ConnectionState.DeviceReady, $"Ready: {active.DisplayName}");
                        break;
                    case AdbDeviceState.Unauthorized:
                        LastErrorCode = DexXErrorCode.DeviceUnauthorized;
                        LastErrorMessage = ErrorCatalog.Get(DexXErrorCode.DeviceUnauthorized).Explanation;
                        StateMachine.TryTransition(ConnectionState.DeviceUnauthorized, "Waiting for USB debugging authorization.");
                        break;
                    case AdbDeviceState.Offline:
                        LastErrorCode = DexXErrorCode.DeviceOffline;
                        LastErrorMessage = ErrorCatalog.Get(DexXErrorCode.DeviceOffline).Explanation;
                        StateMachine.TryTransition(ConnectionState.DeviceOffline, "Device reported offline.");
                        break;
                    default:
                        StateMachine.TryTransition(ConnectionState.Error, $"Device state '{active.State}' is not ready for streaming.");
                        break;
                }
            }
        }
        catch (DexXException ex)
        {
            ReportError(ex.Code, ex.Message, ex);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            ReportError(DexXErrorCode.AdbUnresponsive, ex.Message, ex);
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    public void SelectDevice(string serial)
    {
        AndroidDeviceInfo? newSelection;
        lock (_devicesLock)
        {
            var found = _discoveredDevices.FirstOrDefault(d => d.Serial == serial);
            if (found is null)
            {
                return;
            }

            _selectedSerial = serial;
            newSelection = found;
        }

        _logger?.Log(LogSeverity.Info, "Session", $"Selected device {newSelection.DisplayName} ({newSelection.ShortMaskedSerial}).");
        SelectedDeviceChanged?.Invoke(this, newSelection);
    }

    public Task BeginConnectingAsync(string serial, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        SelectDevice(serial);
        var device = SelectedDevice;
        if (device is null)
        {
            throw new DexXException(DexXErrorCode.NoDeviceConnected);
        }

        if (device.State == AdbDeviceState.Unauthorized)
        {
            throw new DexXException(DexXErrorCode.DeviceUnauthorized);
        }

        if (device.State != AdbDeviceState.Device)
        {
            throw new DexXException(DexXErrorCode.DeviceOffline, $"Device state is '{device.State}'.");
        }

        StateMachine.Transition(ConnectionState.Connecting, $"Starting session for {device.DisplayName}");
        LastErrorCode = null;
        LastErrorMessage = null;
        return Task.CompletedTask;
    }

    public Task MarkConnectedAsync(string? reason = null)
    {
        StateMachine.TryTransition(ConnectionState.Connected, reason ?? "Transport connected.");
        return Task.CompletedTask;
    }

    public Task MarkStreamingAsync(string? reason = null)
    {
        StateMachine.TryTransition(ConnectionState.Streaming, reason ?? "Live video streaming active.");
        return Task.CompletedTask;
    }

    public Task MarkRecoveringAsync(string reason)
    {
        _logger?.Log(LogSeverity.Warning, "Session", $"Entering recovery state: {reason}");
        StateMachine.TryTransition(ConnectionState.Recovering, reason);
        return Task.CompletedTask;
    }

    public Task DisconnectAsync(string reason, CancellationToken cancellationToken = default)
    {
        if (StateMachine.Current is ConnectionState.Connecting or ConnectionState.Connected or ConnectionState.Streaming or ConnectionState.Recovering or ConnectionState.Error)
        {
            StateMachine.TryTransition(ConnectionState.Disconnecting, reason);
        }

        var selected = SelectedDevice;
        var nextState = !_adbAvailable
            ? ConnectionState.AdbUnavailable
            : selected is null
                ? ConnectionState.NoDevice
                : selected.State switch
                {
                    AdbDeviceState.Device => ConnectionState.DeviceReady,
                    AdbDeviceState.Unauthorized => ConnectionState.DeviceUnauthorized,
                    AdbDeviceState.Offline => ConnectionState.DeviceOffline,
                    _ => ConnectionState.NoDevice
                };

        StateMachine.TryTransition(nextState, reason);
        _logger?.Log(LogSeverity.Info, "Session", $"Session disconnected ({reason}). State -> {StateMachine.Current}.");
        return Task.CompletedTask;
    }

    public void ReportError(DexXErrorCode code, string? details = null, Exception? ex = null)
    {
        var guidance = ErrorCatalog.Get(code);
        var message = string.IsNullOrWhiteSpace(details) ? guidance.Explanation : details;
        LastErrorCode = code;
        LastErrorMessage = message;

        // Transition state FIRST so a failing log subscriber can never leave the UI stuck in "Connecting...".
        if (code == DexXErrorCode.AdbMissing)
        {
            StateMachine.TryTransition(ConnectionState.AdbUnavailable, message);
        }
        else if (code == DexXErrorCode.DeviceUnauthorized)
        {
            StateMachine.TryTransition(ConnectionState.DeviceUnauthorized, message);
        }
        else if (code == DexXErrorCode.DeviceOffline)
        {
            StateMachine.TryTransition(ConnectionState.DeviceOffline, message);
        }
        else if (code == DexXErrorCode.NoDeviceConnected)
        {
            StateMachine.TryTransition(ConnectionState.NoDevice, message);
        }
        else
        {
            StateMachine.TryTransition(ConnectionState.Error, message);
        }

        _logger?.Log(LogSeverity.Error, "Session", $"{guidance.Title}: {message}", exception: ex);
        ErrorOccurred?.Invoke(this, (code, message));
    }

    private void UpdateDevices(IReadOnlyList<AndroidDeviceInfo> nextDevices)
    {
        AndroidDeviceInfo? newSelected;
        bool selectionChanged = false;
        lock (_devicesLock)
        {
            _discoveredDevices = nextDevices;
            var prevSerial = _selectedSerial;

            if (_selectedSerial is null || nextDevices.All(d => d.Serial != _selectedSerial))
            {
                var preferred = _preferredSerialProvider?.Invoke();
                var auto = (!string.IsNullOrEmpty(preferred)
                                ? nextDevices.FirstOrDefault(d => d.Serial == preferred && d.State == AdbDeviceState.Device)
                                : null)
                           ?? nextDevices.FirstOrDefault(d => d.State == AdbDeviceState.Device)
                           ?? nextDevices.FirstOrDefault();
                _selectedSerial = auto?.Serial;
            }

            selectionChanged = prevSerial != _selectedSerial;
            newSelected = _selectedSerial is null ? null : nextDevices.FirstOrDefault(d => d.Serial == _selectedSerial);
        }

        DevicesChanged?.Invoke(this, nextDevices);
        if (selectionChanged)
        {
            SelectedDeviceChanged?.Invoke(this, newSelected);
        }
    }

    public void Dispose()
    {
        _refreshLock.Dispose();
    }
}
