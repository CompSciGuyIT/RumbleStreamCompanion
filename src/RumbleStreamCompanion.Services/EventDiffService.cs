using Microsoft.Extensions.Logging;
using RumbleStreamCompanion.Core.Interfaces;
using RumbleStreamCompanion.Core.Models.Events;
using RumbleStreamCompanion.Core.Models.RumbleApi;
using RumbleStreamCompanion.Services.Dedup;

namespace RumbleStreamCompanion.Services;

/// <summary>
/// Compares consecutive Rumble API snapshots and emits normalized <see cref="StreamEvent"/>
/// records for detected changes. Uses composite-key deduplication to avoid re-emitting
/// events that are still present in the API's sliding window of recent items.
/// </summary>
public sealed class EventDiffService : IEventDiffService
{
    private readonly ILogger<EventDiffService> _logger;

    // Per-event-type seen-keys windows (capacity 100 = 2x the API's 50-item cap).
    private readonly SeenKeysWindow _seenFollowers = new(100);
    private readonly SeenKeysWindow _seenSubscribers = new(100);
    private readonly SeenKeysWindow _seenGiftedSubs = new(100);
    private readonly SeenKeysWindow _seenRants = new(100);
    private readonly SeenKeysWindow _seenChatMessages = new(100);

    // Coarse watermark — the highest-seen timestamp across all timestamped events.
    // Used as a pre-filter to skip obviously-old entries before checking the seen-keys set.
    private DateTimeOffset _lastEventTime = DateTimeOffset.MinValue;

    // Previous stream state for detecting is_live transitions and viewer count changes.
    private bool? _previousIsLive;
    private int? _previousViewerCount;
    private string? _previousStreamId;
    private DateTimeOffset? _previousStreamCreatedOn;

    public EventDiffService(ILogger<EventDiffService> logger)
    {
        _logger = logger;
    }

    /// <inheritdoc />
    public IReadOnlyList<StreamEvent> Diff(
        RumbleLivestreamResponse current,
        RumbleLivestreamResponse? previous)
    {
        var events = new List<StreamEvent>();

        // Determine the current live stream (first entry in the livestreams array, if any).
        var currentStream = current.Livestreams is { Count: > 0 }
            ? current.Livestreams[0]
            : null;

        var isCurrentlyLive = currentStream?.IsLive ?? false;

        // ── Stream state transitions ────────────────────────────────
        DetectStreamTransitions(currentStream, isCurrentlyLive, events);

        // ── Viewer count changes ────────────────────────────────────
        DetectViewerCountChange(currentStream, isCurrentlyLive, events);

        // ── Followers ───────────────────────────────────────────────
        if (current.Followers?.RecentFollowers is { Count: > 0 } followers)
        {
            DiffFollowers(followers, events);
        }

        // ── Subscribers ─────────────────────────────────────────────
        if (current.Subscribers?.RecentSubscribers is { Count: > 0 } subscribers)
        {
            DiffSubscribers(subscribers, events);
        }

        // ── Gifted subs ─────────────────────────────────────────────
        if (current.GiftedSubs?.RecentGiftedSubs is { Count: > 0 } giftedSubs)
        {
            DiffGiftedSubs(giftedSubs, events);
        }

        // ── Chat messages (nested under livestreams[0].chat) ────────
        if (currentStream?.Chat?.RecentMessages is { Count: > 0 } messages)
        {
            DiffChatMessages(messages, events);
        }

        // ── Rants (nested under livestreams[0].chat) ────────────────
        if (currentStream?.Chat?.RecentRants is { Count: > 0 } rants)
        {
            DiffRants(rants, events);
        }

        _logger.LogDebug("Diff produced {Count} event(s)", events.Count);
        return events;
    }

    // ── Stream transitions ──────────────────────────────────────────

    private void DetectStreamTransitions(
        Livestream? currentStream,
        bool isCurrentlyLive,
        List<StreamEvent> events)
    {
        // On first poll, just record state — don't emit transitions.
        if (_previousIsLive is null)
        {
            _previousIsLive = isCurrentlyLive;
            _previousStreamId = currentStream?.Id;
            _previousStreamCreatedOn = currentStream?.CreatedOn;
            return;
        }

        // Went live: false → true
        if (!_previousIsLive.Value && isCurrentlyLive && currentStream is not null)
        {
            events.Add(new StreamStarted
            {
                StreamId = currentStream.Id,
                Title = currentStream.Title,
                Category = currentStream.Categories?.Primary?.Title,
                OccurredAt = currentStream.CreatedOn ?? DateTimeOffset.UtcNow
            });

            _logger.LogInformation("Stream started: {StreamId} — {Title}", currentStream.Id, currentStream.Title);
        }
        // Went offline: true → false
        else if (_previousIsLive.Value && !isCurrentlyLive)
        {
            var duration = _previousStreamCreatedOn.HasValue
                ? DateTimeOffset.UtcNow - _previousStreamCreatedOn.Value
                : TimeSpan.Zero;

            events.Add(new StreamEnded
            {
                StreamId = _previousStreamId ?? string.Empty,
                Duration = duration,
                OccurredAt = DateTimeOffset.UtcNow
            });

            _logger.LogInformation("Stream ended: {StreamId}", _previousStreamId);

            // Reset dedup state when stream ends — next stream starts fresh.
            ResetDedupState();
        }

        _previousIsLive = isCurrentlyLive;
        _previousStreamId = currentStream?.Id ?? _previousStreamId;
        _previousStreamCreatedOn = currentStream?.CreatedOn ?? _previousStreamCreatedOn;
    }

    // ── Viewer count ────────────────────────────────────────────────

    private void DetectViewerCountChange(
        Livestream? currentStream,
        bool isCurrentlyLive,
        List<StreamEvent> events)
    {
        if (!isCurrentlyLive || currentStream is null)
        {
            _previousViewerCount = null;
            return;
        }

        var currentCount = currentStream.WatchingNow;

        if (_previousViewerCount is not null && _previousViewerCount.Value != currentCount)
        {
            events.Add(new ViewerCountChanged
            {
                Previous = _previousViewerCount.Value,
                Current = currentCount,
                OccurredAt = DateTimeOffset.UtcNow
            });
        }

        _previousViewerCount = currentCount;
    }

    // ── Followers ───────────────────────────────────────────────────

    private void DiffFollowers(List<Follower> followers, List<StreamEvent> events)
    {
        foreach (var f in followers)
        {
            // Watermark pre-filter: skip entries older than lastEventTime - 5 seconds.
            if (_lastEventTime > DateTimeOffset.MinValue && f.FollowedOn < _lastEventTime.AddSeconds(-5))
                continue;

            var key = CompositeKeyBuilder.ForFollower(f);
            if (!_seenFollowers.TryAdd(key))
                continue;

            events.Add(new FollowerAdded
            {
                Username = f.Username,
                FollowedOn = f.FollowedOn
            });

            UpdateWatermark(f.FollowedOn);
        }
    }

    // ── Subscribers ─────────────────────────────────────────────────

    private void DiffSubscribers(List<Subscriber> subscribers, List<StreamEvent> events)
    {
        foreach (var s in subscribers)
        {
            if (_lastEventTime > DateTimeOffset.MinValue && s.SubscribedOn < _lastEventTime.AddSeconds(-5))
                continue;

            var key = CompositeKeyBuilder.ForSubscriber(s);
            if (!_seenSubscribers.TryAdd(key))
                continue;

            events.Add(new SubscriberAdded
            {
                Username = s.Username,
                AmountCents = s.AmountCents,
                AmountDollars = (decimal)s.AmountDollars,
                SubscribedOn = s.SubscribedOn
            });

            UpdateWatermark(s.SubscribedOn);
        }
    }

    // ── Gifted Subs ─────────────────────────────────────────────────

    private void DiffGiftedSubs(List<GiftedSub> giftedSubs, List<StreamEvent> events)
    {
        // Gifted subs have no timestamp — no watermark pre-filter applies.
        foreach (var g in giftedSubs)
        {
            var key = CompositeKeyBuilder.ForGiftedSub(g);
            if (!_seenGiftedSubs.TryAdd(key))
                continue;

            events.Add(new GiftedSubReceived
            {
                PurchasedBy = g.PurchasedBy,
                TotalGifts = g.TotalGifts,
                RemainingGifts = g.RemainingGifts,
                GiftType = g.GiftType,
                VideoId = g.VideoId,
                OccurredAt = DateTimeOffset.UtcNow
            });
        }
    }

    // ── Chat Messages ───────────────────────────────────────────────

    private void DiffChatMessages(List<ChatMessage> messages, List<StreamEvent> events)
    {
        foreach (var m in messages)
        {
            if (_lastEventTime > DateTimeOffset.MinValue && m.CreatedOn < _lastEventTime.AddSeconds(-5))
                continue;

            var key = CompositeKeyBuilder.ForChatMessage(m);
            if (!_seenChatMessages.TryAdd(key))
                continue;

            events.Add(new ChatMessageReceived
            {
                Username = m.Username,
                Badges = m.Badges,
                Text = m.Text,
                OccurredAt = m.CreatedOn
            });

            UpdateWatermark(m.CreatedOn);
        }
    }

    // ── Rants ───────────────────────────────────────────────────────

    private void DiffRants(List<Rant> rants, List<StreamEvent> events)
    {
        foreach (var r in rants)
        {
            if (_lastEventTime > DateTimeOffset.MinValue && r.CreatedOn < _lastEventTime.AddSeconds(-5))
                continue;

            var key = CompositeKeyBuilder.ForRant(r);
            if (!_seenRants.TryAdd(key))
                continue;

            events.Add(new RantReceived
            {
                Username = r.Username,
                Badges = r.Badges,
                AmountCents = r.AmountCents,
                AmountDollars = (decimal)r.AmountDollars,
                Message = r.Text,
                ExpiresOn = r.ExpiresOn,
                OccurredAt = r.CreatedOn
            });

            UpdateWatermark(r.CreatedOn);
        }
    }

    // ── Helpers ──────────────────────────────────────────────────────

    private void UpdateWatermark(DateTimeOffset timestamp)
    {
        if (timestamp > _lastEventTime)
            _lastEventTime = timestamp;
    }

    private void ResetDedupState()
    {
        _seenFollowers.Clear();
        _seenSubscribers.Clear();
        _seenGiftedSubs.Clear();
        _seenRants.Clear();
        _seenChatMessages.Clear();
        _lastEventTime = DateTimeOffset.MinValue;
        _previousViewerCount = null;
    }
}
