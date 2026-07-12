using System.Text.Json;
using System.Text.Json.Serialization;

namespace RumbleStreamCompanion.Core.Models.RumbleApi;

/// <summary>
/// Follower statistics and recent follower list from the Rumble API.
/// </summary>
public sealed record FollowersData
{
    [JsonPropertyName("num_followers")]
    public int NumFollowers { get; init; }

    [JsonPropertyName("num_followers_total")]
    public int NumFollowersTotal { get; init; }

    [JsonPropertyName("latest_follower")]
    public Follower? LatestFollower { get; init; }

    [JsonPropertyName("recent_followers")]
    public List<Follower> RecentFollowers { get; init; } = [];

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; init; }
}
