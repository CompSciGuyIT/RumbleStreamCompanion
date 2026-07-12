using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RumbleStreamCompanion.Core.Configuration;
using RumbleStreamCompanion.Core.Interfaces;
using RumbleStreamCompanion.Core.Models.Diagnostics;
using RumbleStreamCompanion.Core.Models.Events;
using RumbleStreamCompanion.Core.Models.RumbleApi;
using RumbleStreamCompanion.Core.Models.Session;
using RumbleStreamCompanion.Core.Results;

namespace RumbleStreamCompanion.Services.Polling;

/// <summary>
/// <see cref="BackgroundService"/> that drives the core event loop:
/// poll Rumble API → diff snapshots → write events to the main Channel.
/// Also records viewer samples and API health entries in <see cref="SessionStore"/>,
/// and feeds <see cref="PollHealthTracker"/> for the watchdog.
/// </summary>
public sealed class RumblePollingService : BackgroundService
{
    private readonly IRumbleApiClient _apiClient;
    private readonly IEventDiffService _diffService;
    private readonly ISchemaMonitorService _schemaMonitor;
    private readonly SessionStore _sessionStore;
    private readonly PollHealthTracker _pollTracker;
    private readonly ChannelWriter<StreamEvent> _channelWriter;
    private readonly ILogger<RumblePollingService> _logger;
    private readonly PollingOptions _pollingOptions;

    private readonly IOptionsMonitor<RumbleApiOptions> _rumbleOptions;

    private RumbleLivestreamResponse? _lastSnapshot;
    private int _pollsSinceLastSample;
    private bool _isLive;
    private bool _noKeyWarningLogged;

    public RumblePollingService(
        IRumbleApiClient apiClient,
        IEventDiffService diffService,
        ISchemaMonitorService schemaMonitor,
        SessionStore sessionStore,
        PollHealthTracker pollTracker,
        ChannelWriter<StreamEvent> channelWriter,
        IOptions<PollingOptions> pollingOptions,
        IOptionsMonitor<RumbleApiOptions> rumbleOptions,
        ILogger<RumblePollingService> logger)
    {
        _apiClient = apiClient;
        _diffService = diffService;
        _schemaMonitor = schemaMonitor;
        _sessionStore = sessionStore;
        _pollTracker = pollTracker;
        _channelWriter = channelWriter;
        _pollingOptions = pollingOptions.Value;
        _rumbleOptions = rumbleOptions;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("RumblePollingService started");

        // Small startup delay to allow other services to initialise.
        await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = await PollOnceAsync(stoppingToken);
            await Task.Delay(delay, stoppingToken);
        }

        _logger.LogInformation("RumblePollingService stopped");
    }

    /// <summary>
    /// Executes a single poll cycle. Returns the delay before the next poll.
    /// Exposed as internal for testing.
    /// </summary>
    internal async Task<TimeSpan> PollOnceAsync(CancellationToken cancellationToken)
    {
        // Phase 15a — graceful no-key handling. Skip the HTTP call entirely when
        // the user has not yet configured their API key. Log a single warning the
        // first time we hit this state; reset the flag once a key arrives so a
        // later removal also surfaces.
        var rumbleOptions = _rumbleOptions.CurrentValue;
        // Demo mode (B.8.2) supplies synthetic data and needs no API key, so don't pause.
        if (string.IsNullOrWhiteSpace(rumbleOptions.ApiKey) && !rumbleOptions.UseSampleData)
        {
            if (!_noKeyWarningLogged)
            {
                _logger.LogWarning(
                    "No Rumble API key configured — polling is paused. "
                    + "Set your key in the dashboard Settings page.");
                _noKeyWarningLogged = true;
            }

            return TimeSpan.FromSeconds(_pollingOptions.OfflineIntervalSeconds);
        }

        _noKeyWarningLogged = false;

        var result = await _apiClient.PollAsync(cancellationToken);

        switch (result)
        {
            case RumbleApiResult.Success success:
                return await HandleSuccessAsync(success, cancellationToken);

            case RumbleApiResult.RateLimited rateLimited:
                HandleRateLimited(rateLimited);
                var retryDelay = rateLimited.RetryAfterSeconds ?? 30;
                return TimeSpan.FromSeconds(retryDelay);

            case RumbleApiResult.NetworkError networkError:
                HandleNetworkError(networkError);
                return TimeSpan.FromSeconds(GetCurrentIntervalSeconds() * 2);

            case RumbleApiResult.HttpError httpError:
                HandleHttpError(httpError);
                return TimeSpan.FromSeconds(GetCurrentIntervalSeconds() * 2);

            case RumbleApiResult.ParseError parseError:
                HandleParseError(parseError);
                return TimeSpan.FromSeconds(GetCurrentIntervalSeconds());

            default:
                _logger.LogWarning("Unknown RumbleApiResult type: {Type}", result.GetType().Name);
                return TimeSpan.FromSeconds(GetCurrentIntervalSeconds());
        }
    }

    private async Task<TimeSpan> HandleSuccessAsync(
        RumbleApiResult.Success success,
        CancellationToken cancellationToken)
    {
        var currentSnapshot = success.Data;

        // Record successful poll for watchdog.
        _pollTracker.RecordSuccess();

        // Run schema drift check on every successful response.
        _schemaMonitor.Inspect(currentSnapshot);

        // Determine if currently live.
        _isLive = currentSnapshot.Livestreams is { Count: > 0 }
            && currentSnapshot.Livestreams[0].IsLive;

        // Diff against previous snapshot.
        var events = _diffService.Diff(currentSnapshot, _lastSnapshot);
        _lastSnapshot = currentSnapshot;

        // Write events to the main channel.
        foreach (var streamEvent in events)
        {
            _sessionStore.ProcessEvent(streamEvent);
            await _channelWriter.WriteAsync(streamEvent, cancellationToken);
        }

        // Flush milestones from SessionStore and broadcast them too.
        var milestones = _sessionStore.FlushPendingMilestones();
        foreach (var milestone in milestones)
        {
            _sessionStore.ProcessEvent(milestone);
            await _channelWriter.WriteAsync(milestone, cancellationToken);
        }

        // B.8.1: keep the session's like + viewer meta current for overlay hydration.
        if (_isLive && currentSnapshot.Livestreams is { Count: > 0 })
        {
            _sessionStore.UpdateStreamMeta(
                currentSnapshot.Livestreams[0].Likes,
                currentSnapshot.Livestreams[0].WatchingNow);
        }

        // Viewer sampling — only when live.
        if (_isLive && currentSnapshot.Livestreams is { Count: > 0 })
        {
            _pollsSinceLastSample++;
            if (_pollsSinceLastSample >= _pollingOptions.ViewerSampleEveryNthPoll)
            {
                _sessionStore.AddViewerSample(currentSnapshot.Livestreams[0].WatchingNow);
                _pollsSinceLastSample = 0;
            }
        }

        return TimeSpan.FromSeconds(GetCurrentIntervalSeconds());
    }

    private void HandleRateLimited(RumbleApiResult.RateLimited rateLimited)
    {
        _logger.LogWarning("Rate limited by Rumble API. Retry after {Seconds}s",
            rateLimited.RetryAfterSeconds);

        _pollTracker.RecordFailure();

        _sessionStore.AddHealthEntry(new ApiHealthEntry
        {
            Timestamp = rateLimited.Timestamp,
            Severity = DiagnosticSeverity.Error,
            Category = DiagnosticCategory.RateLimit,
            Message = $"Rumble API rate limit hit. Retrying in {rateLimited.RetryAfterSeconds ?? 30} seconds."
        });
    }

    private void HandleNetworkError(RumbleApiResult.NetworkError networkError)
    {
        _logger.LogWarning("Network error polling Rumble API: {Message}", networkError.Message);

        _pollTracker.RecordFailure();

        _sessionStore.AddHealthEntry(new ApiHealthEntry
        {
            Timestamp = networkError.Timestamp,
            Severity = DiagnosticSeverity.Warning,
            Category = DiagnosticCategory.Network,
            Message = networkError.Message
        });
    }

    private void HandleHttpError(RumbleApiResult.HttpError httpError)
    {
        _logger.LogWarning("HTTP {StatusCode} from Rumble API: {Reason}",
            httpError.StatusCode, httpError.Message);

        _pollTracker.RecordFailure();

        _sessionStore.AddHealthEntry(new ApiHealthEntry
        {
            Timestamp = httpError.Timestamp,
            Severity = DiagnosticSeverity.Warning,
            Category = DiagnosticCategory.HttpStatus,
            Message = $"HTTP {httpError.StatusCode}: {httpError.Message}"
        });
    }

    private void HandleParseError(RumbleApiResult.ParseError parseError)
    {
        _logger.LogWarning("Parse error from Rumble API: {Message}", parseError.Message);

        _pollTracker.RecordFailure();

        _sessionStore.AddHealthEntry(new ApiHealthEntry
        {
            Timestamp = parseError.Timestamp,
            Severity = DiagnosticSeverity.Warning,
            Category = DiagnosticCategory.Parse,
            Message = parseError.Message
        });
    }

    private int GetCurrentIntervalSeconds()
    {
        return _isLive
            ? _pollingOptions.LiveIntervalSeconds
            : _pollingOptions.OfflineIntervalSeconds;
    }
}
