using System.Text.Json;
using System.Text.Json.Serialization;
using RumbleStreamCompanion.Core.Converters;

namespace RumbleStreamCompanion.Core.Models.RumbleApi;

/// <summary>
/// A single subscriber entry as returned by the Rumble API.
/// </summary>
public sealed record Subscriber
{
    [JsonPropertyName("user")]
    public string? User { get; init; }

    [JsonPropertyName("username")]
    public string Username { get; init; } = string.Empty;

    [JsonPropertyName("amount_cents")]
    public int AmountCents { get; init; }

    /// <summary>
    /// Dollar amount of the subscription, preserving cents. <see cref="AmountCents"/>
    /// remains the authoritative integer value; this mirrors it in dollars via
    /// <see cref="FlexibleDecimalConverter"/> so fractional dollars are not rounded.
    /// </summary>
    [JsonPropertyName("amount_dollars")]
    [JsonConverter(typeof(FlexibleDecimalConverter))]
    public decimal AmountDollars { get; init; }

    [JsonPropertyName("subscribed_on")]
    public DateTimeOffset SubscribedOn { get; init; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; init; }
}
