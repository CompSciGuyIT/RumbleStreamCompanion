using System.Text.Json.Serialization;

namespace RumbleStreamCompanion.Core.Models.RumbleApi;

/// <summary>
/// Primary and secondary category information for a Rumble livestream.
/// </summary>
public sealed record LivestreamCategories
{
    [JsonPropertyName("primary")]
    public CategoryInfo? Primary { get; init; }

    [JsonPropertyName("secondary")]
    public CategoryInfo? Secondary { get; init; }
}

/// <summary>
/// A single category entry with a slug and display title.
/// </summary>
public sealed record CategoryInfo
{
    [JsonPropertyName("slug")]
    public string? Slug { get; init; }

    [JsonPropertyName("title")]
    public string? Title { get; init; }
}
