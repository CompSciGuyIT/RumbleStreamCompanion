namespace RumbleStreamCompanion.Services;

/// <summary>
/// Thin accessor that lets the watchdog check OBS connection status without
/// depending directly on <c>ObsBridge</c> (which may be <c>NullObsBridge</c>).
/// <para>
/// Registered in DI; when OBS is enabled, it wraps the real <c>ObsBridge</c>.
/// When OBS is disabled, it returns <see langword="false"/> for
/// <see cref="IsConnected"/> and <see langword="null"/> for
/// <see cref="LastPingTime"/>.
/// </para>
/// It is a plain <see cref="Func{TResult}"/> wrapper with no OBS dependency, so it lives
/// in <c>.Services</c> — which therefore need not reference the <c>.Obs</c> project
/// (A.9).
/// </summary>
public sealed class ObsBridgeAccessor
{
    private readonly Func<bool> _isConnected;
    private readonly Func<DateTimeOffset?> _lastPingTime;

    /// <summary>
    /// Creates an accessor that always reports disconnected. Used when OBS is disabled.
    /// </summary>
    public ObsBridgeAccessor()
    {
        _isConnected = () => false;
        _lastPingTime = () => null;
    }

    /// <summary>
    /// Creates an accessor that delegates to the provided functions.
    /// Used when OBS is enabled, pointing at the real <c>ObsBridge</c>.
    /// </summary>
    public ObsBridgeAccessor(Func<bool> isConnected, Func<DateTimeOffset?> lastPingTime)
    {
        _isConnected = isConnected;
        _lastPingTime = lastPingTime;
    }

    /// <summary>Whether the OBS WebSocket connection is currently active.</summary>
    public bool IsConnected => _isConnected();

    /// <summary>The last time a successful OBS communication occurred, or <see langword="null"/>.</summary>
    public DateTimeOffset? LastPingTime => _lastPingTime();
}
