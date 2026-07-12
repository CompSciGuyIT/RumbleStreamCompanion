namespace RumbleStreamCompanion.Core.Configuration;

/// <summary>
/// Configuration options for connecting to the Rumble livestream API.
/// Bind from the <c>appsettings.json</c> section named <see cref="SectionName"/>.
/// </summary>
public sealed class RumbleApiOptions
{
    public const string SectionName = "RumbleApi";

    /// <summary>The Rumble API key included in each polling request.</summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>Base URL of the Rumble livestream data endpoint.</summary>
    public string BaseUrl { get; set; } = "https://rumble.com/-livestream-api/get-data";

    /// <summary>HTTP request timeout in seconds.</summary>
    public int TimeoutSeconds { get; set; } = 5;

    /// <summary>
    /// Developer/demo mode: when true, a <c>SampleDataApiClient</c> drives every overlay,
    /// alert, command, and game with synthetic data instead of polling Rumble (B.8.2).
    /// </summary>
    public bool UseSampleData { get; set; } = false;

    /// <summary>Path to the sample response used by demo mode (resolved against the app folder).</summary>
    public string SampleDataPath { get; set; } = "./samples/api-response-live.json";

    /// <summary>
    /// Demo-mode chat-burst knob (B4): on every Nth poll, demo mode injects a burst of extra
    /// synthetic chat messages on top of the steady cadence, so a Sentinel chat-rate <i>spike</i>
    /// test can be driven live (the steady one-message-per-few-polls rate can never trip the spike
    /// detector). Disabled by default; a burst fires only when both fields are &gt; 0.
    /// </summary>
    public SampleBurstOptions SampleBurst { get; set; } = new();
}

/// <summary>Chat-burst controls for demo mode (see <see cref="RumbleApiOptions.SampleBurst"/>).</summary>
public sealed class SampleBurstOptions
{
    /// <summary>Inject a burst every Nth poll. 0 disables bursting.</summary>
    public int EveryNPolls { get; set; }

    /// <summary>Number of synthetic chat messages to inject per burst. 0 disables bursting.</summary>
    public int Messages { get; set; }
}
