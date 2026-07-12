namespace RumbleStreamCompanion.Core.Configuration;

/// <summary>
/// Configuration for session tracking and milestone thresholds.
/// Bind from the <c>appsettings.json</c> section named <see cref="SectionName"/>.
/// </summary>
public sealed class SessionOptions
{
    public const string SectionName = "Session";

    /// <summary>
    /// Maximum gap (in minutes) between poll successes before the app treats the
    /// next <c>StreamStarted</c> as a new session rather than a continuation.
    /// </summary>
    public int GapTimeoutMinutes { get; set; } = 60;

    /// <summary>Maximum chat messages retained in memory per session.</summary>
    public int MaxChatRetained { get; set; } = 2000;

    /// <summary>Maximum API health entries retained in the ErrorLog per session.</summary>
    public int MaxErrorLogEntries { get; set; } = 200;

    /// <summary>Emit <c>MilestoneReached</c> every N new followers gained during a session.</summary>
    public int MilestoneFollowerInterval { get; set; } = 50;

    /// <summary>Emit <c>MilestoneReached</c> every N new subscribers gained during a session.</summary>
    public int MilestoneSubscriberInterval { get; set; } = 10;
}
