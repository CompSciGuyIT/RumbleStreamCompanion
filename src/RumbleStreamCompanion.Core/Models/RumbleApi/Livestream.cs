using System.Text.Json;
using System.Text.Json.Serialization;

namespace RumbleStreamCompanion.Core.Models.RumbleApi;

/// <summary>
/// A single livestream entry returned by the Rumble API.
/// </summary>
public sealed record Livestream
{
    [JsonPropertyName("id")]
    public string Id { get; init; } = string.Empty;

    [JsonPropertyName("title")]
    public string? Title { get; init; }

    [JsonPropertyName("is_live")]
    public bool IsLive { get; init; }

    [JsonPropertyName("watching_now")]
    public int WatchingNow { get; init; }

    [JsonPropertyName("likes")]
    public int Likes { get; init; }

    [JsonPropertyName("dislikes")]
    public int Dislikes { get; init; }

    [JsonPropertyName("created_on")]
    public DateTimeOffset? CreatedOn { get; init; }

    /// <summary>
    /// The stream's secret key — always redacted before logging or persisting.
    /// </summary>
    [JsonPropertyName("stream_key")]
    public string? StreamKey { get; init; }

    [JsonPropertyName("categories")]
    public LivestreamCategories? Categories { get; init; }

    [JsonPropertyName("chat")]
    public ChatData? Chat { get; init; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; init; }
}
