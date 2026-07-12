namespace RumbleStreamCompanion.Core.Configuration;

/// <summary>
/// Controls the cadence at which the Rumble API is polled.
/// Bind from the <c>appsettings.json</c> section named <see cref="SectionName"/>.
/// </summary>
public sealed class PollingOptions
{
    public const string SectionName = "Polling";

    /// <summary>Polling interval (seconds) while the stream is live.</summary>
    public int LiveIntervalSeconds { get; set; } = 4;

    /// <summary>Polling interval (seconds) while the stream is offline.</summary>
    public int OfflineIntervalSeconds { get; set; } = 15;

    /// <summary>
    /// A viewer count sample is recorded every Nth poll.
    /// With <see cref="LiveIntervalSeconds"/>=4 and this value=8, samples are taken every 32 s.
    /// </summary>
    public int ViewerSampleEveryNthPoll { get; set; } = 8;
}
