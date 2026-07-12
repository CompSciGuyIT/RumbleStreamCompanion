using RumbleStreamCompanion.Core.Models.Events;

namespace RumbleStreamCompanion.Core.Models.Session;

/// <summary>
/// Mutable class that tracks the full state of an active or recently-ended stream session.
/// All list properties have capacity caps enforced by the session store.
/// </summary>
public sealed class SessionState
{
    /// <summary>Unique identifier for this session, generated at session start.</summary>
    public string SessionId { get; set; } = string.Empty;

    public string? StreamId { get; set; }
    public string? Title { get; set; }
    public string? Category { get; set; }

    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? EndedAt { get; set; }

    /// <summary>Follower count at session start, used for delta calculation.</summary>
    public int InitialFollowers { get; set; }

    /// <summary>Subscriber count at session start, used for delta calculation.</summary>
    public int InitialSubscribers { get; set; }

    public int FollowersGained { get; set; }
    public int SubscribersGained { get; set; }
    public int GiftedSubsCount { get; set; }

    public decimal TotalRantDollars { get; set; }
    public int RantCount { get; set; }

    /// <summary>Most recent viewer count seen this session (0 until the first sample).</summary>
    public int CurrentViewers { get; set; }

    public int PeakViewers { get; set; }

    /// <summary>Accumulated <c>!hype</c> count this session (resets each new session).</summary>
    public int HypeCount { get; set; }

    /// <summary>Most recent like count seen this session (B.8.1).</summary>
    public int CurrentLikes { get; set; }

    /// <summary>Periodic viewer count snapshots. Used to compute average viewers.</summary>
    public List<ViewerSample> ViewerSamples { get; set; } = [];

    /// <summary>Ordered list of all normalized events that occurred during this session.</summary>
    public List<StreamEvent> EventTimeline { get; set; } = [];

    /// <summary>
    /// Recent chat messages, capped at 2 000 entries.
    /// Oldest entries are removed when the cap is exceeded.
    /// </summary>
    public List<ChatMessageReceived> ChatMessages { get; set; } = [];

    /// <summary>
    /// API health log entries, capped at 200 entries.
    /// Oldest entries are removed when the cap is exceeded.
    /// </summary>
    public List<ApiHealthEntry> ErrorLog { get; set; } = [];

    /// <summary>
    /// <see langword="true"/> when the session has started but has not yet ended.
    /// </summary>
    public bool IsActive => StartedAt.HasValue && !EndedAt.HasValue;
}
