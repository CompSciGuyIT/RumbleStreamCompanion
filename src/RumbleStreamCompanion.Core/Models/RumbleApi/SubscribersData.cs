using System.Text.Json;
using System.Text.Json.Serialization;

namespace RumbleStreamCompanion.Core.Models.RumbleApi;

/// <summary>
/// Subscriber statistics and recent subscriber list from the Rumble API.
/// </summary>
public sealed record SubscribersData
{
    [JsonPropertyName("num_subscribers")]
    public int NumSubscribers { get; init; }

    [JsonPropertyName("latest_subscriber")]
    public Subscriber? LatestSubscriber { get; init; }

    [JsonPropertyName("recent_subscribers")]
    public List<Subscriber> RecentSubscribers { get; init; } = [];

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; init; }
}
