namespace RumbleStreamCompanion.Core.Configuration;

/// <summary>
/// Configuration for the <c>StreamHealthWatchdog</c> background service.
/// Bind from the <c>appsettings.json</c> section named <see cref="SectionName"/>.
/// </summary>
public sealed class WatchdogOptions
{
    public const string SectionName = "Watchdog";

    /// <summary>
    /// How often the watchdog runs its check cycle, in seconds. Default: 10.
    /// </summary>
    public int IntervalSeconds { get; set; } = 10;

    /// <summary>
    /// Number of seconds since the last successful poll before a staleness warning is emitted.
    /// Only applies while a session is active (stream is live). Default: 15.
    /// </summary>
    public int StalePollThresholdSeconds { get; set; } = 15;

    /// <summary>
    /// Number of consecutive poll failures before an escalated warning is emitted. Default: 3.
    /// </summary>
    public int ConsecutiveFailureThreshold { get; set; } = 3;
}
