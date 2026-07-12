using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OBSWebsocketDotNet;
using OBSWebsocketDotNet.Communication;
using RumbleStreamCompanion.Core.Configuration;
using RumbleStreamCompanion.Core.Interfaces;

namespace RumbleStreamCompanion.Obs;

/// <summary>
/// Production implementation of <see cref="IObsBridge"/> that connects to OBS Studio's
/// built-in WebSocket server (obs-websocket 5.x protocol) via the
/// <c>obs-websocket-dotnet</c> NuGet package.
///
/// Responsibilities:
///   - Connection management with configurable host/port/password
///   - Automatic reconnection on disconnect (up to max retries with backoff)
///   - Scene item ID caching (invalidated on reconnect)
///   - Delegates action execution to <see cref="ObsActionExecutor"/>
///   - Exposes <see cref="IsConnected"/> and <see cref="LastPingTime"/> for dashboard status
/// </summary>
public sealed class ObsBridge : IObsBridge, IDisposable
{
    private readonly OBSWebsocket _obs;
    private readonly ObsActionExecutor _actionExecutor;
    private readonly SceneItemIdCache _sceneItemIdCache;
    private readonly IOptionsMonitor<ObsOptions> _options;
    private readonly ILogger<ObsBridge> _logger;

    private readonly SemaphoreSlim _connectLock = new(1, 1);
    private bool _disposed;
    private int _reconnectAttempts;

    /// <summary>Maximum consecutive reconnect attempts before giving up until next action call.</summary>
    private const int MaxReconnectAttempts = 5;

    /// <summary>Base delay between reconnect attempts, doubled each retry (exponential backoff).</summary>
    private static readonly TimeSpan BaseReconnectDelay = TimeSpan.FromSeconds(2);

    public ObsBridge(
        IOptionsMonitor<ObsOptions> options,
        ILogger<ObsBridge> logger,
        ILogger<ObsActionExecutor> executorLogger,
        ILogger<SceneItemIdCache> cacheLogger)
    {
        _options = options;
        _logger = logger;

        _obs = new OBSWebsocket();
        _sceneItemIdCache = new SceneItemIdCache(cacheLogger);
        _actionExecutor = new ObsActionExecutor(_obs, _sceneItemIdCache, executorLogger);

        // Subscribe to connection events.
        _obs.Connected += OnConnected;
        _obs.Disconnected += OnDisconnected;
    }

    /// <summary>Whether the OBS WebSocket connection is currently active.</summary>
    public bool IsConnected => _obs.IsConnected;

    /// <summary>
    /// The last time a successful communication occurred with OBS.
    /// <see langword="null"/> if never connected.
    /// </summary>
    public DateTimeOffset? LastPingTime { get; private set; }

    /// <inheritdoc />
    public async Task ExecuteAsync(string actionName, string targetName, CancellationToken cancellationToken)
    {
        if (!_obs.IsConnected)
        {
            await TryConnectAsync(cancellationToken);

            if (!_obs.IsConnected)
            {
                _logger.LogDebug(
                    "OBS not connected. Skipping action {ActionName}:{TargetName}",
                    actionName, targetName);
                return;
            }
        }

        try
        {
            await _actionExecutor.ExecuteAsync(actionName, targetName, cancellationToken);
            LastPingTime = DateTimeOffset.UtcNow;
            _reconnectAttempts = 0;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "OBS action failed: {ActionName}:{TargetName}",
                actionName, targetName);
        }
    }

    /// <summary>
    /// Attempts to connect to the OBS WebSocket server using the current configuration.
    /// Thread-safe — concurrent callers will wait for the first attempt to complete.
    /// </summary>
    public async Task TryConnectAsync(CancellationToken cancellationToken)
    {
        if (_obs.IsConnected)
            return;

        if (!await _connectLock.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken))
            return;

        try
        {
            if (_obs.IsConnected)
                return;

            var config = _options.CurrentValue;
            var url = $"ws://{config.Host}:{config.Port}";

            _logger.LogInformation("Connecting to OBS WebSocket at {Url}...", url);

            _obs.ConnectAsync(url, config.Password);

            // Give the async connect a moment to complete.
            // The ConnectAsync in obs-websocket-dotnet is fire-and-forget;
            // the Connected event fires when the handshake completes.
            await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);

            if (_obs.IsConnected)
            {
                _logger.LogInformation("Connected to OBS WebSocket at {Url}", url);
                _reconnectAttempts = 0;
            }
            else
            {
                _logger.LogWarning("Could not connect to OBS WebSocket at {Url}. OBS actions will be skipped.", url);
            }
        }
        catch (OperationCanceledException)
        {
            // Shutting down — don't log as error.
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to connect to OBS WebSocket");
        }
        finally
        {
            _connectLock.Release();
        }
    }

    /// <summary>
    /// Attempts to reconnect with exponential backoff. Called from the Disconnected event handler.
    /// </summary>
    private async Task TryReconnectAsync()
    {
        if (_disposed)
            return;

        if (_reconnectAttempts >= MaxReconnectAttempts)
        {
            _logger.LogWarning(
                "OBS reconnect: giving up after {Attempts} attempts. Will retry on next action call.",
                MaxReconnectAttempts);
            _reconnectAttempts = 0;
            return;
        }

        _reconnectAttempts++;
        var delay = BaseReconnectDelay * Math.Pow(2, _reconnectAttempts - 1);

        _logger.LogInformation(
            "OBS reconnect: attempt {Attempt}/{Max} in {Delay:F1}s...",
            _reconnectAttempts, MaxReconnectAttempts, delay.TotalSeconds);

        await Task.Delay(delay);

        if (_disposed || _obs.IsConnected)
            return;

        try
        {
            var config = _options.CurrentValue;
            var url = $"ws://{config.Host}:{config.Port}";
            _obs.ConnectAsync(url, config.Password);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "OBS reconnect attempt {Attempt} failed", _reconnectAttempts);
        }
    }

    private void OnConnected(object? sender, EventArgs e)
    {
        _logger.LogInformation("OBS WebSocket connected");
        LastPingTime = DateTimeOffset.UtcNow;
        _reconnectAttempts = 0;

        // Scene item IDs may have changed while disconnected.
        _sceneItemIdCache.Clear();
    }

    private void OnDisconnected(object? sender, ObsDisconnectionInfo info)
    {
        _logger.LogWarning(
            "OBS WebSocket disconnected: {Reason}",
            info.DisconnectReason);

        // Fire-and-forget reconnect — don't block the event handler.
        _ = TryReconnectAsync();
    }

    /// <summary>
    /// Disconnects from OBS and releases resources.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;

        _obs.Connected -= OnConnected;
        _obs.Disconnected -= OnDisconnected;

        if (_obs.IsConnected)
        {
            try
            {
                _obs.Disconnect();
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Error during OBS disconnect on dispose");
            }
        }

        _connectLock.Dispose();
    }
}
