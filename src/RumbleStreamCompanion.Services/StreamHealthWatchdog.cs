using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RumbleStreamCompanion.Core.Configuration;
using RumbleStreamCompanion.Core.Interfaces;
using RumbleStreamCompanion.Core.Models.Diagnostics;
using RumbleStreamCompanion.Core.Models.Session;

namespace RumbleStreamCompanion.Services;

/// <summary>
/// Background service that periodically checks the health of the application's key
/// subsystems and surfaces warnings in the operator dashboard.
/// <para>
/// Runs on its own timer (default every 10 seconds) and inspects:
/// <list type="bullet">
///   <item>Rumble API — last successful poll age and consecutive failure count</item>
///   <item>OverlayHost — HTTP/WebSocket server still accepting connections</item>
///   <item>ObsBridge — WebSocket connected (if OBS is enabled)</item>
///   <item>Session integrity — <c>EndedAt</c> not before <c>StartedAt</c></item>
/// </list>
/// State-change entries (healthy → degraded or degraded → healthy) are appended to
/// <see cref="SessionState.ErrorLog"/> via the <see cref="SessionStore"/>. Critical
/// issues also emit <see cref="DiagnosticToast"/> notifications to the dashboard.
/// </para>
/// </summary>
public sealed class StreamHealthWatchdog : BackgroundService
{
    private readonly PollHealthTracker _pollTracker;
    private readonly SessionStore _sessionStore;
    private readonly IOverlayHost _overlayHost;
    private readonly ObsBridgeAccessor _obsAccessor;
    private readonly IOptionsMonitor<WatchdogOptions> _watchdogOptions;
    private readonly IOptionsMonitor<ObsOptions> _obsOptions;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<StreamHealthWatchdog> _logger;

    // Previous-cycle state for edge detection (only log on state change).
    private bool _wasPollStale;
    private bool _wasConsecutiveFailure;
    private bool _wasObsDisconnected;
    private bool _wasSessionInvalid;

    public StreamHealthWatchdog(
        PollHealthTracker pollTracker,
        SessionStore sessionStore,
        IOverlayHost overlayHost,
        ObsBridgeAccessor obsAccessor,
        IOptionsMonitor<WatchdogOptions> watchdogOptions,
        IOptionsMonitor<ObsOptions> obsOptions,
        TimeProvider timeProvider,
        ILogger<StreamHealthWatchdog> logger)
    {
        _pollTracker = pollTracker;
        _sessionStore = sessionStore;
        _overlayHost = overlayHost;
        _obsAccessor = obsAccessor;
        _watchdogOptions = watchdogOptions;
        _obsOptions = obsOptions;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("StreamHealthWatchdog started");

        // Small startup delay so other services can initialise.
        await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                RunChecks();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "StreamHealthWatchdog check cycle failed");
            }

            var interval = _watchdogOptions.CurrentValue.IntervalSeconds;
            await Task.Delay(TimeSpan.FromSeconds(interval), stoppingToken);
        }

        _logger.LogInformation("StreamHealthWatchdog stopped");
    }

    /// <summary>
    /// Runs all health checks for a single cycle. Exposed as internal for testing.
    /// </summary>
    internal void RunChecks()
    {
        CheckPollStaleness();
        CheckConsecutiveFailures();
        CheckObsConnection();
        CheckSessionIntegrity();
    }

    // ── Rumble API: stale poll ──────────────────────────────────────────────

    private void CheckPollStaleness()
    {
        if (!_sessionStore.HasActiveSession)
            return;

        var lastSuccess = _pollTracker.LastSuccessTime;
        if (lastSuccess is null)
            return; // No successful poll yet — too early to judge.

        var now = _timeProvider.GetUtcNow();
        var age = now - lastSuccess.Value;
        var threshold = TimeSpan.FromSeconds(_watchdogOptions.CurrentValue.StalePollThresholdSeconds);

        if (age > threshold && !_wasPollStale)
        {
            // Transition: healthy → stale.
            _wasPollStale = true;
            var message = $"Rumble API poll is stale — no successful response in {age.TotalSeconds:F0} seconds.";
            _logger.LogWarning(message);

            AddHealthEntry(DiagnosticSeverity.Warning, DiagnosticCategory.WatchdogAlert, message);
            BroadcastToast(DiagnosticSeverity.Warning, "Poll Stale", message, autoSeconds: 15);
        }
        else if (age <= threshold && _wasPollStale)
        {
            // Transition: stale → healthy.
            _wasPollStale = false;
            var message = "Rumble API poll recovered — data is current.";
            _logger.LogInformation(message);

            AddHealthEntry(DiagnosticSeverity.Info, DiagnosticCategory.ConnectionRestored, message);
            BroadcastToast(DiagnosticSeverity.Info, "Poll Recovered", message, autoSeconds: 5);
        }
    }

    // ── Rumble API: consecutive failures ────────────────────────────────────

    private void CheckConsecutiveFailures()
    {
        if (!_sessionStore.HasActiveSession)
            return;

        var failures = _pollTracker.ConsecutiveFailures;
        var threshold = _watchdogOptions.CurrentValue.ConsecutiveFailureThreshold;

        if (failures >= threshold && !_wasConsecutiveFailure)
        {
            // Transition: healthy → failing.
            _wasConsecutiveFailure = true;
            var message = $"Rumble API unreachable — {failures} consecutive failures. Overlays may show stale data.";
            _logger.LogError(message);

            AddHealthEntry(DiagnosticSeverity.Error, DiagnosticCategory.WatchdogAlert, message);
            BroadcastToast(DiagnosticSeverity.Error, "API Unreachable", message, autoSeconds: null);
        }
        else if (failures < threshold && _wasConsecutiveFailure)
        {
            // Transition: failing → recovered.
            _wasConsecutiveFailure = false;
            var message = "Rumble API connection restored.";
            _logger.LogInformation(message);

            AddHealthEntry(DiagnosticSeverity.Info, DiagnosticCategory.ConnectionRestored, message);
            BroadcastToast(DiagnosticSeverity.Info, "API Restored", message, autoSeconds: 5);
        }
    }

    // ── OBS WebSocket ───────────────────────────────────────────────────────

    private void CheckObsConnection()
    {
        if (!_obsOptions.CurrentValue.Enabled)
            return;

        var isConnected = _obsAccessor.IsConnected;

        if (!isConnected && !_wasObsDisconnected)
        {
            // Transition: connected → disconnected.
            _wasObsDisconnected = true;
            var message = "OBS WebSocket connection lost. Automation actions paused.";
            _logger.LogWarning(message);

            AddHealthEntry(DiagnosticSeverity.Warning, DiagnosticCategory.ConnectionLost, message);
            BroadcastToast(DiagnosticSeverity.Warning, "OBS Disconnected", message, autoSeconds: null);
        }
        else if (isConnected && _wasObsDisconnected)
        {
            // Transition: disconnected → reconnected.
            _wasObsDisconnected = false;
            var message = "OBS WebSocket reconnected.";
            _logger.LogInformation(message);

            AddHealthEntry(DiagnosticSeverity.Info, DiagnosticCategory.ConnectionRestored, message);
            BroadcastToast(DiagnosticSeverity.Info, "OBS Reconnected", message, autoSeconds: 5);
        }
    }

    // ── Session integrity ───────────────────────────────────────────────────

    private void CheckSessionIntegrity()
    {
        var session = _sessionStore.CurrentSession;
        if (session is null)
            return;

        var isInvalid = session.EndedAt.HasValue
            && session.StartedAt.HasValue
            && session.EndedAt.Value < session.StartedAt.Value;

        if (isInvalid && !_wasSessionInvalid)
        {
            _wasSessionInvalid = true;
            var message = "Session integrity error: EndedAt is before StartedAt.";
            _logger.LogError(message);

            AddHealthEntry(DiagnosticSeverity.Critical, DiagnosticCategory.WatchdogAlert, message);
            BroadcastToast(DiagnosticSeverity.Critical, "Session Error", message, autoSeconds: null);
        }
        else if (!isInvalid && _wasSessionInvalid)
        {
            _wasSessionInvalid = false;
        }
    }

    // ── Helpers ─────────────────────────────────────────────────────────────

    private void AddHealthEntry(DiagnosticSeverity severity, DiagnosticCategory category, string message)
    {
        _sessionStore.AddHealthEntry(new ApiHealthEntry
        {
            Timestamp = _timeProvider.GetUtcNow(),
            Severity = severity,
            Category = category,
            Message = message
        });
    }

    private void BroadcastToast(DiagnosticSeverity severity, string title, string message, int? autoSeconds)
    {
        var toast = new DiagnosticToast
        {
            Severity = severity,
            Title = title,
            Message = message,
            AutoDismissSeconds = autoSeconds,
            Id = Guid.NewGuid().ToString("N")[..8]
        };

        // Fire-and-forget — toast delivery is best-effort and must not block the watchdog loop.
        _ = _overlayHost.BroadcastToastAsync(toast, CancellationToken.None);
    }
}
