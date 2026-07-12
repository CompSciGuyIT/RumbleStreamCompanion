namespace RumbleStreamCompanion.Core.Configuration;

/// <summary>
/// Configuration for the outbound <c>EventForwarder</c> that POSTs
/// <c>EcosystemEvent v1</c> payloads to the Sentinel ingest endpoint.
/// Bind from the <c>appsettings.json</c> section named <see cref="SectionName"/>.
/// Disabled by default — enable only after Sentinel is deployed and configured.
/// </summary>
public sealed class ForwarderOptions
{
    public const string SectionName = "Forwarder";

    /// <summary>Whether the forwarder is active. Default <c>false</c>.</summary>
    public bool Enabled { get; set; }

    /// <summary>Sentinel ingest URL (contracts §2: port 7710).</summary>
    public string SentinelIngestUrl { get; set; } = "http://n100:7710/ingest";

    /// <summary>Bearer token for Sentinel ingest authentication.</summary>
    public string? SentinelBearerToken { get; set; }

    /// <summary>Maximum number of events queued for delivery. Drops oldest when full.</summary>
    public int MaxQueueSize { get; set; } = 500;

    /// <summary>Delay in milliseconds between retries on transient HTTP failure.</summary>
    public int RetryDelayMs { get; set; } = 2000;

    /// <summary>Maximum retry attempts per event before dropping.</summary>
    public int MaxRetries { get; set; } = 3;

    /// <summary>
    /// Interval in seconds for aggregating <c>ChatMessageReceived</c> events into
    /// a single <c>rsc.chat.rate</c> ecosystem event.
    /// </summary>
    public int ChatRateSampleIntervalSeconds { get; set; } = 30;
}
