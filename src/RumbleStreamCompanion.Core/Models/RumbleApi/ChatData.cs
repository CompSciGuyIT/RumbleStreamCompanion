using System.Text.Json;
using System.Text.Json.Serialization;

namespace RumbleStreamCompanion.Core.Models.RumbleApi;

/// <summary>
/// Chat activity data for a livestream, including recent messages and rants.
/// </summary>
public sealed record ChatData
{
    [JsonPropertyName("latest_message")]
    public ChatMessage? LatestMessage { get; init; }

    [JsonPropertyName("recent_messages")]
    public List<ChatMessage> RecentMessages { get; init; } = [];

    [JsonPropertyName("latest_rant")]
    public Rant? LatestRant { get; init; }

    [JsonPropertyName("recent_rants")]
    public List<Rant> RecentRants { get; init; } = [];

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; init; }
}
