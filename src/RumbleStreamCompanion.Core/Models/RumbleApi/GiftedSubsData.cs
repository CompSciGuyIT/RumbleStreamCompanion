using System.Text.Json;
using System.Text.Json.Serialization;

namespace RumbleStreamCompanion.Core.Models.RumbleApi;

/// <summary>
/// Gifted subscription statistics and recent gifted-sub list from the Rumble API.
/// </summary>
public sealed record GiftedSubsData
{
    [JsonPropertyName("num_gifted_subs")]
    public int NumGiftedSubs { get; init; }

    [JsonPropertyName("latest_gifted_sub")]
    public GiftedSub? LatestGiftedSub { get; init; }

    [JsonPropertyName("recent_gifted_subs")]
    public List<GiftedSub> RecentGiftedSubs { get; init; } = [];

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; init; }
}
