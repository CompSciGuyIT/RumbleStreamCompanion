using System.Text.Json;
using System.Text.Json.Serialization;
using RumbleStreamCompanion.Core.Converters;

namespace RumbleStreamCompanion.Core.Models.RumbleApi;

/// <summary>
/// A single rant (paid message) as returned by the Rumble API.
/// </summary>
public sealed record Rant
{
    [JsonPropertyName("username")]
    public string Username { get; init; } = string.Empty;

    [JsonPropertyName("badges")]
    public List<string> Badges { get; init; } = [];

    [JsonPropertyName("text")]
    public string Text { get; init; } = string.Empty;

    [JsonPropertyName("created_on")]
    public DateTimeOffset CreatedOn { get; init; }

    [JsonPropertyName("expires_on")]
    public DateTimeOffset? ExpiresOn { get; init; }

    [JsonPropertyName("amount_cents")]
    public int AmountCents { get; init; }

    /// <summary>
    /// Dollar amount of the rant, preserving cents (e.g. $4.99). <see cref="AmountCents"/>
    /// remains the authoritative integer value; this mirrors it in dollars via
    /// <see cref="FlexibleDecimalConverter"/> so a $4.99 rant is not rounded to $5.
    /// </summary>
    [JsonPropertyName("amount_dollars")]
    [JsonConverter(typeof(FlexibleDecimalConverter))]
    public decimal AmountDollars { get; init; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; init; }
}
