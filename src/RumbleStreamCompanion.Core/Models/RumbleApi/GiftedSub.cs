using System.Text.Json;
using System.Text.Json.Serialization;

namespace RumbleStreamCompanion.Core.Models.RumbleApi;

/// <summary>
/// A single gifted subscription entry as returned by the Rumble API.
/// </summary>
public sealed record GiftedSub
{
    [JsonPropertyName("purchased_by")]
    public string PurchasedBy { get; init; } = string.Empty;

    [JsonPropertyName("total_gifts")]
    public int TotalGifts { get; init; }

    [JsonPropertyName("remaining_gifts")]
    public int RemainingGifts { get; init; }

    [JsonPropertyName("gift_type")]
    public string? GiftType { get; init; }

    [JsonPropertyName("video_id")]
    public int VideoId { get; init; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; init; }
}
