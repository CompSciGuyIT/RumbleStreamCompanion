using System.Threading;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RumbleStreamCompanion.Core.Configuration;
using RumbleStreamCompanion.Core.Interfaces;
using RumbleStreamCompanion.Core.Models.Events;
using RumbleStreamCompanion.Core.Models.Session;

namespace RumbleStreamCompanion.Services;

/// <summary>
/// In-memory session state manager. Created when <see cref="StreamStarted"/> fires,
/// accumulates counters and event timeline for the session duration, and finalises
/// when <see cref="StreamEnded"/> fires. Emits <see cref="MilestoneReached"/> events
/// when configurable thresholds are crossed.
///
/// Thread safety (A.4): the poll loop mutates this store while the watchdog, schema
/// monitor, and dashboard/report request threads read it concurrently. Every public
/// member takes <see cref="_lock"/>, and request threads read the mutable lists only
/// through the <c>Get*Snapshot</c> accessors, which return copies built under the lock —
/// they never touch the live <see cref="SessionState"/> lists.
/// </summary>
public sealed class SessionStore : ISessionStore
{
    private readonly ILogger<SessionStore> _logger;
    private readonly SessionOptions _options;
    private readonly Lock _lock = new();

    private SessionState? _currentSession;

    public SessionStore(
        IOptions<SessionOptions> options,
        ILogger<SessionStore> logger)
    {
        _options = options.Value;
        _logger = logger;
    }

    /// <inheritdoc />
    public SessionState? CurrentSession
    {
        get { lock (_lock) { return _currentSession; } }
    }

    /// <inheritdoc />
    public bool HasActiveSession
    {
        get { lock (_lock) { return _currentSession?.IsActive == true; } }
    }

    /// <inheritdoc />
    public int HypeCount
    {
        get { lock (_lock) { return _currentSession?.HypeCount ?? 0; } }
    }

    /// <inheritdoc />
    public int IncrementHype()
    {
        lock (_lock)
        {
            if (_currentSession is null)
                return 0;
            return ++_currentSession.HypeCount;
        }
    }

    /// <inheritdoc />
    public void UpdateStreamMeta(int likes, int viewers)
    {
        lock (_lock)
        {
            if (_currentSession is null)
                return;
            _currentSession.CurrentLikes = likes;
            _currentSession.CurrentViewers = viewers;
            if (viewers > _currentSession.PeakViewers)
                _currentSession.PeakViewers = viewers;
        }
    }

    /// <inheritdoc />
    public void ProcessEvent(StreamEvent streamEvent)
    {
        lock (_lock)
        {
            switch (streamEvent)
            {
                case StreamStarted started:
                    HandleStreamStarted(started);
                    break;

                case StreamEnded ended:
                    HandleStreamEnded(ended);
                    break;

                case FollowerAdded follower:
                    HandleFollowerAdded(follower);
                    break;

                case SubscriberAdded subscriber:
                    HandleSubscriberAdded(subscriber);
                    break;

                case GiftedSubReceived giftedSub:
                    HandleGiftedSubReceived(giftedSub);
                    break;

                case RantReceived rant:
                    HandleRantReceived(rant);
                    break;

                case ChatMessageReceived chat:
                    HandleChatMessage(chat);
                    break;

                case ViewerCountChanged viewers:
                    HandleViewerCountChanged(viewers);
                    break;

                case MilestoneReached:
                    // Milestones are emitted by this class — just record in timeline.
                    AppendToTimeline(streamEvent);
                    break;

                default:
                    // ApiHealthChanged, ApiSchemaDriftDetected, and any future events
                    // are appended to the timeline but don't update counters.
                    AppendToTimeline(streamEvent);
                    break;
            }
        }
    }

    /// <inheritdoc />
    public SessionStats? GetCurrentStats()
    {
        lock (_lock)
        {
            if (_currentSession is null)
                return null;

            var duration = _currentSession.EndedAt.HasValue
                ? _currentSession.EndedAt.Value - (_currentSession.StartedAt ?? _currentSession.EndedAt.Value)
                : DateTimeOffset.UtcNow - (_currentSession.StartedAt ?? DateTimeOffset.UtcNow);

            var avgViewers = _currentSession.ViewerSamples.Count > 0
                ? _currentSession.ViewerSamples.Average(s => s.Value)
                : 0.0;

            return new SessionStats
            {
                Duration = duration,
                FollowersGained = _currentSession.FollowersGained,
                SubscribersGained = _currentSession.SubscribersGained,
                GiftedSubsCount = _currentSession.GiftedSubsCount,
                TotalRantDollars = _currentSession.TotalRantDollars,
                RantCount = _currentSession.RantCount,
                CurrentViewers = _currentSession.CurrentViewers,
                PeakViewers = _currentSession.PeakViewers,
                HypeCount = _currentSession.HypeCount,
                AverageViewers = avgViewers,
                TotalEvents = _currentSession.EventTimeline.Count
            };
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<StreamEvent> GetTimelineSnapshot(int maxCount)
    {
        lock (_lock)
        {
            if (_currentSession is null || maxCount <= 0)
                return [];
            return _currentSession.EventTimeline.TakeLast(maxCount).ToArray();
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<ChatMessageReceived> GetChatSnapshot(int maxCount)
    {
        lock (_lock)
        {
            if (_currentSession is null || maxCount <= 0)
                return [];
            return _currentSession.ChatMessages.TakeLast(maxCount).ToArray();
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<ApiHealthEntry> GetErrorLogSnapshot(int maxCount)
    {
        lock (_lock)
        {
            if (_currentSession is null || maxCount <= 0)
                return [];
            return _currentSession.ErrorLog.TakeLast(maxCount).ToArray();
        }
    }

    /// <summary>
    /// Appends an <see cref="ApiHealthEntry"/> to the current session's error log.
    /// Can be called by RumbleApiClient, SchemaMonitorService, EventDiffService, or
    /// StreamHealthWatchdog when they need to record a diagnostic entry.
    /// </summary>
    public void AddHealthEntry(ApiHealthEntry entry)
    {
        lock (_lock)
        {
            if (_currentSession is null)
                return;

            _currentSession.ErrorLog.Add(entry);

            // Enforce cap — remove oldest entries.
            while (_currentSession.ErrorLog.Count > _options.MaxErrorLogEntries)
            {
                _currentSession.ErrorLog.RemoveAt(0);
            }
        }
    }

    /// <summary>
    /// Adds a <see cref="ViewerSample"/> to the current session.
    /// Called by the polling loop at the configured sampling interval.
    /// </summary>
    public void AddViewerSample(int viewerCount)
    {
        lock (_lock)
        {
            if (_currentSession is null)
                return;

            _currentSession.ViewerSamples.Add(new ViewerSample
            {
                Value = viewerCount,
                SampledAt = DateTimeOffset.UtcNow
            });
        }
    }

    /// <summary>
    /// Returns any <see cref="MilestoneReached"/> events that should be emitted
    /// based on the current session counters. The caller should broadcast these
    /// through the event pipeline after calling <see cref="ProcessEvent"/>.
    /// </summary>
    public IReadOnlyList<MilestoneReached> FlushPendingMilestones()
    {
        lock (_lock)
        {
            if (_pendingMilestones.Count == 0)
                return [];

            var milestones = _pendingMilestones.ToList();
            _pendingMilestones.Clear();
            return milestones;
        }
    }

    // ── Private State ───────────────────────────────────────────────
    // All private handlers below run while _lock is held (entered by the public members).

    private readonly List<MilestoneReached> _pendingMilestones = [];

    // Track the last milestone thresholds to detect crossing points.
    private int _lastFollowerMilestone;
    private int _lastSubscriberMilestone;

    // ── Event Handlers ──────────────────────────────────────────────

    private void HandleStreamStarted(StreamStarted started)
    {
        _currentSession = new SessionState
        {
            SessionId = Guid.NewGuid().ToString("N"),
            StreamId = started.StreamId,
            Title = started.Title,
            Category = started.Category,
            StartedAt = started.OccurredAt
        };

        _lastFollowerMilestone = 0;
        _lastSubscriberMilestone = 0;
        _pendingMilestones.Clear();

        AppendToTimeline(started);
        _logger.LogInformation("Session started: {SessionId} for stream {StreamId}",
            _currentSession.SessionId, started.StreamId);
    }

    private void HandleStreamEnded(StreamEnded ended)
    {
        if (_currentSession is null)
            return;

        _currentSession.EndedAt = ended.OccurredAt;
        AppendToTimeline(ended);

        _logger.LogInformation("Session ended: {SessionId}, duration: {Duration}",
            _currentSession.SessionId, ended.Duration);
    }

    private void HandleFollowerAdded(FollowerAdded follower)
    {
        EnsureSessionOrIgnore();
        if (_currentSession is null) return;

        _currentSession.FollowersGained++;
        AppendToTimeline(follower);

        CheckFollowerMilestone();
    }

    private void HandleSubscriberAdded(SubscriberAdded subscriber)
    {
        EnsureSessionOrIgnore();
        if (_currentSession is null) return;

        _currentSession.SubscribersGained++;
        AppendToTimeline(subscriber);

        CheckSubscriberMilestone();
    }

    private void HandleGiftedSubReceived(GiftedSubReceived giftedSub)
    {
        EnsureSessionOrIgnore();
        if (_currentSession is null) return;

        _currentSession.GiftedSubsCount++;
        AppendToTimeline(giftedSub);
    }

    private void HandleRantReceived(RantReceived rant)
    {
        EnsureSessionOrIgnore();
        if (_currentSession is null) return;

        _currentSession.RantCount++;
        _currentSession.TotalRantDollars += rant.AmountDollars;
        AppendToTimeline(rant);
    }

    private void HandleChatMessage(ChatMessageReceived chat)
    {
        EnsureSessionOrIgnore();
        if (_currentSession is null) return;

        _currentSession.ChatMessages.Add(chat);

        // Enforce cap — remove oldest messages.
        while (_currentSession.ChatMessages.Count > _options.MaxChatRetained)
        {
            _currentSession.ChatMessages.RemoveAt(0);
        }

        // Chat messages are NOT added to EventTimeline (spec: "no raw chat" in timeline).
    }

    private void HandleViewerCountChanged(ViewerCountChanged viewers)
    {
        EnsureSessionOrIgnore();
        if (_currentSession is null) return;

        _currentSession.CurrentViewers = viewers.Current;

        if (viewers.Current > _currentSession.PeakViewers)
        {
            _currentSession.PeakViewers = viewers.Current;
        }

        AppendToTimeline(viewers);
    }

    // ── Milestone Checking ──────────────────────────────────────────

    private void CheckFollowerMilestone()
    {
        if (_options.MilestoneFollowerInterval <= 0 || _currentSession is null)
            return;

        var gained = _currentSession.FollowersGained;
        var nextThreshold = _lastFollowerMilestone + _options.MilestoneFollowerInterval;

        while (gained >= nextThreshold)
        {
            var milestone = new MilestoneReached
            {
                MilestoneType = "Followers",
                Threshold = nextThreshold,
                OccurredAt = DateTimeOffset.UtcNow
            };
            _pendingMilestones.Add(milestone);
            _lastFollowerMilestone = nextThreshold;
            nextThreshold += _options.MilestoneFollowerInterval;

            _logger.LogInformation("Milestone: {Threshold} followers gained", _lastFollowerMilestone);
        }
    }

    private void CheckSubscriberMilestone()
    {
        if (_options.MilestoneSubscriberInterval <= 0 || _currentSession is null)
            return;

        var gained = _currentSession.SubscribersGained;
        var nextThreshold = _lastSubscriberMilestone + _options.MilestoneSubscriberInterval;

        while (gained >= nextThreshold)
        {
            var milestone = new MilestoneReached
            {
                MilestoneType = "Subscribers",
                Threshold = nextThreshold,
                OccurredAt = DateTimeOffset.UtcNow
            };
            _pendingMilestones.Add(milestone);
            _lastSubscriberMilestone = nextThreshold;
            nextThreshold += _options.MilestoneSubscriberInterval;

            _logger.LogInformation("Milestone: {Threshold} subscribers gained", _lastSubscriberMilestone);
        }
    }

    // ── Helpers ──────────────────────────────────────────────────────

    private void AppendToTimeline(StreamEvent streamEvent)
    {
        _currentSession?.EventTimeline.Add(streamEvent);
    }

    private void EnsureSessionOrIgnore()
    {
        if (_currentSession is null)
        {
            _logger.LogDebug("Received event but no active session — ignoring");
        }
    }
}
