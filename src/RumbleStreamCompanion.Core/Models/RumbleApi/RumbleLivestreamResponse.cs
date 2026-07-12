using System.Text.Json;
using System.Text.Json.Serialization;

namespace RumbleStreamCompanion.Core.Models.RumbleApi;

/// <summary>
/// Root response object returned by the Rumble livestream API endpoint.
/// </summary>
public sealed record RumbleLivestreamResponse
{
    [JsonPropertyName("now")]
    public DateTimeOffset? Now { get; init; }

    [JsonPropertyName("type")]
    public string? Type { get; init; }

    [JsonPropertyName("user_id")]
    public string? UserId { get; init; }

    [JsonPropertyName("channel_id")]
    public string? ChannelId { get; init; }

    [JsonPropertyName("followers")]
    public FollowersData? Followers { get; init; }

    [JsonPropertyName("subscribers")]
    public SubscribersData? Subscribers { get; init; }

    [JsonPropertyName("gifted_subs")]
    public GiftedSubsData? GiftedSubs { get; init; }

    [JsonPropertyName("livestreams")]
    public List<Livestream> Livestreams { get; init; } = [];

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; init; }
}
