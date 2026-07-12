using System.Text.Json;
using System.Text.Json.Serialization;

namespace RumbleStreamCompanion.Core.Models.RumbleApi;

/// <summary>
/// A single chat message as returned by the Rumble API.
/// </summary>
public sealed record ChatMessage
{
    [JsonPropertyName("username")]
    public string Username { get; init; } = string.Empty;

    [JsonPropertyName("badges")]
    public List<string> Badges { get; init; } = [];

    [JsonPropertyName("text")]
    public string Text { get; init; } = string.Empty;

    [JsonPropertyName("created_on")]
    public DateTimeOffset CreatedOn { get; init; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; init; }
}
