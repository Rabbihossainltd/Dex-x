namespace DexX.Core.State;

/// <summary>
/// Explicit connection and session states mandated by DEX-X specification Section 5.3.
/// </summary>
public enum ConnectionState
{
    AdbUnavailable,
    NoDevice,
    DeviceUnauthorized,
    DeviceOffline,
    DeviceReady,
    Connecting,
    Connected,
    Streaming,
    Recovering,
    Disconnecting,
    Error
}

public sealed record StateTransitionEventArgs(
    ConnectionState Previous,
    ConnectionState Current,
    string? Reason,
    DateTimeOffset Timestamp);

/// <summary>
/// Thread-safe state machine enforcing valid lifecycle transitions.
/// Invalid transitions are rejected and logged via callback instead of silently corrupting state.
/// </summary>
public sealed class SessionStateMachine
{
    private static readonly IReadOnlyDictionary<ConnectionState, IReadOnlySet<ConnectionState>> AllowedTransitions =
        new Dictionary<ConnectionState, IReadOnlySet<ConnectionState>>
        {
            [ConnectionState.AdbUnavailable] = new HashSet<ConnectionState>
            {
                ConnectionState.NoDevice,
                ConnectionState.DeviceUnauthorized,
                ConnectionState.DeviceOffline,
                ConnectionState.DeviceReady,
                ConnectionState.Error
            },
            [ConnectionState.NoDevice] = new HashSet<ConnectionState>
            {
                ConnectionState.AdbUnavailable,
                ConnectionState.DeviceUnauthorized,
                ConnectionState.DeviceOffline,
                ConnectionState.DeviceReady,
                ConnectionState.Error
            },
            [ConnectionState.DeviceUnauthorized] = new HashSet<ConnectionState>
            {
                ConnectionState.AdbUnavailable,
                ConnectionState.NoDevice,
                ConnectionState.DeviceOffline,
                ConnectionState.DeviceReady,
                ConnectionState.Error
            },
            [ConnectionState.DeviceOffline] = new HashSet<ConnectionState>
            {
                ConnectionState.AdbUnavailable,
                ConnectionState.NoDevice,
                ConnectionState.DeviceUnauthorized,
                ConnectionState.DeviceReady,
                ConnectionState.Recovering,
                ConnectionState.Error
            },
            [ConnectionState.DeviceReady] = new HashSet<ConnectionState>
            {
                ConnectionState.AdbUnavailable,
                ConnectionState.NoDevice,
                ConnectionState.DeviceUnauthorized,
                ConnectionState.DeviceOffline,
                ConnectionState.Connecting,
                ConnectionState.Error
            },
            [ConnectionState.Connecting] = new HashSet<ConnectionState>
            {
                ConnectionState.Connected,
                ConnectionState.Streaming,
                ConnectionState.Disconnecting,
                ConnectionState.NoDevice,
                ConnectionState.DeviceUnauthorized,
                ConnectionState.DeviceOffline,
                ConnectionState.AdbUnavailable,
                ConnectionState.Error
            },
            [ConnectionState.Connected] = new HashSet<ConnectionState>
            {
                ConnectionState.Streaming,
                ConnectionState.Recovering,
                ConnectionState.Disconnecting,
                ConnectionState.NoDevice,
                ConnectionState.DeviceOffline,
                ConnectionState.DeviceUnauthorized,
                ConnectionState.AdbUnavailable,
                ConnectionState.Error
            },
            [ConnectionState.Streaming] = new HashSet<ConnectionState>
            {
                ConnectionState.Connected,
                ConnectionState.Recovering,
                ConnectionState.Disconnecting,
                ConnectionState.NoDevice,
                ConnectionState.DeviceOffline,
                ConnectionState.DeviceUnauthorized,
                ConnectionState.AdbUnavailable,
                ConnectionState.Error
            },
            [ConnectionState.Recovering] = new HashSet<ConnectionState>
            {
                ConnectionState.Connecting,
                ConnectionState.Connected,
                ConnectionState.Streaming,
                ConnectionState.Disconnecting,
                ConnectionState.DeviceReady,
                ConnectionState.DeviceOffline,
                ConnectionState.DeviceUnauthorized,
                ConnectionState.NoDevice,
                ConnectionState.AdbUnavailable,
                ConnectionState.Error
            },
            [ConnectionState.Disconnecting] = new HashSet<ConnectionState>
            {
                ConnectionState.DeviceReady,
                ConnectionState.NoDevice,
                ConnectionState.DeviceUnauthorized,
                ConnectionState.DeviceOffline,
                ConnectionState.AdbUnavailable,
                ConnectionState.Error
            },
            [ConnectionState.Error] = new HashSet<ConnectionState>
            {
                ConnectionState.AdbUnavailable,
                ConnectionState.NoDevice,
                ConnectionState.DeviceUnauthorized,
                ConnectionState.DeviceOffline,
                ConnectionState.DeviceReady,
                ConnectionState.Recovering,
                ConnectionState.Disconnecting
            }
        };

    private readonly object _lock = new();
    private ConnectionState _current;
    private string? _lastReason;

    public SessionStateMachine(ConnectionState initialState = ConnectionState.AdbUnavailable)
    {
        _current = initialState;
    }

    public ConnectionState Current
    {
        get { lock (_lock) { return _current; } }
    }

    public string? LastReason
    {
        get { lock (_lock) { return _lastReason; } }
    }

    public event EventHandler<StateTransitionEventArgs>? StateChanged;

    public bool IsTransitionAllowed(ConnectionState target)
    {
        lock (_lock)
        {
            return target == _current ||
                   (AllowedTransitions.TryGetValue(_current, out var allowed) && allowed.Contains(target));
        }
    }

    public bool TryTransition(ConnectionState target, string? reason = null)
    {
        StateTransitionEventArgs? args = null;
        lock (_lock)
        {
            if (target == _current)
            {
                return true;
            }

            if (!AllowedTransitions.TryGetValue(_current, out var allowed) || !allowed.Contains(target))
            {
                return false;
            }

            var prev = _current;
            _current = target;
            _lastReason = reason;
            args = new StateTransitionEventArgs(prev, target, reason, DateTimeOffset.UtcNow);
        }

        StateChanged?.Invoke(this, args);
        return true;
    }

    public void Transition(ConnectionState target, string? reason = null)
    {
        if (!TryTransition(target, reason))
        {
            throw new InvalidOperationException(
                $"Invalid state transition from '{Current}' to '{target}'" +
                (reason is not null ? $" (reason: {reason})" : string.Empty));
        }
    }

    /// <summary>
    /// Resets the state machine unconditionally during catastrophic shutdown or test teardown.
    /// </summary>
    public void ForceReset(ConnectionState state, string reason)
    {
        StateTransitionEventArgs args;
        lock (_lock)
        {
            var prev = _current;
            _current = state;
            _lastReason = reason;
            args = new StateTransitionEventArgs(prev, state, reason, DateTimeOffset.UtcNow);
        }

        if (args.Previous != args.Current)
        {
            StateChanged?.Invoke(this, args);
        }
    }

    public bool IsBusyTransition => Current is ConnectionState.Connecting or ConnectionState.Disconnecting;

    public bool IsSessionActive => Current is ConnectionState.Connected or ConnectionState.Streaming or ConnectionState.Recovering;
}
