using RumbleStreamCompanion.Core.Models.Events;
using RumbleStreamCompanion.Core.Models.Session;

namespace RumbleStreamCompanion.Core.Interfaces;

/// <summary>
/// Manages the lifecycle and in-memory state of the current stream session.
/// </summary>
public interface ISessionStore
{
    /// <summary>The active session, or <see langword="null"/> if no session is running.</summary>
    SessionState? CurrentSession { get; }

    /// <summary>
    /// <see langword="true"/> when a session is in progress (started but not ended).
    /// </summary>
    bool HasActiveSession { get; }

    /// <summary>
    /// Applies <paramref name="streamEvent"/> to the current session state, updating
    /// counters and appending to the event timeline and sub-lists as appropriate.
    /// </summary>
    void ProcessEvent(StreamEvent streamEvent);

    /// <summary>
    /// Computes and returns a <see cref="SessionStats"/> snapshot from the current session,
    /// or <see langword="null"/> if no session is active.
    /// </summary>
    SessionStats? GetCurrentStats();

    /// <summary>
    /// Returns a copy of the most recent <paramref name="maxCount"/> timeline events
    /// (newest last), built under the store lock. Request threads must use this instead
    /// of enumerating the live <see cref="Models.Session.SessionState.EventTimeline"/> list.
    /// </summary>
    IReadOnlyList<StreamEvent> GetTimelineSnapshot(int maxCount);

    /// <summary>
    /// Returns a copy of the most recent <paramref name="maxCount"/> chat messages
    /// (newest last), built under the store lock.
    /// </summary>
    IReadOnlyList<ChatMessageReceived> GetChatSnapshot(int maxCount);

    /// <summary>
    /// Returns a copy of the most recent <paramref name="maxCount"/> API health/error-log
    /// entries (newest last), built under the store lock.
    /// </summary>
    IReadOnlyList<ApiHealthEntry> GetErrorLogSnapshot(int maxCount);

    /// <summary>
    /// Increments the current session's hype counter and returns the new value. Returns 0
    /// without incrementing when no session is active. Resets naturally each new session.
    /// </summary>
    int IncrementHype();

    /// <summary>The current session's hype count (0 when no session is active).</summary>
    int HypeCount { get; }

    /// <summary>
    /// Updates the current session's like count and latest viewer count from the poll
    /// snapshot (B.8.1). No-op when no session is active.
    /// </summary>
    void UpdateStreamMeta(int likes, int viewers);
}
